using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Suppliers;

public sealed record CreateSupplierCommand(string Name, string? Contact);

public sealed record SupplierDto(
    Guid Id,
    string Name,
    string Contact,
    decimal BalanceIqd,
    decimal BalanceUsd,
    bool IsActive);

public sealed class CreateSupplierValidator
{
    public Result Validate(CreateSupplierCommand cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.Name))
            return Result.ValidationFailure("بيانات المورد غير صالحة.", new Dictionary<string, string[]>
            {
                ["name"] = ["اسم المورد مطلوب."]
            });
        return Result.Success();
    }
}

public sealed class CreateSupplierHandler(
    ITradeStore store,
    ITransactionRunner tx,
    IIdempotencyStore idempotency,
    ITenantContext tenant,
    ITimeProvider clock,
    CreateSupplierValidator validator)
{
    public async Task<Result<SupplierDto>> HandleAsync(
        CreateSupplierCommand cmd, string? idempotencyKey = null, CancellationToken ct = default)
    {
        if (!tenant.IsTenantActive)
            return Result<SupplierDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var validation = validator.Validate(cmd);
        if (!validation.IsSuccess)
            return Result<SupplierDto>.ValidationFailure(validation.ErrorMessage!, validation.ValidationErrors);

        return await IdempotentCreate.RunAsync(
            tx, idempotency, store, "supplier.create", idempotencyKey,
            new { Name = cmd.Name.Trim(), Contact = cmd.Contact?.Trim() ?? string.Empty },
            innerCt => CreateAsync(cmd, innerCt), ct);
    }

    private async Task<Result<SupplierDto>> CreateAsync(CreateSupplierCommand cmd, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var supplierId = Guid.NewGuid();
        var supplier = new Supplier
        {
            Id = supplierId,
            TenantId = tenant.TenantId,
            Name = cmd.Name.Trim(),
            Contact = string.IsNullOrWhiteSpace(cmd.Contact) ? string.Empty : cmd.Contact.Trim(),
            IsActive = true,
            CreatedAtUtc = now
        };

        var iqdAnchor = new SupplierCurrencyBalance
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.TenantId,
            SupplierId = supplierId,
            CurrencyCode = CurrencyCode.IQD,
            Balance = 0m,
            UpdatedAtUtc = now
        };

        var usdAnchor = new SupplierCurrencyBalance
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.TenantId,
            SupplierId = supplierId,
            CurrencyCode = CurrencyCode.USD,
            Balance = 0m,
            UpdatedAtUtc = now
        };

        store.AddSupplier(supplier, iqdAnchor, usdAnchor);
        await store.SaveChangesAsync(ct);

        return Result<SupplierDto>.Success(new SupplierDto(
            supplier.Id,
            supplier.Name,
            supplier.Contact,
            0m,
            0m,
            supplier.IsActive));
    }
}

public sealed record RecordSupplierPaymentCommand(
    Guid SupplierId,
    CurrencyCode CurrencyCode,
    decimal Amount,
    string? ReferenceNumber,
    string? Description,
    string IdempotencyKey);

public sealed record SupplierPaymentResultDto(
    Guid LedgerEntryId,
    Guid SupplierId,
    CurrencyCode CurrencyCode,
    decimal Amount,
    decimal RunningBalance,
    DateTime CreatedAtUtc);

public sealed class RecordSupplierPaymentValidator
{
    public Result Validate(RecordSupplierPaymentCommand cmd)
    {
        var errors = new Dictionary<string, string[]>();
        if (cmd.SupplierId == Guid.Empty)
            errors["supplierId"] = ["المورد مطلوب."];
        if (!Enum.IsDefined(cmd.CurrencyCode))
            errors["currencyCode"] = ["العملة يجب أن تكون دينار عراقي أو دولار أمريكي."];
        else if (cmd.Amount <= 0 || MoneyMath.HasExcessPrecision(cmd.Amount, cmd.CurrencyCode))
            errors["amount"] = ["مبلغ سند الصرف يجب أن يكون أكبر من صفر ومطابقاً لدقة العملة."];
        if (string.IsNullOrWhiteSpace(cmd.IdempotencyKey))
            errors["idempotencyKey"] = ["معرف منع التكرار (Idempotency-Key) مطلوب."];
        return errors.Count > 0 ? Result.ValidationFailure("بيانات سند الصرف غير صالحة.", errors) : Result.Success();
    }
}

