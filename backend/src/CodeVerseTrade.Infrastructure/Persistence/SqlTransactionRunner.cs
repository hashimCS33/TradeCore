using System.Data;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CodeVerseTrade.Infrastructure.Persistence;

/// <summary>
/// Executes atomic ReadCommitted SQL Server transactions with bounded retry (3 attempts + jitter)
/// on deadlock (SQL 1205) and concurrent unique-insert races (SQL 2601 / 2627).
/// </summary>
public sealed class SqlTransactionRunner(AppDbContext db) : ITransactionRunner
{
    private const int MaxAttempts = 3;

    public async Task<Result<T>> ExecuteAsync<T>(
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken ct = default)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            try
            {
                var result = await action(ct);
                if (result.IsSuccess)
                {
                    await tx.CommitAsync(ct);
                }
                else
                {
                    await tx.RollbackAsync(ct);
                    db.ChangeTracker.Clear();
                }

                return result;
            }
            catch (Exception ex) when (IsRetryableSqlConflict(ex))
            {
                try { await tx.RollbackAsync(ct); } catch { /* ignore rollback errors on deadlocked tx */ }
                db.ChangeTracker.Clear();

                if (attempt == MaxAttempts)
                    return Result<T>.Conflict("Concurrent modification conflict. Please retry the request.");

                var jitterMs = Random.Shared.Next(15, 55) * attempt;
                await Task.Delay(jitterMs, ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                try { await tx.RollbackAsync(ct); } catch { /* ignore */ }
                db.ChangeTracker.Clear();

                if (attempt == MaxAttempts)
                    return Result<T>.Conflict("Concurrency conflict detected. Please retry the request.");

                var jitterMs = Random.Shared.Next(15, 55) * attempt;
                await Task.Delay(jitterMs, ct);
            }
        }

        return Result<T>.Conflict("Transaction could not be completed due to concurrency.");
    }

    private static bool IsRetryableSqlConflict(Exception ex)
    {
        var sqlEx = FindSqlException(ex);
        if (sqlEx is null)
            return false;

        // 1205 = Deadlock victim, 2601 = Cannot insert duplicate key row, 2627 = Violation of UNIQUE KEY
        return sqlEx.Number is 1205 or 2601 or 2627;
    }

    private static SqlException? FindSqlException(Exception ex)
    {
        var current = ex;
        while (current is not null)
        {
            if (current is SqlException sqlEx)
                return sqlEx;
            current = current.InnerException;
        }
        return null;
    }
}
