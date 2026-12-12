using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CodeVerseTrade.Infrastructure.Persistence;

/// <summary>
/// Single-transaction durable idempotency store backed by UX_IdempotencyRecords_Tenant_Op_Key.
/// Zero InProgress placeholder rows: record is inserted atomically with the business mutation.
/// </summary>
public sealed class SqlIdempotencyStore(
    AppDbContext db,
    ITenantContext tenantContext,
    ITimeProvider clock) : IIdempotencyStore
{
    public string ComputeRequestHash(object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(bytes);
    }

    public async Task<(IdempotencyReplay? Replay, bool HashMismatch)> TryGetReplayAsync(
        string operationName,
        string idempotencyKey,
        string requestHash,
        CancellationToken ct = default)
    {
        var existing = await db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r =>
                r.OperationName == operationName &&
                r.IdempotencyKey == idempotencyKey,
                ct);

        if (existing is null)
            return (null, false);

        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
            return (null, true);

        return (new IdempotencyReplay(existing.ResponseStatusCode, existing.ResponseBodyJson), false);
    }

    public Task SaveRecordInCurrentTransactionAsync(
        string operationName,
        string idempotencyKey,
        string requestHash,
        int statusCode,
        string responseBodyJson,
        CancellationToken ct = default)
    {
        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            TenantId = tenantContext.TenantId,
            OperationName = operationName,
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            ResponseStatusCode = statusCode,
            ResponseBodyJson = responseBodyJson,
            CreatedAtUtc = clock.UtcNow
        });

        return Task.CompletedTask;
    }
}