public sealed class RecordSupplierPaymentHandler(
    ITradeStore store,
    ITransactionRunner tx,
    IIdempotencyStore idempotency,
    ITenantContext tenant,
    ICurrentUser currentUser,
    ITimeProvider clock,
    RecordSupplierPaymentValidator validator)
{
    private const string OperationName = "RecordSupplierPayment";

    public async Task<Result<SupplierPaymentResultDto>> HandleAsync(
        RecordSupplierPaymentCommand cmd,
        CancellationToken ct = default)
    {
        if (!tenant.IsTenantActive)
            return Result<SupplierPaymentResultDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        if (!currentUser.IsInRole(TradeRoles.Owner))
            return Result<SupplierPaymentResultDto>.Forbidden("تسجيل سند صرف للمورد محصور بصلاحية المالك فقط.");

        var validation = validator.Validate(cmd);
        if (!validation.IsSuccess)
            return Result<SupplierPaymentResultDto>.ValidationFailure(validation.ErrorMessage!, validation.ValidationErrors);

        var requestHash = idempotency.ComputeRequestHash(new
        {
            cmd.SupplierId,
            cmd.CurrencyCode,
            Amount = MoneyMath.RoundMoney(cmd.Amount, cmd.CurrencyCode),
            cmd.ReferenceNumber,
            cmd.Description
        });

        var (replay, mismatch) = await idempotency.TryGetReplayAsync(OperationName, cmd.IdempotencyKey, requestHash, ct);
        if (mismatch)
            return Result<SupplierPaymentResultDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<SupplierPaymentResultDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<SupplierPaymentResultDto>.Success(cached, isIdempotentReplay: true)
                : Result<SupplierPaymentResultDto>.Conflict("تعذر قراءة استجابة العملية السابقة.");
        }

        return await tx.ExecuteAsync(async innerCt =>
        {
            var (txReplay, txMismatch) = await idempotency.TryGetReplayAsync(OperationName, cmd.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<SupplierPaymentResultDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<SupplierPaymentResultDto>(txReplay.ResponseBodyJson)!;
                return Result<SupplierPaymentResultDto>.Success(cached, isIdempotentReplay: true);
            }

            var supplier = await store.LockSupplierAsync(cmd.SupplierId, innerCt);
            if (supplier is null || !supplier.IsActive)
                return Result<SupplierPaymentResultDto>.NotFound("المورد المحدد غير موجود أو مؤرشف.");

            var balance = await store.LockSupplierBalanceAsync(cmd.SupplierId, cmd.CurrencyCode, innerCt);
            var amount = MoneyMath.RoundMoney(cmd.Amount, cmd.CurrencyCode);
            var now = clock.UtcNow;

            balance.Balance = MoneyMath.RoundMoney(balance.Balance - amount, cmd.CurrencyCode);
            balance.UpdatedAtUtc = now;

            var entry = new SupplierLedgerEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.TenantId,
                SupplierId = cmd.SupplierId,
                CurrencyCode = cmd.CurrencyCode,
                Debit = amount,
                Credit = 0m,
                RunningBalance = balance.Balance,
                ReferenceNumber = string.IsNullOrWhiteSpace(cmd.ReferenceNumber)
                    ? $"PAY-{now:yyyyMMddHHmmss}"
                    : cmd.ReferenceNumber.Trim(),
                Description = string.IsNullOrWhiteSpace(cmd.Description) ? "سند صرف لمورد" : cmd.Description.Trim(),
                IdempotencyKey = cmd.IdempotencyKey,
                CreatedByUserId = currentUser.UserId,
                CreatedAtUtc = now
            };

            balance.LastUnallocatedPaymentId = entry.Id;
            store.AddSupplierLedgerEntry(entry);

            var dto = new SupplierPaymentResultDto(
                entry.Id,
                entry.SupplierId,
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
            return Result<SupplierPaymentResultDto>.Success(dto);
        }, ct);
    }
}

