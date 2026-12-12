using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Customers;

public sealed record CreateCustomerCommand(
    string Name,
    string? City,
    decimal IqdCreditLimit,
    decimal UsdCreditLimit);

public sealed record CustomerDto(
    Guid Id,
    string Name,
    string City,
    decimal IqdCreditLimit,
    decimal UsdCreditLimit,
    decimal BalanceIqd,
    decimal BalanceUsd,
    bool IsActive);

public sealed class CreateCustomerValidator
{
    public Result Validate(CreateCustomerCommand cmd)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(cmd.Name))
            errors["name"] = ["اسم العميل مطلوب."];
        if (cmd.IqdCreditLimit < 0 || MoneyMath.HasExcessPrecision(cmd.IqdCreditLimit, CurrencyCode.IQD))
            errors["iqdCreditLimit"] = ["سقف الائتمان (د.ع) يجب أن يكون صفراً أو أكثر بدون كسور."];
        if (cmd.UsdCreditLimit < 0 || MoneyMath.HasExcessPrecision(cmd.UsdCreditLimit, CurrencyCode.USD))
            errors["usdCreditLimit"] = ["سقف الائتمان ($) يجب أن يكون صفراً أو أكثر وبحد أقصى منزلتين عشريتين."];
        return errors.Count > 0 ? Result.ValidationFailure("بيانات العميل غير صالحة.", errors) : Result.Success();
    }
}

public sealed class CreateCustomerHandler(
    ITradeStore store,
    ITransactionRunner tx,
    IIdempotencyStore idempotency,
    ITenantContext tenant,
    ITimeProvider clock,
    CreateCustomerValidator validator)
{
    public async Task<Result<CustomerDto>> HandleAsync(
        CreateCustomerCommand cmd, string? idempotencyKey = null, CancellationToken ct = default)
    {
        if (!tenant.IsTenantActive)
            return Result<CustomerDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var validation = validator.Validate(cmd);
        if (!validation.IsSuccess)
            return Result<CustomerDto>.ValidationFailure(validation.ErrorMessage!, validation.ValidationErrors);

        return await IdempotentCreate.RunAsync(
            tx, idempotency, store, "customer.create", idempotencyKey,
            new
        {
            Name = cmd.Name.Trim(),
            City = cmd.City?.Trim() ?? string.Empty,
            Iqd = MoneyMath.RoundMoney(cmd.IqdCreditLimit, CurrencyCode.IQD),
            Usd = MoneyMath.RoundMoney(cmd.UsdCreditLimit, CurrencyCode.USD)
        },
            innerCt => CreateAsync(cmd, innerCt), ct);
    }

    private async Task<Result<CustomerDto>> CreateAsync(CreateCustomerCommand cmd, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var customerId = Guid.NewGuid();
        var customer = new Customer
        {
            Id = customerId,
            TenantId = tenant.TenantId,
            Name = cmd.Name.Trim(),
            City = string.IsNullOrWhiteSpace(cmd.City) ? string.Empty : cmd.City.Trim(),
            IqdCreditLimit = MoneyMath.RoundMoney(cmd.IqdCreditLimit, CurrencyCode.IQD),
            UsdCreditLimit = MoneyMath.RoundMoney(cmd.UsdCreditLimit, CurrencyCode.USD),
            IsActive = true,
            CreatedAtUtc = now
        };

        var iqdAnchor = new CustomerCurrencyBalance
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.TenantId,
            CustomerId = customerId,
            CurrencyCode = CurrencyCode.IQD,
            Balance = 0m,
            UpdatedAtUtc = now
        };

        var usdAnchor = new CustomerCurrencyBalance
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.TenantId,
            CustomerId = customerId,
            CurrencyCode = CurrencyCode.USD,
            Balance = 0m,
            UpdatedAtUtc = now
        };

        store.AddCustomer(customer, iqdAnchor, usdAnchor);
        await store.SaveChangesAsync(ct);

        return Result<CustomerDto>.Success(new CustomerDto(
            customer.Id,
            customer.Name,
            customer.City,
            customer.IqdCreditLimit,
            customer.UsdCreditLimit,
            0m,
            0m,
            customer.IsActive));
    }
}

