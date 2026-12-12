using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Products;

public sealed record ProductCatalogItemDto(
    Guid Id,
    string Sku,
    string? Barcode,
    string Name,
    string Uom,
    decimal IqdPrice,
    decimal UsdPrice,
    decimal ReorderLevel,
    CurrencyCode CostCurrencyCode,
    decimal AverageUnitCost,
    decimal TotalStock,
    IReadOnlyDictionary<Guid, decimal> WarehouseStock,
    string RowVersion = "",
    IReadOnlyDictionary<Guid, string>? WarehouseStockVersions = null);

public sealed class ListProductsHandler(ITradeStore store)
{
    public async Task<Result<IReadOnlyList<ProductCatalogItemDto>>> HandleAsync(CancellationToken ct = default)
    {
        var products = await store.ListProductsAsync(ct);
        var costs = (await store.ListProductCostsAsync(ct)).ToDictionary(c => c.ProductId);
        var balances = (await store.ListStockBalancesAsync(ct)).ToLookup(b => b.ProductId);

        var list = products
            .Select(p =>
            {
                var whStock = balances[p.Id].ToDictionary(b => b.WarehouseId, b => b.Quantity);
                costs.TryGetValue(p.Id, out var cost);
                return new ProductCatalogItemDto(
                    p.Id,
                    p.Sku,
                    p.Barcode,
                    p.Name,
                    p.Uom,
                    p.IqdPrice,
                    p.UsdPrice,
                    p.ReorderLevel,
                    cost?.CostCurrencyCode ?? CurrencyCode.IQD,
                    cost?.AverageUnitCost ?? 0m,
                    whStock.Values.Sum(),
                    whStock,
                    Convert.ToBase64String(p.RowVersion),
                    balances[p.Id].ToDictionary(b => b.WarehouseId, b => Convert.ToBase64String(b.RowVersion)));
            })
            .ToList();

        return Result<IReadOnlyList<ProductCatalogItemDto>>.Success(list);
    }
}

public sealed class LookupBarcodeHandler(ITradeStore store)
{
    public async Task<Result<ProductCatalogItemDto>> HandleAsync(string barcode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
            return Result<ProductCatalogItemDto>.ValidationFailure("الباركود مطلوب.", new Dictionary<string, string[]>
            {
                ["barcode"] = ["الباركود مطلوب."]
            });

        var product = await store.GetProductByBarcodeAsync(barcode.Trim(), ct);
        if (product is null)
            return Result<ProductCatalogItemDto>.NotFound("لا يوجد صنف مطابق لهذا الباركود.");

        var cost = (await store.ListProductCostsAsync(ct)).FirstOrDefault(c => c.ProductId == product.Id);
        var whStock = (await store.ListStockBalancesAsync(ct))
            .Where(b => b.ProductId == product.Id)
            .ToDictionary(b => b.WarehouseId, b => b.Quantity);

        return Result<ProductCatalogItemDto>.Success(new ProductCatalogItemDto(
            product.Id,
            product.Sku,
            product.Barcode,
            product.Name,
            product.Uom,
            product.IqdPrice,
            product.UsdPrice,
            product.ReorderLevel,
            cost?.CostCurrencyCode ?? CurrencyCode.IQD,
            cost?.AverageUnitCost ?? 0m,
            whStock.Values.Sum(),
            whStock,
            Convert.ToBase64String(product.RowVersion)));
    }
}
