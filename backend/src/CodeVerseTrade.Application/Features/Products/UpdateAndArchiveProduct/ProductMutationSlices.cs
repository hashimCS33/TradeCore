using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Products.UpdateAndArchiveProduct;

public sealed record UpdateProductCommand(
    Guid Id,
    string Sku,
    string? Barcode,
    string Name,
    string Uom,
    decimal IqdPrice,
    decimal UsdPrice,
    decimal ReorderLevel,
    string RowVersion);

public sealed class UpdateProductValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(UpdateProductCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Id == Guid.Empty)
            errors["id"] = ["معرف الصنف مطلوب."];
        if (string.IsNullOrWhiteSpace(request.Name))
            errors["name"] = ["يرجى إدخال اسم الصنف."];
        if (string.IsNullOrWhiteSpace(request.Sku))
            errors["sku"] = ["يرجى إدخال رمز الصنف (SKU)."];
        if (request.IqdPrice <= 0 || MoneyMath.HasExcessPrecision(request.IqdPrice, CurrencyCode.IQD))
            errors["iqdPrice"] = ["سعر البيع (د.ع) يجب أن يكون عدداً صحيحاً أكبر من صفر."];
        if (request.UsdPrice < 0 || MoneyMath.HasExcessPrecision(request.UsdPrice, CurrencyCode.USD))
            errors["usdPrice"] = ["سعر البيع ($) غير صالح."];
        if (request.ReorderLevel < 0 || MoneyMath.HasExcessQuantityPrecision(request.ReorderLevel))
            errors["reorderLevel"] = ["حد إعادة الطلب يجب أن يكون صفراً أو أكثر وبحد أقصى 3 منازل عشرية."];
        if (string.IsNullOrWhiteSpace(request.RowVersion))
            errors["rowVersion"] = ["رمز التزامن (RowVersion) مطلوب لحماية التعديل المتزامن."];
        else
        {
            try
            {
                var bytes = Convert.FromBase64String(request.RowVersion);
                if (bytes.Length == 0)
                    errors["rowVersion"] = ["رمز التزامن (RowVersion) غير صالح."];
            }
            catch (FormatException)
            {
                errors["rowVersion"] = ["رمز التزامن (RowVersion) غير صالح."];
            }
        }
        return errors;
    }
}

public sealed class UpdateProductHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    UpdateProductValidator validator)
{
    public async Task<Result<ProductCatalogItemDto>> HandleAsync(
        UpdateProductCommand request,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<ProductCatalogItemDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<ProductCatalogItemDto>.ValidationFailure("بيانات تعديل الصنف غير صالحة.", errors);

        var expectedRowVersion = Convert.FromBase64String(request.RowVersion);
        var product = await store.GetProductForUpdateAsync(request.Id, ct);
        if (product is null)
            return Result<ProductCatalogItemDto>.NotFound("الصنف المحدد غير موجود.");
        if (product.IsArchived)
            return Result<ProductCatalogItemDto>.Conflict("لا يمكن تعديل صنف مؤرشف.");

        if (!product.RowVersion.SequenceEqual(expectedRowVersion))
            return Result<ProductCatalogItemDto>.Conflict("تم تعديل الصنف من مستخدم آخر (تعارض RowVersion). حدّث البيانات وأعد المحاولة.");

        var sku = request.Sku.Trim();
        var barcode = string.IsNullOrWhiteSpace(request.Barcode) ? null : request.Barcode.Trim();

        var existingSku = await store.GetProductBySkuAsync(sku, ct);
        if (existingSku is not null && existingSku.Id != product.Id)
            return Result<ProductCatalogItemDto>.Conflict($"رمز الصنف ({sku}) مستخدم مسبقاً لصنف آخر.");

        if (barcode is not null)
        {
            var existingBarcode = await store.GetProductByBarcodeAsync(barcode, ct);
            if (existingBarcode is not null && existingBarcode.Id != product.Id)
                return Result<ProductCatalogItemDto>.Conflict($"الباركود ({barcode}) مستخدم مسبقاً لصنف آخر.");
        }

        store.SetProductOriginalRowVersion(product, expectedRowVersion);
        product.Sku = sku;
        product.Barcode = barcode;
        product.Name = request.Name.Trim();
        product.Uom = string.IsNullOrWhiteSpace(request.Uom) ? product.Uom : request.Uom.Trim();
        product.IqdPrice = MoneyMath.RoundMoney(request.IqdPrice, CurrencyCode.IQD);
        product.UsdPrice = MoneyMath.RoundMoney(request.UsdPrice, CurrencyCode.USD);
        product.ReorderLevel = request.ReorderLevel;

        var saved = await store.TrySaveChangesAsync(ct);
        if (!saved)
            return Result<ProductCatalogItemDto>.Conflict("تم تعديل الصنف من مستخدم آخر (تعارض RowVersion). حدّث البيانات وأعد المحاولة.");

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

public sealed class ArchiveProductHandler(
    ITradeStore store,
    ITenantContext tenantContext, ITransactionRunner transactionRunner)
{
    public async Task<Result> HandleAsync(Guid productId, CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result.Forbidden("حساب الشركة غير نشط حالياً.");

        return await transactionRunner.ExecuteAsync(async innerCt =>
        {
            var product = await store.LockProductAsync(productId, innerCt);
            if (product is null)
                return Result<bool>.NotFound("الصنف المحدد غير موجود.");
            if (!product.IsArchived)
            {
                if (await store.HasPositiveProductStockAsync(productId, innerCt))
                    return Result<bool>.Conflict("لا يمكن أرشفة صنف له مخزون متبقٍّ.");

                product.IsArchived = true;
                await store.SaveChangesAsync(innerCt);
            }

            return Result<bool>.Success(true);
        }, ct);
    }
}
