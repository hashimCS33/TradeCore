using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Dashboard;

public sealed record RecentMovementDto(
    Guid Id,
    Guid ProductId,
    Guid WarehouseId,
    MovementType Type,
    decimal Quantity,
    decimal UnitCostSnapshot,
    string ReferenceNumber,
    DateTime CreatedAtUtc);

public sealed record DailySalesDto(DateOnly Date, decimal TotalIqd, decimal TotalUsd);

public sealed record DashboardSummaryDto(
    decimal TotalSalesIqd,
    decimal TotalSalesUsd,
    decimal TotalReceivablesIqd,
    decimal TotalReceivablesUsd,
    decimal TotalPayablesIqd,
    decimal TotalPayablesUsd,
    int LowStockCount,
    int ProductCount,
    int WarehouseCount,
    IReadOnlyList<RecentMovementDto> RecentMovements,
    IReadOnlyList<DailySalesDto> WeeklySales);

public sealed class GetDashboardSummaryHandler(ITradeStore store, ITimeProvider clock)
{
    private const int IraqUtcOffsetHours = 3;

    public async Task<Result<DashboardSummaryDto>> HandleAsync(CancellationToken ct = default)
    {
        var agg = await store.GetDashboardAggregatesAsync(ct);
        var recentMovements = await store.ListRecentMovementsAsync(15, ct);

        // The TradeCore business week starts Saturday at midnight in Iraq (UTC+03:00).
        var localToday = clock.UtcNow.AddHours(IraqUtcOffsetHours).Date;
        var weekStart = localToday.AddDays(-((int)localToday.DayOfWeek + 1) % 7);
        var weekStartUtc = weekStart.AddHours(-IraqUtcOffsetHours);
        var salesByDay = (await store.GetWeeklySalesAsync(weekStartUtc, ct)).ToDictionary(row => row.Day);
        var weeklySales = Enumerable.Range(0, 7).Select(day =>
        {
            var sales = salesByDay.GetValueOrDefault(day);
            return new DailySalesDto(
                DateOnly.FromDateTime(weekStart.AddDays(day)),
                MoneyMath.RoundMoney(sales?.TotalIqd ?? 0m, CurrencyCode.IQD),
                MoneyMath.RoundMoney(sales?.TotalUsd ?? 0m, CurrencyCode.USD));
        }).ToArray();

        var recent = recentMovements
            .Select(m => new RecentMovementDto(
                m.Id, m.ProductId, m.WarehouseId, m.Type, m.Quantity, m.UnitCostSnapshot, m.ReferenceNumber, m.CreatedAtUtc))
            .ToList();

        return Result<DashboardSummaryDto>.Success(new DashboardSummaryDto(
            MoneyMath.RoundMoney(agg.TotalSalesIqd, CurrencyCode.IQD),
            MoneyMath.RoundMoney(agg.TotalSalesUsd, CurrencyCode.USD),
            MoneyMath.RoundMoney(agg.TotalReceivablesIqd, CurrencyCode.IQD),
            MoneyMath.RoundMoney(agg.TotalReceivablesUsd, CurrencyCode.USD),
            MoneyMath.RoundMoney(agg.TotalPayablesIqd, CurrencyCode.IQD),
            MoneyMath.RoundMoney(agg.TotalPayablesUsd, CurrencyCode.USD),
            agg.LowStockCount,
            agg.ProductCount,
            agg.WarehouseCount,
            recent,
            weeklySales));
    }
}
