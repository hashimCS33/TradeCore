using System.Globalization;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Reports;

public sealed record WarehouseValuationRowDto(
    Guid WarehouseId,
    string WarehouseName,
    decimal TotalQuantity,
    decimal ValuationIqd,
    decimal ValuationUsd);

public sealed record CustomerDebtAgingRowDto(
    Guid CustomerId,
    string CustomerName,
    CurrencyCode CurrencyCode,
    decimal Current0To30,
    decimal Days31To60,
    decimal Days60Plus,
    decimal TotalDebt);

public sealed record SupplierPayableRowDto(
    Guid SupplierId,
    string SupplierName,
    decimal PayableIqd,
    decimal PayableUsd);

public sealed record SalesProfitSummaryDto(
    CurrencyCode CurrencyCode,
    int InvoiceCount,
    decimal GrossSales,
    decimal ReturnsTotal,
    decimal NetSales,
    decimal EstimatedCogs,
    decimal EstimatedGrossProfit);

public sealed record OperationalReportsDto(
    IReadOnlyList<WarehouseValuationRowDto> WarehouseValuations,
    IReadOnlyList<CustomerDebtAgingRowDto> CustomerAgingIqd,
    IReadOnlyList<CustomerDebtAgingRowDto> CustomerAgingUsd,
    IReadOnlyList<SupplierPayableRowDto> SupplierPayables,
    SalesProfitSummaryDto SalesProfitIqd,
    SalesProfitSummaryDto SalesProfitUsd,
    DateTime GeneratedAtUtc,
    string SalesProfitPeriod = "all",
    string? SalesProfitReferenceDate = null);

/// <summary>
/// US-15: 4 operational reports with strict separate IQD / USD totals (never mixed).
/// Uses SQL-side aggregates for warehouse valuation and sales profit (supporting all/daily/monthly filters),
/// and filtered debit-only aging queries.
/// </summary>
public sealed class GetOperationalReportsHandler(ITradeStore store, ITimeProvider clock)
{
    private const int IraqUtcOffsetHours = 3;

    public async Task<Result<OperationalReportsDto>> HandleAsync(
        string? salesPeriod = null,
        string? referenceDate = null,
        CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var normalizedPeriod = string.IsNullOrWhiteSpace(salesPeriod)
            ? "all"
            : salesPeriod.Trim().ToLowerInvariant();

        if (normalizedPeriod is not ("all" or "daily" or "monthly"))
        {
            return Result<OperationalReportsDto>.ValidationFailure(
                "فترة تقرير المبيعات والأرباح غير صالحة.",
                new Dictionary<string, string[]>
                {
                    ["salesPeriod"] = ["الفترة يجب أن تكون: all أو daily أو monthly."]
                });
        }

        DateTime? fromUtc = null;
        DateTime? toUtcExclusive = null;
        string? resolvedRefDate = null;

        if (normalizedPeriod is "daily" or "monthly")
        {
            var localToday = DateOnly.FromDateTime(now.AddHours(IraqUtcOffsetHours));
            DateOnly targetDate;

            if (string.IsNullOrWhiteSpace(referenceDate))
            {
                targetDate = localToday;
            }
            else
            {
                var trimmed = referenceDate.Trim();
                if (normalizedPeriod == "monthly"
                    && DateOnly.TryParseExact(trimmed, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthOnly))
                {
                    targetDate = new DateOnly(monthOnly.Year, monthOnly.Month, 1);
                }
                else if (DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fullDate))
                {
                    targetDate = fullDate;
                }
                else
                {
                    return Result<OperationalReportsDto>.ValidationFailure(
                        "صيغة تاريخ التقرير غير صالحة.",
                        new Dictionary<string, string[]>
                        {
                            ["date"] = ["يرجى إدخال تاريخ صالح بصيغة YYYY-MM-DD (أو YYYY-MM للتقرير الشهري)."]
                        });
                }
            }

            var isMonthly = normalizedPeriod == "monthly";
            var startDate = isMonthly ? new DateOnly(targetDate.Year, targetDate.Month, 1) : targetDate;
            if (startDate == DateOnly.MinValue)
            {
                return Result<OperationalReportsDto>.ValidationFailure(
                    "تاريخ التقرير خارج النطاق المدعوم.",
                    new Dictionary<string, string[]> { ["date"] = ["اختر تاريخاً ضمن النطاق المدعوم."] });
            }

            var utcStart = startDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-IraqUtcOffsetHours);
            var periodDays = isMonthly ? DateTime.DaysInMonth(startDate.Year, startDate.Month) : 1;
            fromUtc = utcStart;
            toUtcExclusive = utcStart.AddDays(periodDays);
            resolvedRefDate = startDate.ToString(isMonthly ? "yyyy-MM" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        // 1. MWAC Warehouse Stock Valuation (SQL-side aggregate, separate IQD & USD)
        var rawValuations = await store.GetWarehouseValuationsAsync(ct);
        var valuations = rawValuations
            .Select(v => new WarehouseValuationRowDto(
                v.WarehouseId,
                v.WarehouseName,
                v.TotalQuantity,
                MoneyMath.RoundMoney(v.ValuationIqd, CurrencyCode.IQD),
                MoneyMath.RoundMoney(v.ValuationUsd, CurrencyCode.USD)))
            .ToList();

        // 2. Customer Debt Aging (0-30 / 31-60 / 60+ days) strictly per currency, filtered to open debit entries
        var customers = await store.ListCustomersAsync(ct);
        var customerBalances = await store.ListCustomerBalancesAsync(ct);
        var iqdDebits = await store.ListOpenCustomerDebitEntriesAsync(CurrencyCode.IQD, ct);
        var usdDebits = await store.ListOpenCustomerDebitEntriesAsync(CurrencyCode.USD, ct);

        var agingIqd = BuildAging(customers, customerBalances, iqdDebits, CurrencyCode.IQD, now);
        var agingUsd = BuildAging(customers, customerBalances, usdDebits, CurrencyCode.USD, now);

        // 3. Supplier Payables Summary (separate IQD & USD)
        var suppliers = await store.ListSuppliersAsync(ct);
        var supplierBalances = (await store.ListSupplierBalancesAsync(ct)).ToLookup(b => b.SupplierId);
        var payables = suppliers
            .Select(s => new SupplierPayableRowDto(
                s.Id,
                s.Name,
                supplierBalances[s.Id].FirstOrDefault(b => b.CurrencyCode == CurrencyCode.IQD)?.Balance ?? 0m,
                supplierBalances[s.Id].FirstOrDefault(b => b.CurrencyCode == CurrencyCode.USD)?.Balance ?? 0m))
            .ToList();

        // 4. Sales & Estimated Gross Profit (SQL-side aggregate, separate IQD & USD, optional daily/monthly filter)
        var salesAggs = (await store.GetSalesProfitAggregatesAsync(fromUtc, toUtcExclusive, ct))
            .ToDictionary(a => a.CurrencyCode);
        var salesIqd = MapSalesProfit(salesAggs.GetValueOrDefault(CurrencyCode.IQD), CurrencyCode.IQD);
        var salesUsd = MapSalesProfit(salesAggs.GetValueOrDefault(CurrencyCode.USD), CurrencyCode.USD);

        return Result<OperationalReportsDto>.Success(new OperationalReportsDto(
            valuations,
            agingIqd,
            agingUsd,
            payables,
            salesIqd,
            salesUsd,
            now,
            normalizedPeriod,
            resolvedRefDate));
    }

