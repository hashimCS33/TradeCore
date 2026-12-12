using System.Text.Json;
using CodeVerseTrade.Domain.Common;

namespace CodeVerseTrade.Application.Abstractions;

/// <summary>
/// Runs a create inside one transaction and, when the caller sent a key, records the response with it.
/// A concurrent request with the same key fails on the unique index, rolls back completely and is
/// retried by the runner, which then replays the winner. The key is optional for older clients.
/// </summary>
public static class IdempotentCreate
{
    private const int MaxKeyLength = 128;

    public static Task<Result<T>> RunAsync<T>(
        ITransactionRunner tx,
        IIdempotencyStore idempotency,
        ITradeStore store,
        string operation,
        string? key,
        object normalizedPayload,
        Func<CancellationToken, Task<Result<T>>> create,
        CancellationToken ct)
    {
        key = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
        if (key?.Length > MaxKeyLength)
        {
            return Task.FromResult(Result<T>.ValidationFailure(
                "مفتاح العملية غير صالح.",
                new Dictionary<string, string[]> { ["idempotencyKey"] = ["مفتاح العملية أطول من المسموح."] }));
        }

        var requestHash = key is null ? string.Empty : idempotency.ComputeRequestHash(normalizedPayload);

        return tx.ExecuteAsync(async innerCt =>
        {
            if (key is not null)
            {
                var (replay, mismatch) = await idempotency.TryGetReplayAsync(operation, key, requestHash, innerCt);
                if (mismatch)
                    return Result<T>.Conflict("تم استخدام نفس مفتاح العملية مع بيانات مختلفة.");
                if (replay is not null)
                    return Result<T>.Success(JsonSerializer.Deserialize<T>(replay.ResponseBodyJson)!, isIdempotentReplay: true);
            }

            var result = await create(innerCt);
            if (result.IsSuccess && key is not null)
            {
                await idempotency.SaveRecordInCurrentTransactionAsync(
                    operation, key, requestHash, 201, JsonSerializer.Serialize(result.Value), innerCt);
                await store.SaveChangesAsync(innerCt);
            }

            return result;
        }, ct);
    }
}
