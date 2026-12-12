using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Inventory.Stocktake;

public sealed record StocktakeCountItem(Guid ProductId, decimal CountedQuantity, byte[]? BookRowVersion = null);

public sealed record SubmitStocktakeCommand(Guid WarehouseId, IReadOnlyList<StocktakeCountItem> Items);

public sealed record ApproveStocktakeCommand(Guid SessionId, string IdempotencyKey);

public sealed record StocktakeLineDto(
    Guid ProductId,
    decimal BookQuantity,
    decimal CountedQuantity,
    decimal VarianceQuantity);

public sealed record StocktakeSessionDto(
    Guid Id,
    Guid WarehouseId,
    StocktakeStatus Status,
    Guid CreatedByUserId,
    Guid? ApprovedByUserId,
    DateTime CreatedAtUtc,
    DateTime? ApprovedAtUtc,
    IReadOnlyList<StocktakeLineDto> Lines);

internal static class StocktakeMessages
{
    internal const string StaleCount = "تغيّر المخزون أو تعذّر التحقق منه. أعد الجرد قبل الاعتماد.";
}

public sealed class StocktakeValidator
{
    public IReadOnlyDictionary<string, string[]> ValidateSubmit(SubmitStocktakeCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.WarehouseId == Guid.Empty)
            errors["warehouseId"] = ["المخزن مطلوب."];
        if (request.Items is null || request.Items.Count == 0)
            errors["items"] = ["يجب إدخال صنف واحد على الأقل للجرد."];
        else
        {
            var products = new HashSet<Guid>();
            for (var i = 0; i < request.Items.Count; i++)
            {
                if (request.Items[i].ProductId == Guid.Empty)
                    errors[$"items[{i}].productId"] = ["معرف الصنف غير صالح."];
                else if (!products.Add(request.Items[i].ProductId))
                    errors[$"items[{i}].productId"] = ["لا يمكن تكرار الصنف في ورقة الجرد."];
                if (request.Items[i].CountedQuantity < 0 || MoneyMath.HasExcessQuantityPrecision(request.Items[i].CountedQuantity))
                    errors[$"items[{i}].countedQuantity"] = ["العدّ الفعلي يجب أن يكون غير سالب وبحد أقصى ٣ منازل عشرية."];
            }
        }
        return errors;
    }
}

public sealed class SubmitStocktakeHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ITimeProvider timeProvider,
    StocktakeValidator validator)
{
    public async Task<Result<StocktakeSessionDto>> HandleAsync(
        SubmitStocktakeCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<StocktakeSessionDto>.Forbidden("حساب الشركة غير نشط.");

        var errors = validator.ValidateSubmit(request);
        if (errors.Count > 0)
            return Result<StocktakeSessionDto>.ValidationFailure("بيانات ورقة الجرد غير صالحة.", errors);

        if (await store.GetWarehouseAsync(request.WarehouseId, ct) is null)
            return Result<StocktakeSessionDto>.NotFound("المخزن غير موجود.");

        var balances = await store.ListStockBalancesAsync(ct);
        var now = timeProvider.UtcNow;
        var sessionId = Guid.NewGuid();
        var lines = new List<StocktakeLine>(request.Items.Count);

        foreach (var item in request.Items)
        {
            var product = await store.GetProductByIdAsync(item.ProductId, ct);
            if (product is null || product.IsArchived)
                return Result<StocktakeSessionDto>.NotFound($"الصنف ({item.ProductId}) غير موجود أو مؤرشف.");

            var balance = balances.FirstOrDefault(
                b => b.ProductId == item.ProductId && b.WarehouseId == request.WarehouseId);
            var currentVersion = balance?.RowVersion ?? [];
            if (item.BookRowVersion is not null && !item.BookRowVersion.AsSpan().SequenceEqual(currentVersion))
                return Result<StocktakeSessionDto>.Conflict(StocktakeMessages.StaleCount);

            var book = balance?.Quantity ?? 0m;

            lines.Add(new StocktakeLine
            {
                Id = Guid.NewGuid(),
                TenantId = tenantContext.TenantId,
                StocktakeSessionId = sessionId,
                ProductId = item.ProductId,
                BookQuantity = book,
                BookRowVersion = currentVersion,
                CountedQuantity = item.CountedQuantity,
                VarianceQuantity = item.CountedQuantity - book
            });
        }

        var session = new StocktakeSession
        {
            Id = sessionId,
            TenantId = tenantContext.TenantId,
            WarehouseId = request.WarehouseId,
            Status = StocktakeStatus.PendingReview,
            CreatedByUserId = currentUser.UserId,
            CreatedAtUtc = now,
            Lines = lines
        };

        store.AddStocktakeSession(session);
        await store.SaveChangesAsync(ct);

        return Result<StocktakeSessionDto>.Success(new StocktakeSessionDto(
            session.Id, session.WarehouseId, session.Status, session.CreatedByUserId, null,
            session.CreatedAtUtc, null,
            lines.Select(l => new StocktakeLineDto(l.ProductId, l.BookQuantity, l.CountedQuantity, l.VarianceQuantity)).ToList()));
    }
}