public sealed record RecordCustomerReceiptCommand(
    Guid CustomerId,
    CurrencyCode CurrencyCode,
    decimal Amount,
    string? ReferenceNumber,
    string? Description,
    string IdempotencyKey);

public sealed record CustomerReceiptResultDto(
    Guid LedgerEntryId,
    Guid CustomerId,
    CurrencyCode CurrencyCode,
    decimal Amount,
    decimal RunningBalance,
    DateTime CreatedAtUtc);

public sealed class RecordCustomerReceiptValidator
{
    public Result Validate(RecordCustomerReceiptCommand cmd)
    {
        var errors = new Dictionary<string, string[]>();
        if (cmd.CustomerId == Guid.Empty)
            errors["customerId"] = ["العميل مطلوب."];
        if (!Enum.IsDefined(cmd.CurrencyCode))
            errors["currencyCode"] = ["العملة يجب أن تكون دينار عراقي أو دولار أمريكي."];
        else if (cmd.Amount <= 0 || MoneyMath.HasExcessPrecision(cmd.Amount, cmd.CurrencyCode))
            errors["amount"] = ["مبلغ سند القبض يجب أن يكون أكبر من صفر ومطابقاً لدقة العملة."];
        if (string.IsNullOrWhiteSpace(cmd.IdempotencyKey))
            errors["idempotencyKey"] = ["معرف منع التكرار (Idempotency-Key) مطلوب."];
        return errors.Count > 0 ? Result.ValidationFailure("بيانات سند القبض غير صالحة.", errors) : Result.Success();
    }
}

public sealed class RecordCustomerReceiptHandler(
    ITradeStore store,
    ITransactionRunner tx,
    IIdempotencyStore idempotency,
    ITenantContext tenant,
    ICurrentUser currentUser,
    ITimeProvider clock,
    RecordCustomerReceiptValidator validator)
{
    private const string OperationName = "RecordCustomerReceipt";

    public async Task<Result<CustomerReceiptResultDto>> HandleAsync(
        RecordCustomerReceiptCommand cmd,
        CancellationToken ct = default)
    {
        if (!tenant.IsTenantActive)
            return Result<CustomerReceiptResultDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var validation = validator.Validate(cmd);
        if (!validation.IsSuccess)
            return Result<CustomerReceiptResultDto>.ValidationFailure(validation.ErrorMessage!, validation.ValidationErrors);

        var requestHash = idempotency.ComputeRequestHash(new
        {
            cmd.CustomerId,
            cmd.CurrencyCode,
            Amount = MoneyMath.RoundMoney(cmd.Amount, cmd.CurrencyCode),
            cmd.ReferenceNumber,
            cmd.Description
        });

        var (replay, mismatch) = await idempotency.TryGetReplayAsync(OperationName, cmd.IdempotencyKey, requestHash, ct);
        if (mismatch)
            return Result<CustomerReceiptResultDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<CustomerReceiptResultDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<CustomerReceiptResultDto>.Success(cached, isIdempotentReplay: true)
                : Result<CustomerReceiptResultDto>.Conflict("تعذر قراءة استجابة العملية السابقة.");
        }

        return await tx.ExecuteAsync(async innerCt =>
        {
            var (txReplay, txMismatch) = await idempotency.TryGetReplayAsync(OperationName, cmd.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<CustomerReceiptResultDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<CustomerReceiptResultDto>(txReplay.ResponseBodyJson)!;
                return Result<CustomerReceiptResultDto>.Success(cached, isIdempotentReplay: true);
            }

            var customer = await store.LockCustomerAsync(cmd.CustomerId, innerCt);
            if (customer is null || !customer.IsActive)
                return Result<CustomerReceiptResultDto>.NotFound("العميل المحدد غير موجود أو مؤرشف.");

            var balance = await store.LockCustomerBalanceAsync(cmd.CustomerId, cmd.CurrencyCode, innerCt);
            var amount = MoneyMath.RoundMoney(cmd.Amount, cmd.CurrencyCode);
            var now = clock.UtcNow;

            balance.Balance = MoneyMath.RoundMoney(balance.Balance - amount, cmd.CurrencyCode);
            balance.UpdatedAtUtc = now;

            var entry = new CustomerLedgerEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.TenantId,
                CustomerId = cmd.CustomerId,
                CurrencyCode = cmd.CurrencyCode,
                Debit = 0m,
                Credit = amount,
                RunningBalance = balance.Balance,
                ReferenceNumber = string.IsNullOrWhiteSpace(cmd.ReferenceNumber)
                    ? $"RCP-{now:yyyyMMddHHmmss}"
                    : cmd.ReferenceNumber.Trim(),
                Description = string.IsNullOrWhiteSpace(cmd.Description) ? "سند قبض من عميل" : cmd.Description.Trim(),
                IdempotencyKey = cmd.IdempotencyKey,
                CreatedByUserId = currentUser.UserId,
                CreatedAtUtc = now
            };

            store.AddCustomerLedgerEntry(entry);

            var dto = new CustomerReceiptResultDto(
                entry.Id,
                entry.CustomerId,
                entry.CurrencyCode,
                amount,
                balance.Balance,
                now);

            await idempotency.SaveRecordInCurrentTransactionAsync(
                OperationName,
                cmd.IdempotencyKey,
                requestHash,
                201,
                JsonSerializer.Serialize(dto),
                innerCt);

            await store.SaveChangesAsync(innerCt);
            return Result<CustomerReceiptResultDto>.Success(dto);
        }, ct);
    }
}