    private static SalesProfitSummaryDto MapSalesProfit(SalesProfitAggregate? agg, CurrencyCode currency)
    {
        if (agg is null)
            return new SalesProfitSummaryDto(currency, 0, 0m, 0m, 0m, 0m, 0m);

        var gross = MoneyMath.RoundMoney(agg.GrossSales, currency);
        var returns = MoneyMath.RoundMoney(agg.ReturnsTotal, currency);
        var netSales = MoneyMath.RoundMoney(agg.NetSales, currency);
        var netCogs = MoneyMath.RoundMoney(agg.NetCogs, currency);
        var profit = MoneyMath.RoundMoney(netSales - netCogs, currency);
        return new SalesProfitSummaryDto(currency, agg.TotalInvoiceCount, gross, returns, netSales, netCogs, profit);
    }

    private static IReadOnlyList<CustomerDebtAgingRowDto> BuildAging(
        IReadOnlyList<Domain.Entities.Customer> customers,
        IReadOnlyList<Domain.Entities.CustomerCurrencyBalance> balances,
        IReadOnlyList<Domain.Entities.CustomerLedgerEntry> debitEntries,
        CurrencyCode currency,
        DateTime now)
    {
        var balMap = balances
            .Where(b => b.CurrencyCode == currency)
            .ToDictionary(b => b.CustomerId, b => b.Balance);

        var entriesByCust = debitEntries.ToLookup(e => e.CustomerId);
        var rows = new List<CustomerDebtAgingRowDto>(customers.Count);

        foreach (var c in customers)
        {
            var totalDebt = balMap.GetValueOrDefault(c.Id, 0m);
            if (totalDebt <= 0m)
            {
                rows.Add(new CustomerDebtAgingRowDto(c.Id, c.Name, currency, 0m, 0m, 0m, 0m));
                continue;
            }

            var remaining = totalDebt;
            decimal b0_30 = 0m, b31_60 = 0m, b60Plus = 0m;

            foreach (var e in entriesByCust[c.Id])
            {
                if (remaining <= 0m) break;
                var alloc = Math.Min(remaining, e.Debit);
                var ageDays = (now - e.CreatedAtUtc).TotalDays;
                if (ageDays <= 30) b0_30 = MoneyMath.RoundMoney(b0_30 + alloc, currency);
                else if (ageDays <= 60) b31_60 = MoneyMath.RoundMoney(b31_60 + alloc, currency);
                else b60Plus = MoneyMath.RoundMoney(b60Plus + alloc, currency);
                remaining = MoneyMath.RoundMoney(remaining - alloc, currency);
            }

            if (remaining > 0m)
                b60Plus = MoneyMath.RoundMoney(b60Plus + remaining, currency);

            rows.Add(new CustomerDebtAgingRowDto(c.Id, c.Name, currency, b0_30, b31_60, b60Plus, totalDebt));
        }

        return rows;
    }
}