public sealed class ApproveStocktakeHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ITransactionRunner transactionRunner,
    IIdempotencyStore idempotencyStore,
    ITimeProvider timeProvider)
{
    private const string OperationName = "ApproveStocktake";

    public async Task<Result<StocktakeSessionDto>> HandleAsync(
        ApproveStocktakeCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<StocktakeSessionDto>.Forbidden("حساب الشركة غير نشط.");

        // US-14 RBAC: Only Owner or WarehouseManager may approve stocktaking variance adjustments
        if (!currentUser.IsInRole(TradeRoles.Owner) && !currentUser.IsInRole(TradeRoles.WarehouseManager))
            return Result<StocktakeSessionDto>.Forbidden("اعتماد فروقات الجرد يتطلب صلاحية المالك أو مدير المخزن.");

        if (request.SessionId == Guid.Empty || string.IsNullOrWhiteSpace(request.IdempotencyKey))
            return Result<StocktakeSessionDto>.ValidationFailure("معرف الجرد ومفتاح منع التكرار مطلوبان.");

        var requestHash = idempotencyStore.ComputeRequestHash(new { request.SessionId });
        var (replay, mismatch) = await idempotencyStore.TryGetReplayAsync(
            OperationName, request.IdempotencyKey, requestHash, ct);
        if (mismatch)
            return Result<StocktakeSessionDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
        if (replay is not null)
        {
            var cached = JsonSerializer.Deserialize<StocktakeSessionDto>(replay.ResponseBodyJson);
            return cached is not null
                ? Result<StocktakeSessionDto>.Success(cached, isIdempotentReplay: true)
                : Result<StocktakeSessionDto>.Conflict("تعذر قراءة الاستجابة السابقة.");
        }

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var session = await store.LockStocktakeWithLinesAsync(request.SessionId, innerCt);
            if (session is null)
                return Result<StocktakeSessionDto>.NotFound("ورقة الجرد غير موجودة.");

            var (txReplay, txMismatch) = await idempotencyStore.TryGetReplayAsync(
                OperationName, request.IdempotencyKey, requestHash, innerCt);
            if (txMismatch)
                return Result<StocktakeSessionDto>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
            if (txReplay is not null)
            {
                var cached = JsonSerializer.Deserialize<StocktakeSessionDto>(txReplay.ResponseBodyJson)!;
                return Result<StocktakeSessionDto>.Success(cached, isIdempotentReplay: true);
            }

            if (session.Status == StocktakeStatus.Approved)
                return Result<StocktakeSessionDto>.Conflict("تم اعتماد ورقة الجرد وترحيل تسوياتها مسبقاً.");

            var orderedLines = session.Lines.OrderBy(l => l.ProductId).ToList();
            foreach (var line in orderedLines)
            {
                var product = await store.LockProductAsync(line.ProductId, innerCt);
                if (product is null || product.IsArchived)
                    return Result<StocktakeSessionDto>.Conflict("لا يمكن ترحيل الحركة على سجل مؤرشف.");
            }

            var now = timeProvider.UtcNow;

            foreach (var line in orderedLines)
            {
                var balance = await store.FindAndLockStockBalanceAsync(line.ProductId, session.WarehouseId, innerCt);
                // Legacy pending counts have no version and must be counted again.
                if (line.BookRowVersion is null || !line.BookRowVersion.AsSpan().SequenceEqual(balance?.RowVersion ?? []))
                    return Result<StocktakeSessionDto>.Conflict(StocktakeMessages.StaleCount);

                var diff = line.CountedQuantity - line.BookQuantity;
                if (diff != 0m)
                {
                    var bal = balance ?? await store.EnsureAndLockStockBalanceAsync(line.ProductId, session.WarehouseId, innerCt);
                    var costRow = await store.LockProductCostAsync(line.ProductId, innerCt);
                    bal.Quantity = line.CountedQuantity;
                    bal.UpdatedAtUtc = now;

                    store.AddStockMovement(new StockMovement
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantContext.TenantId,
                        ProductId = line.ProductId,
                        WarehouseId = session.WarehouseId,
                        Type = diff > 0 ? MovementType.AdjustmentIn : MovementType.AdjustmentOut,
                        Quantity = Math.Abs(diff),
                        UnitCostSnapshot = costRow.AverageUnitCost,
                        ReferenceNumber = $"STK-{session.Id.ToString("N")[..6].ToUpperInvariant()}",
                        RelatedEntityId = session.Id,
                        IdempotencyKey = request.IdempotencyKey,
                        CreatedByUserId = currentUser.UserId,
                        CreatedAtUtc = now
                    });
                }
            }

            session.Status = StocktakeStatus.Approved;
            session.ApprovedByUserId = currentUser.UserId;
            session.ApprovedAtUtc = now;

            var dto = new StocktakeSessionDto(
                session.Id, session.WarehouseId, session.Status, session.CreatedByUserId,
                session.ApprovedByUserId, session.CreatedAtUtc, session.ApprovedAtUtc,
                orderedLines.Select(l => new StocktakeLineDto(l.ProductId, l.BookQuantity, l.CountedQuantity, l.VarianceQuantity)).ToList());

            await idempotencyStore.SaveRecordInCurrentTransactionAsync(
                OperationName, request.IdempotencyKey, requestHash, 200, JsonSerializer.Serialize(dto), innerCt);

            await store.SaveChangesAsync(innerCt);
            return Result<StocktakeSessionDto>.Success(dto);
        }, ct);
    }
}

public sealed class ListStocktakesHandler(ITradeStore store)
{
    public async Task<Result<IReadOnlyList<StocktakeSessionDto>>> HandleAsync(CancellationToken ct = default)
    {
        var list = await store.ListStocktakesAsync(ct);
        var dtos = list.Select(s => new StocktakeSessionDto(
            s.Id,
            s.WarehouseId,
            s.Status,
            s.CreatedByUserId,
            s.ApprovedByUserId,
            s.CreatedAtUtc,
            s.ApprovedAtUtc,
            s.Lines.Select(l => new StocktakeLineDto(l.ProductId, l.BookQuantity, l.CountedQuantity, l.VarianceQuantity)).ToList()
        )).ToList();

        return Result<IReadOnlyList<StocktakeSessionDto>>.Success(dtos);
    }
}