public sealed class ListCustomersHandler(ITradeStore store)
{
    public async Task<Result<IReadOnlyList<CustomerDto>>> HandleAsync(CancellationToken ct = default)
    {
        var customers = await store.ListCustomersAsync(ct);
        var balances = await store.ListCustomerBalancesAsync(ct);
        var byCustomer = balances.ToLookup(b => b.CustomerId);

        var list = customers
            .Select(c =>
            {
                var iqd = byCustomer[c.Id].FirstOrDefault(b => b.CurrencyCode == CurrencyCode.IQD)?.Balance ?? 0m;
                var usd = byCustomer[c.Id].FirstOrDefault(b => b.CurrencyCode == CurrencyCode.USD)?.Balance ?? 0m;
                return new CustomerDto(c.Id, c.Name, c.City, c.IqdCreditLimit, c.UsdCreditLimit, iqd, usd, c.IsActive);
            })
            .ToList();

        return Result<IReadOnlyList<CustomerDto>>.Success(list);
    }
}

public sealed record CustomerStatementLineDto(
    Guid Id,
    DateTime CreatedAtUtc,
    string ReferenceNumber,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal RunningBalance);

public sealed record CustomerStatementDto(
    Guid CustomerId,
    string CustomerName,
    CurrencyCode CurrencyCode,
    decimal CurrentBalance,
    IReadOnlyList<CustomerStatementLineDto> Lines);

public sealed class GetCustomerStatementHandler(ITradeStore store)
{
    public async Task<Result<CustomerStatementDto>> HandleAsync(
        Guid customerId,
        CurrencyCode currency,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(currency))
            return Result<CustomerStatementDto>.ValidationFailure("العملة المحددة غير صالحة.", new Dictionary<string, string[]>
            {
                ["currency"] = ["العملة يجب أن تكون دينار عراقي أو دولار أمريكي."]
            });

        var customer = await store.GetCustomerByIdAsync(customerId, ct);
        if (customer is null)
            return Result<CustomerStatementDto>.NotFound("العميل المحدد غير موجود.");

        var entries = await store.ListCustomerLedgerAsync(customerId, currency, ct);
        var balances = await store.ListCustomerBalancesAsync(ct);
        var currentBalance = balances
            .FirstOrDefault(b => b.CustomerId == customerId && b.CurrencyCode == currency)?.Balance ?? 0m;

        var lines = entries
            .Select(e => new CustomerStatementLineDto(
                e.Id,
                e.CreatedAtUtc,
                e.ReferenceNumber,
                e.Description,
                e.Debit,
                e.Credit,
                e.RunningBalance))
            .ToList();

        return Result<CustomerStatementDto>.Success(new CustomerStatementDto(
            customer.Id,
            customer.Name,
            currency,
            currentBalance,
            lines));
    }
}

