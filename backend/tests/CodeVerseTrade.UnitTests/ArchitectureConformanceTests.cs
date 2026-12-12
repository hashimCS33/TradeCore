using CodeVerseTrade.Application;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Infrastructure.Data;
using Xunit;

namespace CodeVerseTrade.UnitTests;

public sealed class ArchitectureConformanceTests
{
    [Fact]
    public void Domain_MustHaveZeroExternalOrHigherLayerDependencies()
    {
        var refs = typeof(MoneyMath).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        Assert.DoesNotContain(refs, r => r.StartsWith("CodeVerseTrade.", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Contains("AspNetCore", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Contains("MediatR", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Contains("AutoMapper", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Application_MustOnlyDependOnDomain_AndZeroExternalPackages()
    {
        var refs = typeof(ApplicationRegistry).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        Assert.Contains("CodeVerseTrade.Domain", refs);
        Assert.DoesNotContain("CodeVerseTrade.Infrastructure", refs);
        Assert.DoesNotContain("CodeVerseTrade.Api", refs);
        Assert.DoesNotContain(refs, r => r.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Contains("AspNetCore", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Contains("MediatR", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.Contains("AutoMapper", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Infrastructure_MustNotDependOnApi()
    {
        var refs = typeof(AppDbContext).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        Assert.DoesNotContain("CodeVerseTrade.Api", refs);
        Assert.Contains("CodeVerseTrade.Domain", refs);
        Assert.Contains("CodeVerseTrade.Application", refs);
    }
}