public sealed class ListSuppliersHandler(ITradeStore store)
{
    public async Task<Result<IReadOnlyList<SupplierDto>>> HandleAsync(CancellationToken ct = default)
    {
        var suppliers = await store.ListSuppliersAsync(ct);
        var balances = await store.ListSupplierBalancesAsync(ct);
        var bySupplier = balances.ToLookup(b => b.SupplierId);

        var list = suppliers
            .Select(s =>
            {
                var iqd = bySupplier[s.Id].FirstOrDefault(b => b.CurrencyCode == CurrencyCode.IQD)?.Balance ?? 0m;
                var usd = bySupplier[s.Id].FirstOrDefault(b => b.CurrencyCode == CurrencyCode.USD)?.Balance ?? 0m;
                return new SupplierDto(s.Id, s.Name, s.Contact, iqd, usd, s.IsActive);
            })
            .ToList();

        return Result<IReadOnlyList<SupplierDto>>.Success(list);
    }
}

public sealed record UpdateSupplierCommand(Guid Id, string Name, string? Contact);

public sealed class UpdateSupplierValidator
{
    public Result Validate(UpdateSupplierCommand cmd)
    {
        var errors = new Dictionary<string, string[]>();
        if (cmd.Id == Guid.Empty)
            errors["id"] = ["معرف المورد مطلوب."];
        if (string.IsNullOrWhiteSpace(cmd.Name))
            errors["name"] = ["اسم المورد مطلوب."];
        return errors.Count > 0 ? Result.ValidationFailure("بيانات تعديل المورد غير صالحة.", errors) : Result.Success();
    }
}

public sealed class UpdateSupplierHandler(
    ITradeStore store,
    ITenantContext tenant,
    UpdateSupplierValidator validator)
{
    public async Task<Result<SupplierDto>> HandleAsync(UpdateSupplierCommand cmd, CancellationToken ct = default)
    {
        if (!tenant.IsTenantActive)
            return Result<SupplierDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var validation = validator.Validate(cmd);
        if (!validation.IsSuccess)
            return Result<SupplierDto>.ValidationFailure(validation.ErrorMessage!, validation.ValidationErrors);

        var supplier = await store.GetSupplierForUpdateAsync(cmd.Id, ct);
        if (supplier is null)
            return Result<SupplierDto>.NotFound("المورد المحدد غير موجود.");
        if (!supplier.IsActive)
            return Result<SupplierDto>.Conflict("لا يمكن تعديل مورد مؤرشف.");

        supplier.Name = cmd.Name.Trim();
        supplier.Contact = string.IsNullOrWhiteSpace(cmd.Contact) ? string.Empty : cmd.Contact.Trim();
        await store.SaveChangesAsync(ct);

        var balances = await store.ListSupplierBalancesAsync(ct);
        var iqd = balances.FirstOrDefault(b => b.SupplierId == supplier.Id && b.CurrencyCode == CurrencyCode.IQD)?.Balance ?? 0m;
        var usd = balances.FirstOrDefault(b => b.SupplierId == supplier.Id && b.CurrencyCode == CurrencyCode.USD)?.Balance ?? 0m;

        return Result<SupplierDto>.Success(new SupplierDto(supplier.Id, supplier.Name, supplier.Contact, iqd, usd, supplier.IsActive));
    }
}

public sealed class ArchiveSupplierHandler(ITradeStore store, ITenantContext tenant, ITransactionRunner transactionRunner)
{
    public async Task<Result> HandleAsync(Guid supplierId, CancellationToken ct = default)
    {
        if (!tenant.IsTenantActive)
            return Result.Forbidden("حساب الشركة غير نشط حالياً.");

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var supplier = await store.LockSupplierAsync(supplierId, innerCt);
            if (supplier is null)
                return Result<bool>.NotFound("المورد المحدد غير موجود.");
            if (supplier.IsActive)
            {
                if (await store.HasNonzeroSupplierBalanceAsync(supplierId, innerCt))
                    return Result<bool>.Conflict("لا يمكن الأرشفة مع وجود رصيد غير مسوّى.");

                supplier.IsActive = false;
                await store.SaveChangesAsync(innerCt);
            }

            return Result<bool>.Success(true);
        }, ct);
    }
}
