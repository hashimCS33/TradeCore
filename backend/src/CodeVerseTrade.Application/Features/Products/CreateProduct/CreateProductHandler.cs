using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;

namespace CodeVerseTrade.Application.Features.Products.CreateProduct;

public sealed class CreateProductHandler(
    ITradeStore store,
    ITransactionRunner tx,
    IIdempotencyStore idempotency,
    ITenantContext tenantContext,
    ITimeProvider timeProvider,
    CreateProductValidator validator)
{
    public async Task<Result<ProductDto>> HandleAsync(
        CreateProductCommand request,
        string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<ProductDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<ProductDto>.ValidationFailure("بيانات الصنف غير صالحة.", errors);

        // The whole command is the payload: any changed field is a different request.
        return await IdempotentCreate.RunAsync(
            tx, idempotency, store, "product.create", idempotencyKey, request,
            innerCt => CreateAsync(request, innerCt), ct);
    }

    private async Task<Result<ProductDto>> CreateAsync(CreateProductCommand request, CancellationToken ct)
    {
        var sku = request.Sku.Trim();
        var barcode = string.IsNullOrWhiteSpace(request.Barcode) ? null : request.Barcode.Trim();

        if (await store.GetProductBySkuAsync(sku, ct) is not null)
            return Result<ProductDto>.Conflict($"رمز الصنف ({sku}) مستخدم مسبقاً.");

        if (barcode is not null && await store.GetProductByBarcodeAsync(barcode, ct) is not null)
            return Result<ProductDto>.Conflict($"الباركود ({barcode}) مستخدم مسبقاً لصنف آخر.");

        var now = timeProvider.UtcNow;
        var productId = Guid.NewGuid();
        var product = new Product
        {
            Id = productId,
            TenantId = tenantContext.TenantId,
            Sku = sku,
            Barcode = barcode,
            Name = request.Name.Trim(),
            Uom = string.IsNullOrWhiteSpace(request.Uom) ? "كرتون" : request.Uom.Trim(),
            IqdPrice = MoneyMath.RoundMoney(request.IqdPrice, Domain.Enums.CurrencyCode.IQD),
            UsdPrice = MoneyMath.RoundMoney(request.UsdPrice, Domain.Enums.CurrencyCode.USD),
            ReorderLevel = request.ReorderLevel,
            CreatedAtUtc = now
        };

        // Pre-seed ProductCost anchor row to eliminate missing-row concurrency races
        var cost = new ProductCost
        {
            Id = Guid.NewGuid(),
            TenantId = tenantContext.TenantId,
            ProductId = productId,
            CostCurrencyCode = request.CostCurrencyCode,
            AverageUnitCost = MoneyMath.RoundCost(request.InitialUnitCost),
            UpdatedAtUtc = now
        };

        store.AddProduct(product, cost);
        await store.SaveChangesAsync(ct);

        return Result<ProductDto>.Success(new ProductDto(
            product.Id,
            product.Sku,
            product.Barcode,
            product.Name,
            product.Uom,
            product.IqdPrice,
            product.UsdPrice,
            cost.AverageUnitCost,
            cost.CostCurrencyCode,
            new Dictionary<Guid, decimal>(),
            Convert.ToBase64String(product.RowVersion)));
    }
}
