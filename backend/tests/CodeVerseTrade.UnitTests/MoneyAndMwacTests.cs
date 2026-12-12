using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;
using Xunit;

namespace CodeVerseTrade.UnitTests;

public sealed class MoneyAndMwacTests
{
    [Fact]
    public void RoundMoney_UsesAwayFromZero_AndRespectsCurrencyScale()
    {
        Assert.Equal(1251m, MoneyMath.RoundMoney(1250.5m, CurrencyCode.IQD));
        Assert.Equal(-1251m, MoneyMath.RoundMoney(-1250.5m, CurrencyCode.IQD));
        Assert.Equal(12.35m, MoneyMath.RoundMoney(12.345m, CurrencyCode.USD));
        Assert.Equal(-12.35m, MoneyMath.RoundMoney(-12.345m, CurrencyCode.USD));
    }

    [Fact]
    public void HasExcessPrecision_RejectsFractionalIqd_AndSubCentUsd()
    {
        Assert.True(MoneyMath.HasExcessPrecision(1500.5m, CurrencyCode.IQD));
        Assert.False(MoneyMath.HasExcessPrecision(1500m, CurrencyCode.IQD));
        Assert.True(MoneyMath.HasExcessPrecision(10.125m, CurrencyCode.USD));
        Assert.False(MoneyMath.HasExcessPrecision(10.12m, CurrencyCode.USD));
    }

    [Fact]
    public void ComputeNewMwac_CalculatesWeightedAverageAcrossWarehouses()
    {
        // 10 units @ 1000 IQD + 10 units @ 1200 IQD => 1100.0000
        var mwac = MoneyMath.ComputeNewMwac(10m, 1000m, 10m, 1200m);
        Assert.Equal(1100m, mwac);

        // Initial stock 0 => takes incoming cost directly
        Assert.Equal(25.5556m, MoneyMath.ComputeNewMwac(0m, 0m, 5m, 25.55555m));
    }

    [Fact]
    public void ComputeVoidMwac_ReversesPreSalePurchaseExactly()
    {
        // Current 20 @ 1100, voiding 10 @ 1200 => remaining 10 @ 1000
        var reversed = MoneyMath.ComputeVoidMwac(20m, 1100m, 10m, 1200m);
        Assert.Equal(1000m, reversed);

        // Voiding all remaining stock => 0
        Assert.Equal(0m, MoneyMath.ComputeVoidMwac(10m, 1000m, 10m, 1000m));
    }

    [Fact]
    public void ComputeCostVariance_CapturesDifferenceBetweenOriginalAndCurrentMwac()
    {
        // Original 1200, current MWAC 1100, returned 4 => +400.0000
        Assert.Equal(400m, MoneyMath.ComputeCostVariance(1200m, 1100m, 4m));
    }

    [Fact]
    public void HasExcessRateAndQuantityPrecision_EnforcesSqlScales()
    {
        Assert.False(MoneyMath.HasExcessRatePrecision(1480.1234m));
        Assert.True(MoneyMath.HasExcessRatePrecision(1480.12345m));

        Assert.False(MoneyMath.HasExcessQuantityPrecision(5.125m));
        Assert.True(MoneyMath.HasExcessQuantityPrecision(5.1255m));
    }
}
