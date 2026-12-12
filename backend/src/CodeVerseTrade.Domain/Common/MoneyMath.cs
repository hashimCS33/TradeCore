using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Domain.Common;

/// <summary>
/// Authoritative TradeCore financial precision, rounding, and tenant-wide MWAC costing math.
/// IQD: scale 0 (whole dinars). USD: scale 2 (cents). Unit Costs: scale 4.
/// Rounding policy: MidpointRounding.AwayFromZero everywhere.
/// </summary>
public static class MoneyMath
{
    public static int GetDecimals(CurrencyCode currency) =>
        currency == CurrencyCode.IQD ? 0 : 2;

    public static decimal RoundMoney(decimal value, CurrencyCode currency) =>
        Math.Round(value, GetDecimals(currency), MidpointRounding.AwayFromZero);

    public static decimal RoundCost(decimal value) =>
        Math.Round(value, 4, MidpointRounding.AwayFromZero);

    public static bool HasExcessPrecision(decimal value, CurrencyCode currency)
    {
        var rounded = RoundMoney(value, currency);
        return value != rounded;
    }

    public static bool HasExcessScale(decimal value, int maxDecimals) =>
        value != Math.Round(value, maxDecimals, MidpointRounding.AwayFromZero);

    public static bool HasExcessRatePrecision(decimal value) =>
        HasExcessScale(value, 4);

    public static bool HasExcessQuantityPrecision(decimal value) =>
        HasExcessScale(value, 3);

    public static decimal ComputeLineTotal(decimal quantity, decimal unitPrice, CurrencyCode currency) =>
        RoundMoney(quantity * unitPrice, currency);

    /// <summary>
    /// Moving Weighted Average Cost on Purchase Receipt or Sales Return (In).
    /// </summary>
    public static decimal ComputeNewMwac(
        decimal currentTotalQty,
        decimal currentAvgCost,
        decimal incomingQty,
        decimal incomingUnitCost)
    {
        if (incomingQty <= 0)
            return RoundCost(currentAvgCost);

        if (currentTotalQty <= 0)
            return RoundCost(incomingUnitCost);

        var numerator = (currentTotalQty * currentAvgCost) + (incomingQty * incomingUnitCost);
        var denominator = currentTotalQty + incomingQty;
        return RoundCost(numerator / denominator);
    }

    /// <summary>
    /// Exact MWAC reversal for pre-sale Purchase Void.
    /// Caller must verify under lock that remainingTotalQty == 0 OR no subsequent stock-out occurred.
    /// </summary>
    public static decimal ComputeVoidMwac(
        decimal currentTotalQty,
        decimal currentAvgCost,
        decimal voidQty,
        decimal originalUnitCost)
    {
        var remainingQty = currentTotalQty - voidQty;
        if (remainingQty <= 0)
            return 0m;

        var numerator = (currentTotalQty * currentAvgCost) - (voidQty * originalUnitCost);
        return RoundCost(numerator / remainingQty);
    }

    public static decimal ComputeCostVariance(
        decimal originalUnitCost,
        decimal currentAvgCost,
        decimal returnedQty) =>
        RoundCost((originalUnitCost - currentAvgCost) * returnedQty);
}
