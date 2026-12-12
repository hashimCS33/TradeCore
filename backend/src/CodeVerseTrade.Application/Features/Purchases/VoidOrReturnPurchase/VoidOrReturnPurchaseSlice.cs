using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Purchases.VoidOrReturnPurchase;

public sealed record VoidPurchaseInvoiceCommand(Guid PurchaseId, string IdempotencyKey);

public sealed record PurchaseReturnLineRequest(Guid ProductId, decimal ReturnedQuantity);

public sealed record ReturnPurchaseInvoiceCommand(
    Guid PurchaseId,
    string IdempotencyKey,
    decimal? ConfirmedCreditNoteAmount,
    IReadOnlyList<PurchaseReturnLineRequest>? ReturnedLines = null);

public sealed class VoidPurchaseValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(Guid purchaseId, string idempotencyKey)
    {
        var errors = new Dictionary<string, string[]>();
        if (purchaseId == Guid.Empty) errors["purchaseId"] = ["معرف فاتورة الشراء مطلوب."];
        if (string.IsNullOrWhiteSpace(idempotencyKey)) errors["idempotencyKey"] = ["معرف منع التكرار مطلوب."];
        return errors;
    }
}

public sealed class VoidPurchaseInvoiceHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ITransactionRunner transactionRunner,
    IIdempotencyStore idempotencyStore,
    ITimeProvider timeProvider,
    VoidPurchaseValidator validator)
{
    private const string OperationName = "VoidPurchaseInvoice";

    public async Task<Result<PurchaseInvoiceDto>> HandleAsync(
        VoidPurchaseInvoiceCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<PurchaseInvoiceDto>.Forbidden("حساب الشركة غير نشط.");

        if (!currentUser.IsInRole(TradeRoles.Owner))
            return Result<PurchaseInvoiceDto>.Forbidden("إلغاء فاتورة الشراء يتطلب صلاحية المالك.");

        var errors = validator.Validate(request.PurchaseId, request.IdempotencyKey);
        if (errors.Count > 0)
            return Result<PurchaseInvoiceDto>.ValidationFailure("بيانات إلغاء الشراء غير صالحة.", errors);

        var requestHash = idempotencyStore.ComputeRequestHash(new { request.PurchaseId });
        var (replay, mismatch) = await idempotencyStore.TryGetReplayAsync(
            OperationName, request.IdempotencyKey, requestHash, ct);
        if (mismatch)
            return Result<PurchaseInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<PurchaseInvoiceDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<PurchaseInvoiceDto>.Success(cached, isIdempotentReplay: true)
                : Result<PurchaseInvoiceDto>.Conflict("تعذر قراءة الاستجابة السابقة.");
        }

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var invoice = await store.GetPurchaseInvoiceWithLinesAsync(request.PurchaseId, innerCt);
            if (invoice is null)
                return Result<PurchaseInvoiceDto>.NotFound("فاتورة الشراء غير موجودة.");

            var supplier = await store.LockSupplierAsync(invoice.SupplierId, innerCt);
            var distinctProductIds = invoice.Lines.Select(l => l.ProductId).Distinct().OrderBy(id => id).ToList();
            foreach (var pid in distinctProductIds)
                await store.LockProductAsync(pid, innerCt);

            // Sales mark purchase status while holding the same product locks.
            var pur = await store.LockPurchaseInvoiceWithLinesAsync(request.PurchaseId, innerCt);
            if (pur is null)
                return Result<PurchaseInvoiceDto>.NotFound("فاتورة الشراء غير موجودة.");

            var (txReplay, txMismatch) = await idempotencyStore.TryGetReplayAsync(
                OperationName, request.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<PurchaseInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<PurchaseInvoiceDto>(txReplay.ResponseBodyJson)!;
                return Result<PurchaseInvoiceDto>.Success(cached, isIdempotentReplay: true);
            }

            if (pur.Status is PurchaseStatus.Voided or PurchaseStatus.CreditNoteIssued)
                return Result<PurchaseInvoiceDto>.Conflict("تمت معالجة فاتورة الشراء هذه مسبقاً.");

            if (pur.Status == PurchaseStatus.PartiallySold)
                return Result<PurchaseInvoiceDto>.Conflict(
                    "تم بيع جزء من البضاعة بعد هذه الشحنة — لا يمكن إلغاء الفاتورة مباشرة؛ استخدم مرتجع مشتريات / إشعار دائن.");

            if (supplier?.IsActive != true)
                return Result<PurchaseInvoiceDto>.Conflict("لا يمكن ترحيل الحركة على سجل مؤرشف.");

            var lockedBalances = new Dictionary<Guid, StockBalance>(distinctProductIds.Count);
            foreach (var pid in distinctProductIds)
                lockedBalances[pid] = await store.EnsureAndLockStockBalanceAsync(pid, pur.WarehouseId, innerCt);

            var lockedCosts = new Dictionary<Guid, ProductCost>(distinctProductIds.Count);
            foreach (var pid in distinctProductIds)
                lockedCosts[pid] = await store.LockProductCostAsync(pid, innerCt);

            var supBalance = await store.LockSupplierBalanceAsync(pur.SupplierId, pur.CurrencyCode, innerCt);
            if (pur.PaidAmount != 0m || pur.RemainingAmount != pur.TotalAmount
                || pur.VoidPaymentCheckpoint != (supBalance.LastUnallocatedPaymentId ?? Guid.Empty)
                || supBalance.Balance < pur.TotalAmount)
                return Result<PurchaseInvoiceDto>.Conflict(
                    "لا يمكن إثبات أن الفاتورة غير مسددة. استخدم إشعاراً دائناً مؤكداً من المورد.");

            var now = timeProvider.UtcNow;
            foreach (var lines in pur.Lines.GroupBy(l => l.ProductId))
            {
                var pid = lines.Key;
                var requiredQty = lines.Sum(l => l.Quantity);
                if (lockedBalances[pid].Quantity < requiredQty)
                    return Result<PurchaseInvoiceDto>.Conflict(
                        "لا يمكن إلغاء فاتورة الشراء لعدم توفر الكمية الكاملة في المخزن — استخدم مرتجع المشتريات / إشعار دائن.");

                var totalTenantQty = await store.GetTotalTenantProductStockLockedAsync(pid, innerCt);
                var latestStockVersion = await store.GetLatestStockBalanceVersionAsync(pid, innerCt);
                var cost = lockedCosts[pid];
                var inventoryVersion = latestStockVersion.AsSpan().SequenceCompareTo(cost.RowVersion) >= 0
                    ? latestStockVersion : cost.RowVersion;
                var snapshot = lines.First();
                if (snapshot.PreReceiptMwac is not decimal previousMwac || previousMwac < 0m
                    || snapshot.PreReceiptQuantity != totalTenantQty - requiredQty
                    || !inventoryVersion.AsSpan().SequenceEqual(snapshot.ReceiptInventoryVersion))
                    return Result<PurchaseInvoiceDto>.Conflict(
                        "تعذر إثبات إمكانية استعادة تكلفة المخزون بدقة. لم تُلغَ فاتورة الشراء.");

                cost.AverageUnitCost = previousMwac;
                cost.UpdatedAtUtc = now;
            }

            foreach (var line in pur.Lines)
            {
                var bal = lockedBalances[line.ProductId];
                bal.Quantity -= line.Quantity;
                bal.UpdatedAtUtc = now;

                store.AddStockMovement(new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    ProductId = line.ProductId,
                    WarehouseId = pur.WarehouseId,
                    Type = MovementType.PurchaseVoidOut,
                    Quantity = line.Quantity,
                    UnitCostSnapshot = line.UnitCostInCostCurrency,
                    ReferenceNumber = $"VOID-{pur.InvoiceNumber}",
                    RelatedEntityId = pur.Id,
                    IdempotencyKey = request.IdempotencyKey,
                    CreatedByUserId = currentUser.UserId,
                    CreatedAtUtc = now
                });
            }

            supBalance.Balance = MoneyMath.RoundMoney(supBalance.Balance - pur.RemainingAmount, pur.CurrencyCode);
            supBalance.UpdatedAtUtc = now;

            if (pur.RemainingAmount > 0)
            {
                store.AddSupplierLedgerEntry(new SupplierLedgerEntry
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    SupplierId = pur.SupplierId,
                    CurrencyCode = pur.CurrencyCode,
                    ReferenceNumber = $"VOID-{pur.InvoiceNumber}",
                    Description = $"إلغاء فاتورة شراء {pur.InvoiceNumber}",
                    Credit = 0m,
                    Debit = pur.RemainingAmount,
                    RunningBalance = supBalance.Balance,
                    IdempotencyKey = request.IdempotencyKey,
                    CreatedByUserId = currentUser.UserId,
                    CreatedAtUtc = now
                });
            }

            pur.Status = PurchaseStatus.Voided;
            pur.RemainingAmount = 0m;

            var warehouse = await store.GetWarehouseAsync(pur.WarehouseId, innerCt);
            var dto = new PurchaseInvoiceDto(
                pur.Id, pur.InvoiceNumber, pur.SupplierId, supplier?.Name ?? "",
                pur.WarehouseId, warehouse?.Name ?? "", pur.CurrencyCode,
                pur.TotalAmount, pur.PaidAmount, pur.RemainingAmount, pur.Lines.Count, pur.Status, pur.CreatedAtUtc);

            await idempotencyStore.SaveRecordInCurrentTransactionAsync(
                OperationName, request.IdempotencyKey, requestHash, 200, JsonSerializer.Serialize(dto), innerCt);

            await store.SaveChangesAsync(innerCt);
            return Result<PurchaseInvoiceDto>.Success(dto);
        }, ct);
    }
}

public sealed class ReturnPurchaseInvoiceHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ITransactionRunner transactionRunner,
    IIdempotencyStore idempotencyStore,
    ITimeProvider timeProvider,
    VoidPurchaseValidator validator)
{
    private const string OperationName = "ReturnPurchaseInvoice";

    public async Task<Result<PurchaseInvoiceDto>> HandleAsync(
        ReturnPurchaseInvoiceCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<PurchaseInvoiceDto>.Forbidden("حساب الشركة غير نشط.");

        if (!currentUser.IsInRole(TradeRoles.Owner))
            return Result<PurchaseInvoiceDto>.Forbidden("إصدار إشعار دائن للمورد يتطلب صلاحية المالك.");

        var errors = validator.Validate(request.PurchaseId, request.IdempotencyKey);
        if (errors.Count > 0)
            return Result<PurchaseInvoiceDto>.ValidationFailure("بيانات المرتجع غير صالحة.", errors);
        if (request.ConfirmedCreditNoteAmount is null)
            return Result<PurchaseInvoiceDto>.ValidationFailure("يجب تأكيد مبلغ إشعار المورد الدائن.");

        if (request.ReturnedLines?.Any(l => l is null) == true)
            return Result<PurchaseInvoiceDto>.ValidationFailure("سطور المرتجع الفعلي تحتوي على سطر فارغ.");

        var normalizedReturnedLines = (request.ReturnedLines ?? [])
            .OrderBy(l => l.ProductId)
            .ToList();

        var seenProducts = new HashSet<Guid>();
        foreach (var rl in normalizedReturnedLines)
        {
            if (rl.ProductId == Guid.Empty)
                return Result<PurchaseInvoiceDto>.ValidationFailure("معرف الصنف في سطور المرتجع غير صالح.");
            if (!seenProducts.Add(rl.ProductId))
                return Result<PurchaseInvoiceDto>.ValidationFailure("لا يمكن تكرار نفس الصنف في سطور المرتجع الفعلي.");
            if (rl.ReturnedQuantity < 0m || MoneyMath.HasExcessQuantityPrecision(rl.ReturnedQuantity))
                return Result<PurchaseInvoiceDto>.ValidationFailure("كمية المرتجع الفعلي يجب أن تكون صفراً أو أكثر وبحد أقصى 3 منازل عشرية.");
        }

        var requestHash = idempotencyStore.ComputeRequestHash(new
        {
            request.PurchaseId,
            request.ConfirmedCreditNoteAmount,
            ReturnedLines = normalizedReturnedLines
        });
        var (replay, mismatch) = await idempotencyStore.TryGetReplayAsync(
            OperationName, request.IdempotencyKey, requestHash, ct);
        if (mismatch)
            return Result<PurchaseInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<PurchaseInvoiceDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<PurchaseInvoiceDto>.Success(cached, isIdempotentReplay: true)
                : Result<PurchaseInvoiceDto>.Conflict("تعذر قراءة الاستجابة السابقة.");
        }

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var invoice = await store.GetPurchaseInvoiceWithLinesAsync(request.PurchaseId, innerCt);
            if (invoice is null)
                return Result<PurchaseInvoiceDto>.NotFound("فاتورة الشراء غير موجودة.");

            var supplier = await store.LockSupplierAsync(invoice.SupplierId, innerCt);
            var distinctProductIds = invoice.Lines.Select(l => l.ProductId).Distinct().OrderBy(id => id).ToList();
            foreach (var pid in distinctProductIds)
                await store.LockProductAsync(pid, innerCt);

            // Sales mark purchase status while holding the same product locks.
            var pur = await store.LockPurchaseInvoiceWithLinesAsync(request.PurchaseId, innerCt);
            if (pur is null)
                return Result<PurchaseInvoiceDto>.NotFound("فاتورة الشراء غير موجودة.");

            var (txReplay, txMismatch) = await idempotencyStore.TryGetReplayAsync(
                OperationName, request.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<PurchaseInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<PurchaseInvoiceDto>(txReplay.ResponseBodyJson)!;
                return Result<PurchaseInvoiceDto>.Success(cached, isIdempotentReplay: true);
            }

            if (pur.Status is PurchaseStatus.Voided or PurchaseStatus.CreditNoteIssued)
                return Result<PurchaseInvoiceDto>.Conflict("تمت معالجة فاتورة الشراء هذه مسبقاً.");

            if (request.ConfirmedCreditNoteAmount != pur.TotalAmount || pur.TotalAmount <= 0m)
                return Result<PurchaseInvoiceDto>.ValidationFailure("يجب أن يطابق مبلغ الإشعار الدائن كامل مبلغ الفاتورة.");

            if (supplier?.IsActive != true)
                return Result<PurchaseInvoiceDto>.Conflict("لا يمكن ترحيل الحركة على سجل مؤرشف.");

            var purchasedByProduct = pur.Lines
                .GroupBy(l => l.ProductId)
                .ToDictionary(
                    g => g.Key,
                    g => (
                        TotalQty: g.Sum(x => x.Quantity),
                        WeightedUnitCostInCostCurrency: MoneyMath.RoundCost(
                            g.Sum(x => x.Quantity * x.UnitCostInCostCurrency) / g.Sum(x => x.Quantity))));

            foreach (var rl in normalizedReturnedLines)
            {
                if (!purchasedByProduct.TryGetValue(rl.ProductId, out var purchased))
                    return Result<PurchaseInvoiceDto>.ValidationFailure("الصنف المحدد للمرتجع الفعلي غير موجود ضمن هذه الفاتورة.");
                if (rl.ReturnedQuantity > purchased.TotalQty)
                    return Result<PurchaseInvoiceDto>.ValidationFailure("كمية المرتجع الفعلي تتجاوز الكمية المشتراة في الفاتورة.");
            }

            var lockedBalances = new Dictionary<Guid, StockBalance>(distinctProductIds.Count);
            foreach (var pid in distinctProductIds)
                lockedBalances[pid] = await store.EnsureAndLockStockBalanceAsync(pid, pur.WarehouseId, innerCt);

            foreach (var rl in normalizedReturnedLines)
            {
                if (rl.ReturnedQuantity > 0m && lockedBalances[rl.ProductId].Quantity < rl.ReturnedQuantity)
                    return Result<PurchaseInvoiceDto>.Conflict(
                        "الكمية المتوفرة في المخزن غير كافية لتنفيذ المرتجع الفعلي المحدد.");
            }

            var lockedCosts = new Dictionary<Guid, ProductCost>(distinctProductIds.Count);
            foreach (var pid in distinctProductIds)
                lockedCosts[pid] = await store.LockProductCostAsync(pid, innerCt);

            var supBalance = await store.LockSupplierBalanceAsync(pur.SupplierId, pur.CurrencyCode, innerCt);
            var now = timeProvider.UtcNow;

            // Deduct ONLY explicitly confirmed physical returned quantities (never infer via Math.Min).
            foreach (var rl in normalizedReturnedLines)
            {
                if (rl.ReturnedQuantity <= 0m)
                    continue;

                var bal = lockedBalances[rl.ProductId];
                var currentAvg = lockedCosts[rl.ProductId].AverageUnitCost;
                var originalUnitCost = purchasedByProduct[rl.ProductId].WeightedUnitCostInCostCurrency;

                bal.Quantity -= rl.ReturnedQuantity;
                bal.UpdatedAtUtc = now;

                store.AddStockMovement(new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    ProductId = rl.ProductId,
                    WarehouseId = pur.WarehouseId,
                    Type = MovementType.PurchaseReturnOut,
                    Quantity = rl.ReturnedQuantity,
                    UnitCostSnapshot = currentAvg,
                    ReferenceNumber = $"CN-{pur.InvoiceNumber}",
                    RelatedEntityId = pur.Id,
                    IdempotencyKey = request.IdempotencyKey,
                    CreatedByUserId = currentUser.UserId,
                    CreatedAtUtc = now
                });

                var variance = MoneyMath.ComputeCostVariance(originalUnitCost, currentAvg, rl.ReturnedQuantity);
                store.AddCostVarianceAudit(new CostVarianceAudit
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    PurchaseInvoiceId = pur.Id,
                    ProductId = rl.ProductId,
                    ReturnedQuantity = rl.ReturnedQuantity,
                    OriginalUnitCost = originalUnitCost,
                    CurrentAvgCost = currentAvg,
                    VarianceAmount = variance,
                    CreatedByUserId = currentUser.UserId,
                    CreatedAtUtc = now
                });
            }

            // The supplier's confirmed credit is separate from the value of stock actually returned.
            var creditAmt = pur.TotalAmount;
            supBalance.Balance = MoneyMath.RoundMoney(supBalance.Balance - creditAmt, pur.CurrencyCode);
            supBalance.UpdatedAtUtc = now;

            if (creditAmt > 0)
            {
                store.AddSupplierLedgerEntry(new SupplierLedgerEntry
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    SupplierId = pur.SupplierId,
                    CurrencyCode = pur.CurrencyCode,
                    ReferenceNumber = $"CN-{pur.InvoiceNumber}",
                    Description = $"إشعار دائن / مرتجع مشتريات {pur.InvoiceNumber}",
                    Credit = 0m,
                    Debit = creditAmt,
                    RunningBalance = supBalance.Balance,
                    IdempotencyKey = request.IdempotencyKey,
                    CreatedByUserId = currentUser.UserId,
                    CreatedAtUtc = now
                });
            }

            pur.Status = PurchaseStatus.CreditNoteIssued;
            pur.RemainingAmount = 0m;

            var warehouse = await store.GetWarehouseAsync(pur.WarehouseId, innerCt);
            var dto = new PurchaseInvoiceDto(
                pur.Id, pur.InvoiceNumber, pur.SupplierId, supplier?.Name ?? "",
                pur.WarehouseId, warehouse?.Name ?? "", pur.CurrencyCode,
                pur.TotalAmount, pur.PaidAmount, pur.RemainingAmount, pur.Lines.Count, pur.Status, pur.CreatedAtUtc);

            await idempotencyStore.SaveRecordInCurrentTransactionAsync(
                OperationName, request.IdempotencyKey, requestHash, 200, JsonSerializer.Serialize(dto), innerCt);

            await store.SaveChangesAsync(innerCt);
            return Result<PurchaseInvoiceDto>.Success(dto);
        }, ct);
    }
}