public sealed record UpdateCustomerCommand(
    Guid Id,
    string Name,
    string? City,
    decimal IqdCreditLimit,
    decimal UsdCreditLimit);

public sealed class UpdateCustomerValidator
{
    public Result Validate(UpdateCustomerCommand cmd)
    {
        var errors = new Dictionary<string, string[]>();
        if (cmd.Id == Guid.Empty)
            errors["id"] = ["معرف العميل مطلوب."];
        if (string.IsNullOrWhiteSpace(cmd.Name))
            errors["name"] = ["اسم العميل مطلوب."];
        if (cmd.IqdCreditLimit < 0 || MoneyMath.HasExcessPrecision(cmd.IqdCreditLimit, CurrencyCode.IQD))
            errors["iqdCreditLimit"] = ["سقف الائتمان (د.ع) يجب أن يكون صفراً أو أكثر بدون كسور."];
        if (cmd.UsdCreditLimit < 0 || MoneyMath.HasExcessPrecision(cmd.UsdCreditLimit, CurrencyCode.USD))
            errors["usdCreditLimit"] = ["سقف الائتمان ($) يجب أن يكون صفراً أو أكثر وبحد أقصى منزلتين عشريتين."];
        return errors.Count > 0 ? Result.ValidationFailure("بيانات تعديل العميل غير صالحة.", errors) : Result.Success();
    }
}

public sealed class UpdateCustomerHandler(
    ITradeStore store,
    ITenantContext tenant,
    UpdateCustomerValidator validator)
{
    public async Task<Result<CustomerDto>> HandleAsync(UpdateCustomerCommand cmd, CancellationToken ct = default)
    {
        if (!tenant.IsTenantActive)
            return Result<CustomerDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var validation = validator.Validate(cmd);
        if (!validation.IsSuccess)
            return Result<CustomerDto>.ValidationFailure(validation.ErrorMessage!, validation.ValidationErrors);

        var customer = await store.GetCustomerForUpdateAsync(cmd.Id, ct);
        if (customer is null)
            return Result<CustomerDto>.NotFound("العميل المحدد غير موجود.");
        if (!customer.IsActive)
            return Result<CustomerDto>.Conflict("لا يمكن تعديل عميل مؤرشف.");

        customer.Name = cmd.Name.Trim();
        customer.City = string.IsNullOrWhiteSpace(cmd.City) ? string.Empty : cmd.City.Trim();
        customer.IqdCreditLimit = MoneyMath.RoundMoney(cmd.IqdCreditLimit, CurrencyCode.IQD);
        customer.UsdCreditLimit = MoneyMath.RoundMoney(cmd.UsdCreditLimit, CurrencyCode.USD);
        await store.SaveChangesAsync(ct);

        var balances = await store.ListCustomerBalancesAsync(ct);
        var iqd = balances.FirstOrDefault(b => b.CustomerId == customer.Id && b.CurrencyCode == CurrencyCode.IQD)?.Balance ?? 0m;
        var usd = balances.FirstOrDefault(b => b.CustomerId == customer.Id && b.CurrencyCode == CurrencyCode.USD)?.Balance ?? 0m;

        return Result<CustomerDto>.Success(new CustomerDto(
            customer.Id, customer.Name, customer.City, customer.IqdCreditLimit, customer.UsdCreditLimit, iqd, usd, customer.IsActive));
    }
}

public sealed class ArchiveCustomerHandler(ITradeStore store, ITenantContext tenant, ITransactionRunner transactionRunner)
{
    public async Task<Result> HandleAsync(Guid customerId, CancellationToken ct = default)
    {
        if (!tenant.IsTenantActive)
            return Result.Forbidden("حساب الشركة غير نشط حالياً.");

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var customer = await store.LockCustomerAsync(customerId, innerCt);
            if (customer is null)
                return Result<bool>.NotFound("العميل المحدد غير موجود.");
            if (customer.IsActive)
            {
                if (await store.HasNonzeroCustomerBalanceAsync(customerId, innerCt))
                    return Result<bool>.Conflict("لا يمكن الأرشفة مع وجود رصيد غير مسوّى.");

                customer.IsActive = false;
                await store.SaveChangesAsync(innerCt);
            }

            return Result<bool>.Success(true);
        }, ct);
    }
}
