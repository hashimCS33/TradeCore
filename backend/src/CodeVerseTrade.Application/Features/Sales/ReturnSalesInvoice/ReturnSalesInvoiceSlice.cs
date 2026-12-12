using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Sales.ReturnSalesInvoice;

public sealed record ReturnSalesInvoiceCommand(Guid InvoiceId, string IdempotencyKey);

public sealed class ReturnSalesInvoiceValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(ReturnSalesInvoiceCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.InvoiceId == Guid.Empty)
            errors["invoiceId"] = ["معرف الفاتورة مطلوب."];
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            errors["idempotencyKey"] = ["معرف منع التكرار مطلوب."];
        return errors;
    }
}

public sealed class ReturnSalesInvoiceHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ITransactionRunner transactionRunner,
    IIdempotencyStore idempotencyStore,
    ITimeProvider timeProvider,
    ReturnSalesInvoiceValidator validator)
{
    private const string OperationName = "ReturnSalesInvoice";

    public async Task<Result<SalesInvoiceDto>> HandleAsync(
        ReturnSalesInvoiceCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<SalesInvoiceDto>.Forbidden("حساب الشركة غير نشط.");
        if (!currentUser.IsInRole(TradeRoles.Owner) && !currentUser.IsInRole(TradeRoles.WarehouseManager))
            return Result<SalesInvoiceDto>.Forbidden("ليس لديك صلاحية تسجيل مرتجع بيع.");

        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<SalesInvoiceDto>.ValidationFailure("بيانات المرتجع غير صالحة.", errors);

        var requestHash = idempotencyStore.ComputeRequestHash(new { request.InvoiceId });
        var (replay, mismatch) = await idempotencyStore.TryGetReplayAsync(
            OperationName, request.IdempotencyKey, requestHash, ct);
        if (mismatch)
            return Result<SalesInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<SalesInvoiceDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<SalesInvoiceDto>.Success(cached, isIdempotentReplay: true)
                : Result<SalesInvoiceDto>.Conflict("تعذر قراءة الاستجابة السابقة.");
        }

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var inv = await store.LockSalesInvoiceWithLinesAsync(request.InvoiceId, innerCt);
            if (inv is null)
                return Result<SalesInvoiceDto>.NotFound("فاتورة البيع غير موجودة.");

            var (txReplay, txMismatch) = await idempotencyStore.TryGetReplayAsync(
                OperationName, request.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<SalesInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<SalesInvoiceDto>(txReplay.ResponseBodyJson)!;
                return Result<SalesInvoiceDto>.Success(cached, isIdempotentReplay: true);
            }

            if (inv.IsReturned)
                return Result<SalesInvoiceDto>.Conflict("تم تسجيل مرتجع لهذه الفاتورة مسبقاً.");

            var customer = await store.LockCustomerAsync(inv.CustomerId, innerCt);
            if (customer?.IsActive != true && inv.TotalAmount > 0m)
                return Result<SalesInvoiceDto>.Conflict("لا يمكن ترحيل الحركة على سجل مؤرشف.");

            var distinctProductIds = inv.Lines.Select(l => l.ProductId).Distinct().OrderBy(id => id).ToList();
            foreach (var pid in distinctProductIds)
            {
                var product = await store.LockProductAsync(pid, innerCt);
                if (product is null)
                    return Result<SalesInvoiceDto>.Conflict("لا يمكن ترحيل الحركة على سجل مؤرشف.");
                // The goods are physically coming back, and a product holding stock must not stay archived.
                product.IsArchived = false;
            }

            var lockedBalances = new Dictionary<Guid, StockBalance>(distinctProductIds.Count);
            foreach (var pid in distinctProductIds)
                lockedBalances[pid] = await store.EnsureAndLockStockBalanceAsync(pid, inv.WarehouseId, innerCt);

            var lockedCosts = new Dictionary<Guid, ProductCost>(distinctProductIds.Count);
            foreach (var pid in distinctProductIds)
                lockedCosts[pid] = await store.LockProductCostAsync(pid, innerCt);

            var custBalance = await store.LockCustomerBalanceAsync(inv.CustomerId, inv.CurrencyCode, innerCt);
            var now = timeProvider.UtcNow;

            foreach (var line in inv.Lines)
            {
                var currentTenantQty = await store.GetTotalTenantProductStockLockedAsync(line.ProductId, innerCt);
                var costRow = lockedCosts[line.ProductId];

                // Convert unit cost back to ProductCost.CostCurrencyCode if sale was cross-currency
                decimal returnUnitCostInCostCurrency;
                if (inv.CurrencyCode == costRow.CostCurrencyCode)
                {
                    returnUnitCostInCostCurrency = line.UnitCostAtSale;
                }
                else
                {
                    var rate = inv.InvoiceExchangeRate > 0m ? inv.InvoiceExchangeRate : 1m;
                    returnUnitCostInCostCurrency = costRow.CostCurrencyCode == CurrencyCode.IQD && inv.CurrencyCode == CurrencyCode.USD
                        ? MoneyMath.RoundCost(line.UnitCostAtSale * rate)
                        : MoneyMath.RoundCost(line.UnitCostAtSale / rate);
                }

                costRow.AverageUnitCost = MoneyMath.ComputeNewMwac(
                    currentTenantQty, costRow.AverageUnitCost, line.Quantity, returnUnitCostInCostCurrency);
                costRow.UpdatedAtUtc = now;

                var bal = lockedBalances[line.ProductId];
                bal.Quantity += line.Quantity;
                bal.UpdatedAtUtc = now;

                store.AddStockMovement(new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    ProductId = line.ProductId,
                    WarehouseId = inv.WarehouseId,
                    Type = MovementType.SalesReturnIn,
                    Quantity = line.Quantity,
                    UnitCostSnapshot = returnUnitCostInCostCurrency,
                    ReferenceNumber = $"RET-{inv.InvoiceNumber}",
                    RelatedEntityId = inv.Id,
                    IdempotencyKey = request.IdempotencyKey,
                    CreatedByUserId = currentUser.UserId,
                    CreatedAtUtc = now
                });
            }

            // Credit full invoice total to customer ledger (preserves customer credit balance for paid,
            // partially paid, and subsequent-receipt invoices without recording fictitious cash refunds).
            var creditAmount = inv.TotalAmount;
            custBalance.Balance = MoneyMath.RoundMoney(custBalance.Balance - creditAmount, inv.CurrencyCode);
            custBalance.UpdatedAtUtc = now;

            if (creditAmount > 0m)
            {
                store.AddCustomerLedgerEntry(new CustomerLedgerEntry
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    CustomerId = inv.CustomerId,
                    CurrencyCode = inv.CurrencyCode,
                    ReferenceNumber = $"RET-{inv.InvoiceNumber}",
                    Description = $"مرتجع فاتورة بيع {inv.InvoiceNumber}",
                    Debit = 0m,
                    Credit = creditAmount,
                    RunningBalance = custBalance.Balance,
                    IdempotencyKey = request.IdempotencyKey,
                    CreatedByUserId = currentUser.UserId,
                    CreatedAtUtc = now
                });
            }

            inv.IsReturned = true;

            var warehouse = await store.GetWarehouseAsync(inv.WarehouseId, innerCt);
            var dto = new SalesInvoiceDto(
                inv.Id, inv.InvoiceNumber, inv.CustomerId, customer?.Name ?? "",
                inv.WarehouseId, warehouse?.Name ?? "", inv.CurrencyCode,
                inv.TotalAmount, inv.PaidAmount, inv.RemainingAmount, inv.TotalCostAtSale,
                inv.CreditOverrideApproved, inv.IsReturned, inv.CreatedAtUtc, []);

            await idempotencyStore.SaveRecordInCurrentTransactionAsync(
                OperationName, request.IdempotencyKey, requestHash, 200, JsonSerializer.Serialize(dto), innerCt);

            await store.SaveChangesAsync(innerCt);
            return Result<SalesInvoiceDto>.Success(dto);
        }, ct);
    }
}
