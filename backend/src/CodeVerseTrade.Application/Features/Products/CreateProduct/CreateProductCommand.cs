using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Products.CreateProduct;

public sealed record CreateProductCommand(
    string Sku,
    string? Barcode,
    string Name,
    string Uom,
    decimal IqdPrice,
    decimal UsdPrice,
    decimal InitialUnitCost,
    CurrencyCode CostCurrencyCode,
    decimal ReorderLevel = 10m);

public sealed record ProductDto(
    Guid Id,
    string Sku,
    string? Barcode,
    string Name,
    string Uom,
    decimal IqdPrice,
    decimal UsdPrice,
    decimal AverageUnitCost,
    CurrencyCode CostCurrencyCode,
    IReadOnlyDictionary<Guid, decimal> StockByWarehouse,
    string RowVersion = "");

public sealed class CreateProductValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(CreateProductCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(request.CostCurrencyCode))
            errors["costCurrencyCode"] = ["عملة تكلفة الصنف يجب أن تكون IQD أو USD."];
        if (string.IsNullOrWhiteSpace(request.Name))
            errors["name"] = ["يرجى إدخال اسم الصنف."];
        if (string.IsNullOrWhiteSpace(request.Sku))
            errors["sku"] = ["يرجى إدخال رمز الصنف (SKU)."];
        if (request.IqdPrice <= 0 || MoneyMath.HasExcessPrecision(request.IqdPrice, CurrencyCode.IQD))
            errors["iqdPrice"] = ["سعر البيع (د.ع) يجب أن يكون عدداً صحيحاً أكبر من صفر."];
        if (request.UsdPrice < 0 || MoneyMath.HasExcessPrecision(request.UsdPrice, CurrencyCode.USD))
            errors["usdPrice"] = ["سعر البيع ($) غير صالح."];
        if (request.InitialUnitCost < 0 || MoneyMath.HasExcessRatePrecision(request.InitialUnitCost))
            errors["initialUnitCost"] = ["تكلفة الوحدة يجب أن تكون صفراً أو أكثر وبحد أقصى 4 منازل عشرية."];
        if (request.ReorderLevel < 0 || MoneyMath.HasExcessQuantityPrecision(request.ReorderLevel))
            errors["reorderLevel"] = ["حد إعادة الطلب يجب أن يكون صفراً أو أكثر وبحد أقصى 3 منازل عشرية."];
        return errors;
    }
}
