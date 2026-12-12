using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Inventory.AdjustStock;

public sealed record AdjustStockCommand(
    Guid ProductId,
    Guid WarehouseId,
    MovementType AdjustmentType,
    decimal Quantity,
    string ReasonCode,
    string Notes,
    string IdempotencyKey);

public sealed record AdjustStockResultDto(
    Guid MovementId,
    Guid ProductId,
    Guid WarehouseId,
    MovementType AdjustmentType,
    decimal Quantity,
    decimal NewBalance,
    string ReferenceNumber,
    DateTime CreatedAtUtc);

public sealed class AdjustStockValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(AdjustStockCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.ProductId == Guid.Empty)
            errors["productId"] = ["الصنف مطلوب."];
        if (request.WarehouseId == Guid.Empty)
            errors["warehouseId"] = ["المخزن مطلوب."];
        if (request.AdjustmentType != MovementType.AdjustmentIn && request.AdjustmentType != MovementType.AdjustmentOut)
            errors["adjustmentType"] = ["نوع التسوية يجب أن يكون AdjustmentIn أو AdjustmentOut فقط."];
        if (request.Quantity <= 0 || MoneyMath.HasExcessQuantityPrecision(request.Quantity))
            errors["quantity"] = ["كمية التسوية يجب أن تكون أكبر من صفر وبحد أقصى 3 منازل عشرية."];
        if (string.IsNullOrWhiteSpace(request.ReasonCode) || request.ReasonCode.Trim().Length > 40)
            errors["reasonCode"] = ["رمز سبب التسوية مطلوب (1-40 حرفاً)."];
        if (string.IsNullOrWhiteSpace(request.Notes) || request.Notes.Trim().Length > 250)
            errors["notes"] = ["ملاحظات سبب التسوية مطلوبة (1-250 حرفاً)."];
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 128)
            errors["idempotencyKey"] = ["معرف منع التكرار (Idempotency-Key) مطلوب."];
        return errors;
    }
}

public sealed class AdjustStockHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ITransactionRunner transactionRunner,
    IIdempotencyStore idempotencyStore,
    ITimeProvider timeProvider,
    AdjustStockValidator validator)
{
    private const string OperationName = "AdjustStock";

    public async Task<Result<AdjustStockResultDto>> HandleAsync(
        AdjustStockCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<AdjustStockResultDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<AdjustStockResultDto>.ValidationFailure("بيانات التسوية المخزنية غير صالحة.", errors);

        var requestHash = idempotencyStore.ComputeRequestHash(new
        {
            request.ProductId,
            request.WarehouseId,
            request.AdjustmentType,
            request.Quantity,
            ReasonCode = request.ReasonCode.Trim().ToUpperInvariant(),
            Notes = request.Notes.Trim()
        });

        var (replay, mismatch) = await idempotencyStore.TryGetReplayAsync(
            OperationName, request.IdempotencyKey, requestHash, ct);
        if (mismatch)
            return Result<AdjustStockResultDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<AdjustStockResultDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<AdjustStockResultDto>.Success(cached, isIdempotentReplay: true)
                : Result<AdjustStockResultDto>.Failure("تعذر قراءة الاستجابة السابقة.");
        }

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var (txReplay, txMismatch) = await idempotencyStore.TryGetReplayAsync(
                OperationName, request.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<AdjustStockResultDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<AdjustStockResultDto>(txReplay.ResponseBodyJson);
                return cached is not null
                    ? Result<AdjustStockResultDto>.Success(cached, isIdempotentReplay: true)
                    : Result<AdjustStockResultDto>.Failure("تعذر قراءة الاستجابة السابقة.");
            }

            var product = await store.LockProductAsync(request.ProductId, innerCt);
            if (product is null || product.IsArchived)
                return Result<AdjustStockResultDto>.NotFound("الصنف غير موجود أو مؤرشف.");

            var warehouse = await store.GetWarehouseAsync(request.WarehouseId, innerCt);
            if (warehouse is null || !warehouse.IsActive)
                return Result<AdjustStockResultDto>.NotFound("المخزن غير موجود أو مؤرشف.");

            // Global lock order: StockBalance -> ProductCost
            var bal = await store.EnsureAndLockStockBalanceAsync(request.ProductId, request.WarehouseId, innerCt);
            var costRow = await store.LockProductCostAsync(request.ProductId, innerCt);

            var delta = request.AdjustmentType == MovementType.AdjustmentIn
                ? request.Quantity
                : -request.Quantity;

            if (bal.Quantity + delta < 0m)
                return Result<AdjustStockResultDto>.Conflict(
                    $"لا يمكن تنفيذ تسوية صرف تتجاوز الرصيد المتوفر ({bal.Quantity}).");

            var now = timeProvider.UtcNow;
            var movementId = Guid.NewGuid();
            var reasonUpper = request.ReasonCode.Trim().ToUpperInvariant();
            var refNum = $"ADJ-{reasonUpper}-{movementId.ToString("N")[..6].ToUpperInvariant()}";
            if (refNum.Length > 80) refNum = refNum[..80];

            bal.Quantity += delta;
            bal.UpdatedAtUtc = now;

            store.AddStockMovement(new StockMovement
            {
                Id = movementId,
                TenantId = tenantContext.TenantId,
                ProductId = request.ProductId,
                WarehouseId = request.WarehouseId,
                Type = request.AdjustmentType,
                Quantity = request.Quantity,
                UnitCostSnapshot = costRow.AverageUnitCost,
                ReferenceNumber = refNum,
                IdempotencyKey = request.IdempotencyKey,
                CreatedByUserId = currentUser.UserId,
                CreatedAtUtc = now
            });

            var dto = new AdjustStockResultDto(
                movementId,
                request.ProductId,
                request.WarehouseId,
                request.AdjustmentType,
                request.Quantity,
                bal.Quantity,
                refNum,
                now);

            await idempotencyStore.SaveRecordInCurrentTransactionAsync(
                OperationName, request.IdempotencyKey, requestHash, 201, JsonSerializer.Serialize(dto), innerCt);

            await store.SaveChangesAsync(innerCt);
            return Result<AdjustStockResultDto>.Success(dto);
        }, ct);
    }
}
