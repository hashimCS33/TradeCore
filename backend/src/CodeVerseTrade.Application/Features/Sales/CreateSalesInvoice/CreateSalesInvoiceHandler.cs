using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;

public sealed class CreateSalesInvoiceHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ITransactionRunner transactionRunner,
    IIdempotencyStore idempotencyStore,
    ITimeProvider timeProvider,
    CreateSalesInvoiceValidator validator)
{
    private const string OperationName = "CreateSalesInvoice";

    public async Task<Result<SalesInvoiceDto>> HandleAsync(
        CreateSalesInvoiceCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<SalesInvoiceDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<SalesInvoiceDto>.ValidationFailure("بيانات فاتورة البيع غير صالحة.", errors);

        var requestHash = idempotencyStore.ComputeRequestHash(request);

        // Fast-path replay check before opening a write transaction
        var (replay, hashMismatch) = await idempotencyStore.TryGetReplayAsync(
            OperationName, request.IdempotencyKey, requestHash, ct);
        if (hashMismatch)
            return Result<SalesInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<SalesInvoiceDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<SalesInvoiceDto>.Success(cached, isIdempotentReplay: true)
                : Result<SalesInvoiceDto>.Failure("تعذر قراءة استجابة العملية السابقة.");
        }

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            // Re-check idempotency inside transaction (handles concurrent duplicate race)
            var (txReplay, txMismatch) = await idempotencyStore.TryGetReplayAsync(
                OperationName, request.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<SalesInvoiceDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<SalesInvoiceDto>(txReplay.ResponseBodyJson);
                return cached is not null
                    ? Result<SalesInvoiceDto>.Success(cached, isIdempotentReplay: true)
                    : Result<SalesInvoiceDto>.Failure("تعذر قراءة استجابة العملية السابقة.");
            }

            var customer = await store.LockCustomerAsync(request.CustomerId, innerCt);
            if (customer is null || !customer.IsActive)
                return Result<SalesInvoiceDto>.NotFound("العميل المحدد غير موجود أو مؤرشف.");

            var warehouse = await store.GetWarehouseAsync(request.WarehouseId, innerCt);
            if (warehouse is null || !warehouse.IsActive)
                return Result<SalesInvoiceDto>.NotFound("المخزن المحدد غير موجود أو مؤرشف.");

            // Aggregate quantities per distinct product sorted ascending (global lock order)
            var distinctProductIds = request.Lines
                .Select(l => l.ProductId)
                .Distinct()
                .OrderBy(id => id)
                .ToList();

            var productsById = new Dictionary<Guid, Product>(distinctProductIds.Count);
            foreach (var productId in distinctProductIds)
            {
                var prod = await store.LockProductAsync(productId, innerCt);
                if (prod is null || prod.IsArchived)
                    return Result<SalesInvoiceDto>.NotFound($"الصنف ({productId}) غير موجود أو مؤرشف.");
                productsById[productId] = prod;
            }

            // Global lock order step 2: lock StockBalance rows sorted (ProductId ASC, WarehouseId ASC)
            var lockedBalances = new Dictionary<Guid, StockBalance>(distinctProductIds.Count);
            foreach (var productId in distinctProductIds)
            {
                lockedBalances[productId] = await store.EnsureAndLockStockBalanceAsync(
                    productId, request.WarehouseId, innerCt);
            }

            // Global lock order step 3: lock ProductCost rows sorted ProductId ASC
            var lockedCosts = new Dictionary<Guid, ProductCost>(distinctProductIds.Count);
            foreach (var productId in distinctProductIds)
            {
                lockedCosts[productId] = await store.LockProductCostAsync(productId, innerCt);
            }

            // Global lock order step 4: lock CustomerCurrencyBalance
            var custBalance = await store.LockCustomerBalanceAsync(
                request.CustomerId, request.CurrencyCode, innerCt);

            // Validate aggregated duplicate-line stock (BUG-010 & BUG-011)
            var requiredQtyByProduct = request.Lines
                .GroupBy(l => l.ProductId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

            foreach (var (productId, reqQty) in requiredQtyByProduct)
            {
                var avail = lockedBalances[productId].Quantity;
                if (reqQty > avail)
                    return Result<SalesInvoiceDto>.Conflict(
                        $"الكمية المطلوبة للصنف «{productsById[productId].Name}» ({reqQty}) تتجاوز الرصيد المتوفر ({avail}).");
            }

            // Calculate authoritative line totals & MWAC COGS
            var now = timeProvider.UtcNow;
            var invoiceId = Guid.NewGuid();
            var invoiceNumber = $"INV-{now:yyyyMMdd}-{invoiceId.ToString("N")[..6].ToUpperInvariant()}";

            decimal totalAmount = 0m;
            decimal totalCostAtSale = 0m;
            var entityLines = new List<SalesInvoiceLine>(request.Lines.Count);
            var dtoLines = new List<SalesInvoiceLineDto>(request.Lines.Count);

            foreach (var reqLine in request.Lines)
            {
                var prod = productsById[reqLine.ProductId];
                var unitPrice = request.CurrencyCode == CurrencyCode.USD ? prod.UsdPrice : prod.IqdPrice;
                var lineTotal = MoneyMath.ComputeLineTotal(reqLine.Quantity, unitPrice, request.CurrencyCode);
                var costRow = lockedCosts[reqLine.ProductId];
                decimal unitCost;
                if (request.CurrencyCode == costRow.CostCurrencyCode)
                {
                    unitCost = costRow.AverageUnitCost;
                }
                else
                {
                    if (request.InvoiceExchangeRate <= 0m || request.InvoiceExchangeRate == 1m)
                        return Result<SalesInvoiceDto>.ValidationFailure(
                            "تحديد سعر صرف صالح (InvoiceExchangeRate) مطلوب عند البيع بعملة مختلفة عن عملة تكلفة الصنف.",
                            new Dictionary<string, string[]>
                            {
                                ["invoiceExchangeRate"] = ["مطلوب سعر صرف صالح (> 0 ومختلف عن 1) عند البيع بعملة مختلفة عن عملة تكلفة الصنف."]
                            });

                    unitCost = costRow.CostCurrencyCode == CurrencyCode.IQD && request.CurrencyCode == CurrencyCode.USD
                        ? MoneyMath.RoundCost(costRow.AverageUnitCost / request.InvoiceExchangeRate)
                        : MoneyMath.RoundCost(costRow.AverageUnitCost * request.InvoiceExchangeRate);
                }
                var lineCost = MoneyMath.RoundCost(reqLine.Quantity * unitCost);

                totalAmount += lineTotal;
                totalCostAtSale += lineCost;

                entityLines.Add(new SalesInvoiceLine
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    SalesInvoiceId = invoiceId,
                    ProductId = prod.Id,
                    Quantity = reqLine.Quantity,
                    UnitPrice = unitPrice,
                    UnitCostAtSale = unitCost,
                    LineTotal = lineTotal
                });

                dtoLines.Add(new SalesInvoiceLineDto(
                    prod.Id, prod.Name, reqLine.Quantity, unitPrice, unitCost, lineTotal));
            }

            var paidAmount = MoneyMath.RoundMoney(request.PaidAmount, request.CurrencyCode);
            if (paidAmount > totalAmount)
                return Result<SalesInvoiceDto>.ValidationFailure("المبلغ المدفوع لا يمكن أن يتجاوز إجمالي الفاتورة.");

            var remainingAmount = MoneyMath.RoundMoney(totalAmount - paidAmount, request.CurrencyCode);
            var creditLimit = request.CurrencyCode == CurrencyCode.USD
                ? customer.UsdCreditLimit
                : customer.IqdCreditLimit;

            var projectedBalance = MoneyMath.RoundMoney(custBalance.Balance + remainingAmount, request.CurrencyCode);
            var overLimit = remainingAmount > 0 && projectedBalance > creditLimit;

            // BUG-007: Server-side Owner RBAC enforcement on credit-limit override
            if (overLimit)
            {
                if (!request.CreditOverrideRequested)
                    return Result<SalesInvoiceDto>.Conflict(
                        "تجاوز سقف الائتمان: يتطلب اعتماد المالك لترحيل هذه الفاتورة الآجلة.");

                if (!currentUser.IsInRole(TradeRoles.Owner))
                    return Result<SalesInvoiceDto>.Forbidden(
                        "اعتماد تجاوز سقف الائتمان محصور بصلاحية المالك فقط.");
            }

            // Deduct stock balances and write StockMovements
            foreach (var (productId, reqQty) in requiredQtyByProduct)
            {
                var bal = lockedBalances[productId];
                bal.Quantity -= reqQty;
                bal.UpdatedAtUtc = now;

                store.AddStockMovement(new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantContext.TenantId,
                    ProductId = productId,
                    WarehouseId = request.WarehouseId,
                    Type = MovementType.SaleOut,
                    Quantity = reqQty,
                    UnitCostSnapshot = lockedCosts[productId].AverageUnitCost,
                    ReferenceNumber = invoiceNumber,
                    RelatedEntityId = invoiceId,
                    IdempotencyKey = request.IdempotencyKey,
                    CreatedByUserId = currentUser.UserId,
                    CreatedAtUtc = now
                });
            }

            // Update CustomerCurrencyBalance & CustomerLedgerEntry
            custBalance.Balance = projectedBalance;
            custBalance.UpdatedAtUtc = now;

            store.AddCustomerLedgerEntry(new CustomerLedgerEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantContext.TenantId,
                CustomerId = customer.Id,
                CurrencyCode = request.CurrencyCode,
                ReferenceNumber = invoiceNumber,
                Description = $"فاتورة بيع {invoiceNumber}",
                Debit = totalAmount,
                Credit = paidAmount,
                RunningBalance = projectedBalance,
                IdempotencyKey = request.IdempotencyKey,
                CreatedByUserId = currentUser.UserId,
                CreatedAtUtc = now
            });

            var invoice = new SalesInvoice
            {
                Id = invoiceId,
                TenantId = tenantContext.TenantId,
                InvoiceNumber = invoiceNumber,
                CustomerId = customer.Id,
                WarehouseId = warehouse.Id,
                CurrencyCode = request.CurrencyCode,
                InvoiceExchangeRate = request.InvoiceExchangeRate <= 0m ? 1m : request.InvoiceExchangeRate,
                TotalAmount = totalAmount,
                PaidAmount = paidAmount,
                RemainingAmount = remainingAmount,
                TotalCostAtSale = MoneyMath.RoundCost(totalCostAtSale),
                CreditOverrideApproved = overLimit && request.CreditOverrideRequested,
                CreditOverrideApprovedByUserId = overLimit ? currentUser.UserId : null,
                IdempotencyKey = request.IdempotencyKey,
                CreatedByUserId = currentUser.UserId,
                CreatedAtUtc = now,
                Lines = entityLines
            };

            store.AddSalesInvoice(invoice);
            await store.MarkUnallocatedPurchasesAsPartiallySoldAsync(distinctProductIds, now, innerCt);

            var dto = new SalesInvoiceDto(
                invoice.Id,
                invoice.InvoiceNumber,
                customer.Id,
                customer.Name,
                warehouse.Id,
                warehouse.Name,
                invoice.CurrencyCode,
                invoice.TotalAmount,
                invoice.PaidAmount,
                invoice.RemainingAmount,
                invoice.TotalCostAtSale,
                invoice.CreditOverrideApproved,
                invoice.IsReturned,
                invoice.CreatedAtUtc,
                dtoLines);

            await idempotencyStore.SaveRecordInCurrentTransactionAsync(
                OperationName,
                request.IdempotencyKey,
                requestHash,
                201,
                JsonSerializer.Serialize(dto),
                innerCt);

            await store.SaveChangesAsync(innerCt);
            return Result<SalesInvoiceDto>.Success(dto);
        }, ct);
    }
}
