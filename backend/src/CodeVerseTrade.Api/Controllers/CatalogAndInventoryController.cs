using CodeVerseTrade.Api.Common;
using CodeVerseTrade.Application.Features.Inventory;
using CodeVerseTrade.Application.Features.Inventory.AdjustStock;
using CodeVerseTrade.Application.Features.Inventory.Stocktake;
using CodeVerseTrade.Application.Features.Inventory.TransferStock;
using CodeVerseTrade.Application.Features.Products;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Products.UpdateAndArchiveProduct;
using CodeVerseTrade.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CodeVerseTrade.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1")]
public sealed class CatalogAndInventoryController(
    ListWarehousesHandler listWarehousesHandler,
    CreateWarehouseHandler createWarehouseHandler,
    UpdateWarehouseHandler updateWarehouseHandler,
    ArchiveWarehouseHandler archiveWarehouseHandler,
    ListProductsHandler listProductsHandler,
    LookupBarcodeHandler lookupBarcodeHandler,
    CreateProductHandler createProductHandler,
    UpdateProductHandler updateProductHandler,
    ArchiveProductHandler archiveProductHandler,
    AdjustStockHandler adjustStockHandler,
    TransferStockHandler transferStockHandler,
    SubmitStocktakeHandler submitStocktakeHandler,
    ApproveStocktakeHandler approveStocktakeHandler,
    ListStocktakesHandler listStocktakesHandler) : ControllerBase
{
    [HttpGet("warehouses")]
    public async Task<IActionResult> ListWarehouses(CancellationToken ct) =>
        this.ToActionResult(await listWarehousesHandler.HandleAsync(ct));

    [HttpPost("warehouses")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> CreateWarehouse([FromBody] CreateWarehouseCommand command, CancellationToken ct) =>
        this.ToActionResult(await createWarehouseHandler.HandleAsync(command, ct), StatusCodes.Status201Created);

    public sealed record UpdateWarehouseRequest(string Name, string? Location);

    [HttpPut("warehouses/{id:guid}")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> UpdateWarehouse(Guid id, [FromBody] UpdateWarehouseRequest request, CancellationToken ct) =>
        this.ToActionResult(await updateWarehouseHandler.HandleAsync(new UpdateWarehouseCommand(id, request.Name, request.Location), ct));

    [HttpDelete("warehouses/{id:guid}")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> ArchiveWarehouse(Guid id, CancellationToken ct)
    {
        var result = await archiveWarehouseHandler.HandleAsync(id, ct);
        return result.IsSuccess ? NoContent() : this.ToActionResult(result);
    }

    [HttpGet("products")]
    public async Task<IActionResult> ListProducts(CancellationToken ct) =>
        this.ToActionResult(await listProductsHandler.HandleAsync(ct));

    [HttpGet("products/barcode/{barcode}")]
    public async Task<IActionResult> LookupBarcode(string barcode, CancellationToken ct) =>
        this.ToActionResult(await lookupBarcodeHandler.HandleAsync(barcode, ct));

    [HttpPost("products")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> CreateProduct(
        [FromBody] CreateProductCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct) =>
        this.ToActionResult(await createProductHandler.HandleAsync(command, idempotencyKey, ct), StatusCodes.Status201Created);

    public sealed record UpdateProductRequest(
        string Sku,
        string? Barcode,
        string Name,
        string Uom,
        decimal IqdPrice,
        decimal UsdPrice,
        decimal ReorderLevel,
        string RowVersion);

    [HttpPut("products/{id:guid}")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> UpdateProduct(Guid id, [FromBody] UpdateProductRequest request, CancellationToken ct)
    {
        var cmd = new UpdateProductCommand(
            id,
            request.Sku,
            request.Barcode,
            request.Name,
            request.Uom,
            request.IqdPrice,
            request.UsdPrice,
            request.ReorderLevel,
            request.RowVersion);
        return this.ToActionResult(await updateProductHandler.HandleAsync(cmd, ct));
    }

    [HttpDelete("products/{id:guid}")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> ArchiveProduct(Guid id, CancellationToken ct)
    {
        var result = await archiveProductHandler.HandleAsync(id, ct);
        return result.IsSuccess ? NoContent() : this.ToActionResult(result);
    }

    public sealed record AdjustStockRequest(
        Guid ProductId,
        Guid WarehouseId,
        MovementType AdjustmentType,
        decimal Quantity,
        string ReasonCode,
        string Notes);

    [HttpPost("inventory/adjustments")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> AdjustStock(
        [FromBody] AdjustStockRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new AdjustStockCommand(
            request.ProductId,
            request.WarehouseId,
            request.AdjustmentType,
            request.Quantity,
            request.ReasonCode,
            request.Notes,
            idempotencyKey ?? string.Empty);

        return this.ToActionResult(await adjustStockHandler.HandleAsync(cmd, ct), StatusCodes.Status201Created);
    }

    public sealed record TransferStockRequest(
        Guid ProductId,
        Guid FromWarehouseId,
        Guid ToWarehouseId,
        decimal Quantity);

    [HttpPost("inventory/transfers")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> TransferStock(
        [FromBody] TransferStockRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new TransferStockCommand(
            request.ProductId,
            request.FromWarehouseId,
            request.ToWarehouseId,
            request.Quantity,
            idempotencyKey ?? string.Empty);

        return this.ToActionResult(await transferStockHandler.HandleAsync(cmd, ct), StatusCodes.Status201Created);
    }

    [HttpGet("inventory/stocktakes")]
    public async Task<IActionResult> ListStocktakes(CancellationToken ct) =>
        this.ToActionResult(await listStocktakesHandler.HandleAsync(ct));

    [HttpPost("inventory/stocktakes")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> SubmitStocktake([FromBody] SubmitStocktakeCommand command, CancellationToken ct) =>
        this.ToActionResult(await submitStocktakeHandler.HandleAsync(command, ct), StatusCodes.Status201Created);

    [HttpPost("inventory/stocktakes/{sessionId:guid}/approve")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> ApproveStocktake(
        Guid sessionId,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new ApproveStocktakeCommand(sessionId, idempotencyKey ?? string.Empty);
        return this.ToActionResult(await approveStocktakeHandler.HandleAsync(cmd, ct));
    }
}
