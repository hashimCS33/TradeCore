using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;

public sealed class CreatePurchaseInvoiceHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ITransactionRunner transactionRunner,
    IIdempotencyStore idempotencyStore,
    ITimeProvider timeProvider,
    CreatePurchaseInvoiceValidator validator)
{
    private const string OperationName = "CreatePurchaseInvoice";

    public async Task<Result<PurchaseInvoiceDto>> HandleAsync(
        CreatePurchaseInvoiceCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<PurchaseInvoiceDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<PurchaseInvoiceDto>.ValidationFailure("بيانات فاتورة الشراء غير صالحة.", errors);

        var requestHash = idempotencyStore.ComputeRequestHash(request);
        var (replay, mismatch) = await idempotencyStore.TryGetReplayAsync(
            OperationName, request.IdempotencyKey, requestHash, ct);
        if (mismatch)
            return Result<PurchaseInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<PurchaseInvoiceDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<PurchaseInvoiceDto>.Success(cached, isIdempotentReplay: true)
                : Result<PurchaseInvoiceDto>.Failure("تعذر قراءة الاستجابة السابقة.");
        }

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var (txReplay, txMismatch) = await idempotencyStore.TryGetReplayAsync(
                OperationName, request.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<PurchaseInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<PurchaseInvoiceDto>(txReplay.ResponseBodyJson);
                return cached is not null
                    ? Result<PurchaseInvoiceDto>.Success(cached, isIdempotentReplay: true)
                    : Result<PurchaseInvoiceDto>.Failure("تعذر قراءة الاستجابة السابقة.");
            }

            var supplier = await store.LockSupplierAsync(request.SupplierId, innerCt);
            if (supplier is null || !supplier.IsActive)
                return Result<PurchaseInvoiceDto>.NotFound("المورد المحدد غير موجود أو مؤرشف.");

            var warehouse = await store.GetWarehouseAsync(request.WarehouseId, innerCt);
            if (warehouse is null || !warehouse.IsActive)
                return Result<PurchaseInvoiceDto>.NotFound("المخزن المستلم غير موجود أو مؤرشف.");

            var distinctProductIds = request.Lines.Select(l => l.ProductId).Distinct().OrderBy(id => id).ToList();
            foreach (var productId in distinctProductIds)
            {
                var prod = await store.LockProductAsync(productId, innerCt);
                if (prod is null || prod.IsArchived)
                    return Result<PurchaseInvoiceDto>.NotFound($"الصنف ({productId}) غير موجود أو مؤرشف.");
            }

            // Global lock order: StockBalance -> ProductCost -> SupplierCurrencyBalance
            var lockedBalances = new Dictionary<Guid, StockBalance>(distinctProductIds.Count);
            foreach (var productId in distinctProductIds)
                lockedBalances[productId] = await store.EnsureAndLockStockBalanceAsync(productId, request.WarehouseId, innerCt);

            var lockedCosts = new Dictionary<Guid, ProductCost>(distinctProductIds.Count);
            foreach (var productId in distinctProductIds)
                lockedCosts[productId] = await store.LockProductCostAsync(productId, innerCt);

            var supBalance = await store.LockSupplierBalanceAsync(request.SupplierId, request.CurrencyCode, innerCt);
            var voidPaymentCheckpoint = supBalance.Balance >= 0m
                ? supBalance.LastUnallocatedPaymentId ?? Guid.Empty
                : (Guid?)null;
            var preReceipt = new Dictionary<Guid, (decimal Quantity, decimal Mwac)>(distinctProductIds.Count);
            foreach (var productId in distinctProductIds)
                preReceipt[productId] = (
                    await store.GetTotalTenantProductStockLockedAsync(productId, innerCt),
                    lockedCosts[productId].AverageUnitCost);

            var now = timeProvider.UtcNow;
            var purchaseId = Guid.NewGuid();
            var invoiceNumber = $"PUR-{now:yyyyMMdd}-{purchaseId.ToString("N")[..6].ToUpperInvariant()}";

            decimal totalAmount = 0m;
            var entityLines = new List<PurchaseInvoiceLine>(request.Lines.Count);

            foreach (var reqLine in request.Lines)
            {
                var lineTotal = MoneyMath.ComputeLineTotal(reqLine.Quantity, reqLine.UnitCost, request.CurrencyCode);
                totalAmount += lineTotal;

                var costRow = lockedCosts[reqLine.ProductId];
                decimal unitCostInCostCurrency;
                if (costRow.CostCurrencyCode == request.CurrencyCode)
                {
                    unitCostInCostCurrency = MoneyMath.RoundCost(reqLine.UnitCost);
                }
                else
                {
                    if (request.InvoiceExchangeRate <= 0m || request.InvoiceExchangeRate == 1m)
                        return Result<PurchaseInvoiceDto>.ValidationFailure(
                            "تحديد سعر صرف صالح (InvoiceExchangeRate) مطلوب عند الشراء بعملة مختلفة عن عملة تكلفة الصنف.",
                            new Dictionary<string, string[]>
                            {
                                ["invoiceExchangeRate"] = ["مطلوب سعر صرف صالح (> 0 ومختلف عن 1) عند الشراء بعملة مختلفة عن عملة تكلفة الصنف."]
                            });

                    // Exchange rate is always IQD per 1 USD (e.g. 1500):
                    // USD purchase -> IQD cost multiplies; IQD purchase -> USD cost divides.
                    unitCostInCostCurrency = request.CurrencyCode == CurrencyCode.USD && costRow.CostCurrencyCode == CurrencyCode.IQD
                        ? MoneyMath.RoundCost(reqLine.UnitCost * request.InvoiceExchangeRate)
                        : MoneyMath.RoundCost(reqLine.UnitCost / request.InvoiceExchangeRate);
                }

                // Compute tenant-wide MWAC before incrementing StockBalance
                var currentTenantQty = await store.GetTotalTenantProductStockLockedAsync(reqLine.ProductId, innerCt);
                costRow.AverageUnitCost = MoneyMath.ComputeNewMwac(
                    currentTenantQty, costRow.AverageUnitCost, reqLine.Quantity, unitCostInCostCurrency);
                costRow.UpdatedAtUtc = now;

                var bal = lockedBalances[reqLine.ProductId];
                bal.Quantity += reqLine.Quantity;
                bal.UpdatedAtUtc = now;

                entityLines.Add(new PurchaseInvoiceLine
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    PurchaseInvoiceId = purchaseId,
                    ProductId = reqLine.ProductId,
                    Quantity = reqLine.Quantity,
                    UnitCost = reqLine.UnitCost,
                    UnitCostInCostCurrency = unitCostInCostCurrency,
                    PreReceiptQuantity = preReceipt[reqLine.ProductId].Quantity,
                    PreReceiptMwac = preReceipt[reqLine.ProductId].Mwac,
                    LineTotal = lineTotal
                });

                store.AddStockMovement(new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    ProductId = reqLine.ProductId,
                    WarehouseId = request.WarehouseId,
                    Type = MovementType.PurchaseIn,
                    Quantity = reqLine.Quantity,
                    UnitCostSnapshot = unitCostInCostCurrency,
                    ReferenceNumber = invoiceNumber,
                    RelatedEntityId = purchaseId,
                    IdempotencyKey = request.IdempotencyKey,
                    CreatedByUserId = currentUser.UserId,
                    CreatedAtUtc = now
                });
            }

            var paidAmount = MoneyMath.RoundMoney(request.PaidAmount, request.CurrencyCode);
            if (paidAmount > totalAmount)
                return Result<PurchaseInvoiceDto>.ValidationFailure("المبلغ المدفوع لا يمكن أن يتجاوز إجمالي فاتورة الشراء.");

            var remainingAmount = MoneyMath.RoundMoney(totalAmount - paidAmount, request.CurrencyCode);
            supBalance.Balance = MoneyMath.RoundMoney(supBalance.Balance + remainingAmount, request.CurrencyCode);
            supBalance.UpdatedAtUtc = now;

            store.AddSupplierLedgerEntry(new SupplierLedgerEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantContext.TenantId,
                SupplierId = supplier.Id,
                CurrencyCode = request.CurrencyCode,
                ReferenceNumber = invoiceNumber,
                Description = $"فاتورة شراء {invoiceNumber}",
                Credit = totalAmount,
                Debit = paidAmount,
                RunningBalance = supBalance.Balance,
                IdempotencyKey = request.IdempotencyKey,
                CreatedByUserId = currentUser.UserId,
                CreatedAtUtc = now
            });

            var purchase = new PurchaseInvoice
            {
                Id = purchaseId,
                TenantId = tenantContext.TenantId,
                InvoiceNumber = invoiceNumber,
                SupplierId = supplier.Id,
                WarehouseId = warehouse.Id,
                CurrencyCode = request.CurrencyCode,
                InvoiceExchangeRate = request.InvoiceExchangeRate,
                TotalAmount = totalAmount,
                PaidAmount = paidAmount,
                RemainingAmount = remainingAmount,
                Status = PurchaseStatus.Unallocated,
                VoidPaymentCheckpoint = paidAmount == 0m ? voidPaymentCheckpoint : null,
                IdempotencyKey = request.IdempotencyKey,
                CreatedByUserId = currentUser.UserId,
                CreatedAtUtc = now,
                Lines = entityLines
            };
            store.AddPurchaseInvoice(purchase);

            var dto = new PurchaseInvoiceDto(
                purchase.Id,
                purchase.InvoiceNumber,
                supplier.Id,
                supplier.Name,
                warehouse.Id,
                warehouse.Name,
                purchase.CurrencyCode,
                purchase.TotalAmount,
                purchase.PaidAmount,
                purchase.RemainingAmount,
                entityLines.Count,
                purchase.Status,
                purchase.CreatedAtUtc);

            // SQL generates the post-receipt tokens; both saves are in the same transaction.
            await store.SaveChangesAsync(innerCt);
            foreach (var line in entityLines)
            {
                var stockVersion = lockedBalances[line.ProductId].RowVersion;
                var costVersion = lockedCosts[line.ProductId].RowVersion;
                line.ReceiptInventoryVersion = stockVersion.AsSpan().SequenceCompareTo(costVersion) >= 0
                    ? stockVersion : costVersion;
            }

            await idempotencyStore.SaveRecordInCurrentTransactionAsync(
                OperationName,
                request.IdempotencyKey,
                requestHash,
                201,
                JsonSerializer.Serialize(dto),
                innerCt);

            await store.SaveChangesAsync(innerCt);
            return Result<PurchaseInvoiceDto>.Success(dto);
        }, ct);
    }
}
