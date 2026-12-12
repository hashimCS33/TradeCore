using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Inventory.TransferStock;

public sealed record TransferStockCommand(
    Guid ProductId,
    Guid SourceWarehouseId,
    Guid DestinationWarehouseId,
    decimal Quantity,
    string IdempotencyKey);

public sealed record TransferResultDto(
    Guid TransferId,
    Guid ProductId,
    Guid SourceWarehouseId,
    Guid DestinationWarehouseId,
    decimal Quantity,
    decimal SourceRemainingQuantity,
    decimal DestinationNewQuantity,
    DateTime CreatedAtUtc);

public sealed class TransferStockValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(TransferStockCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.ProductId == Guid.Empty)
            errors["productId"] = ["الصنف مطلوب."];
        if (request.SourceWarehouseId == Guid.Empty || request.DestinationWarehouseId == Guid.Empty)
            errors["warehouse"] = ["المخزن المصدر والوجهة مطلوبان."];
        else if (request.SourceWarehouseId == request.DestinationWarehouseId)
            errors["destinationWarehouseId"] = ["لا يمكن اختيار نفس المخزن كمصدر ووجهة للتحويل."];
        if (request.Quantity <= 0 || MoneyMath.HasExcessQuantityPrecision(request.Quantity))
            errors["quantity"] = ["كمية النقل يجب أن تكون أكبر من صفر وبحد أقصى ٣ منازل عشرية."];
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            errors["idempotencyKey"] = ["معرف منع التكرار مطلوب."];
        return errors;
    }
}

public sealed class TransferStockHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ITransactionRunner transactionRunner,
    IIdempotencyStore idempotencyStore,
    ITimeProvider timeProvider,
    TransferStockValidator validator)
{
    private const string OperationName = "TransferStock";

    public async Task<Result<TransferResultDto>> HandleAsync(
        TransferStockCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<TransferResultDto>.Forbidden("حساب الشركة غير نشط.");

        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<TransferResultDto>.ValidationFailure("بيانات التحويل المخزني غير صالحة.", errors);

        var requestHash = idempotencyStore.ComputeRequestHash(request);
        var (replay, mismatch) = await idempotencyStore.TryGetReplayAsync(
            OperationName, request.IdempotencyKey, requestHash, ct);
        if (mismatch)
            return Result<TransferResultDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<TransferResultDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<TransferResultDto>.Success(cached, isIdempotentReplay: true)
                : Result<TransferResultDto>.Failure("تعذر قراءة الاستجابة السابقة.");
        }

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var (txReplay, txMismatch) = await idempotencyStore.TryGetReplayAsync(
                OperationName, request.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<TransferResultDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<TransferResultDto>(txReplay.ResponseBodyJson);
                return cached is not null
                    ? Result<TransferResultDto>.Success(cached, isIdempotentReplay: true)
                    : Result<TransferResultDto>.Failure("تعذر قراءة الاستجابة السابقة.");
            }

            var product = await store.LockProductAsync(request.ProductId, innerCt);
            if (product is null || product.IsArchived)
                return Result<TransferResultDto>.NotFound("الصنف غير موجود أو مؤرشف.");
            var sourceWh = await store.GetWarehouseAsync(request.SourceWarehouseId, innerCt);
            if (sourceWh is null || !sourceWh.IsActive)
                return Result<TransferResultDto>.NotFound("المخزن المصدر غير موجود أو مؤرشف.");
            var destWh = await store.GetWarehouseAsync(request.DestinationWarehouseId, innerCt);
            if (destWh is null || !destWh.IsActive)
                return Result<TransferResultDto>.NotFound("المخزن الوجهة غير موجود أو مؤرشف.");

            // Deterministic ascending warehouse lock order to prevent opposite-transfer deadlocks
            var firstWh = request.SourceWarehouseId.CompareTo(request.DestinationWarehouseId) < 0
                ? request.SourceWarehouseId
                : request.DestinationWarehouseId;
            var secondWh = firstWh == request.SourceWarehouseId
                ? request.DestinationWarehouseId
                : request.SourceWarehouseId;

            var firstBal = await store.EnsureAndLockStockBalanceAsync(request.ProductId, firstWh, innerCt);
            var secondBal = await store.EnsureAndLockStockBalanceAsync(request.ProductId, secondWh, innerCt);

            var sourceBal = firstWh == request.SourceWarehouseId ? firstBal : secondBal;
            var destBal = firstWh == request.DestinationWarehouseId ? firstBal : secondBal;

            if (request.Quantity > sourceBal.Quantity)
                return Result<TransferResultDto>.Conflict(
                    $"كمية النقل ({request.Quantity}) تتجاوز الرصيد المتوفر في المخزن المصدر ({sourceBal.Quantity}).");

            var costRow = await store.LockProductCostAsync(request.ProductId, innerCt);
            var now = timeProvider.UtcNow;
            var transferId = Guid.NewGuid();
            var refNum = $"TRF-{now:yyyyMMdd}-{transferId.ToString("N")[..6].ToUpperInvariant()}";

            sourceBal.Quantity -= request.Quantity;
            sourceBal.UpdatedAtUtc = now;
            destBal.Quantity += request.Quantity;
            destBal.UpdatedAtUtc = now;

            // Paired Out + In movements sharing one TransferId and one CreatedAtUtc
            store.AddStockMovement(new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantContext.TenantId,
                ProductId = request.ProductId,
                WarehouseId = request.SourceWarehouseId,
                Type = MovementType.TransferOut,
                Quantity = request.Quantity,
                UnitCostSnapshot = costRow.AverageUnitCost,
                ReferenceNumber = refNum,
                TransferId = transferId,
                IdempotencyKey = request.IdempotencyKey,
                CreatedByUserId = currentUser.UserId,
                CreatedAtUtc = now
            });

            store.AddStockMovement(new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantContext.TenantId,
                ProductId = request.ProductId,
                WarehouseId = request.DestinationWarehouseId,
                Type = MovementType.TransferIn,
                Quantity = request.Quantity,
                UnitCostSnapshot = costRow.AverageUnitCost,
                ReferenceNumber = refNum,
                TransferId = transferId,
                IdempotencyKey = request.IdempotencyKey,
                CreatedByUserId = currentUser.UserId,
                CreatedAtUtc = now
            });

            var dto = new TransferResultDto(
                transferId, request.ProductId, request.SourceWarehouseId, request.DestinationWarehouseId,
                request.Quantity, sourceBal.Quantity, destBal.Quantity, now);

            await idempotencyStore.SaveRecordInCurrentTransactionAsync(
                OperationName, request.IdempotencyKey, requestHash, 201, JsonSerializer.Serialize(dto), innerCt);

            await store.SaveChangesAsync(innerCt);
            return Result<TransferResultDto>.Success(dto);
        }, ct);
    }
}
