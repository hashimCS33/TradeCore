using CodeVerseTrade.Api.Common;
using CodeVerseTrade.Application.Features.Purchases;
using CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;
using CodeVerseTrade.Application.Features.Purchases.VoidOrReturnPurchase;
using CodeVerseTrade.Application.Features.Sales;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Application.Features.Sales.ReturnSalesInvoice;
using CodeVerseTrade.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CodeVerseTrade.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1")]
public sealed class CommerceController(
    ListSalesInvoicesHandler listSalesHandler,
    GetSalesInvoicePrintHandler printSaleHandler,
    CreateSalesInvoiceHandler createSaleHandler,
    ReturnSalesInvoiceHandler returnSaleHandler,
    ListPurchasesHandler listPurchasesHandler,
    CreatePurchaseInvoiceHandler createPurchaseHandler,
    VoidPurchaseInvoiceHandler voidPurchaseHandler,
    ReturnPurchaseInvoiceHandler returnPurchaseHandler) : ControllerBase
{
    public sealed record CreateSalesInvoiceRequest(
        Guid CustomerId,
        Guid WarehouseId,
        CurrencyCode CurrencyCode,
        decimal PaidAmount,
        bool CreditOverrideRequested,
        IReadOnlyList<SalesLineRequest> Lines,
        decimal InvoiceExchangeRate = 1m);

    [HttpGet("sales-invoices")]
    public async Task<IActionResult> ListSales(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        this.ToActionResult(await listSalesHandler.HandleAsync(page, pageSize, ct));

    [HttpGet("sales-invoices/{id:guid}/print")]
    public async Task<IActionResult> PrintSale(Guid id, CancellationToken ct) =>
        this.ToActionResult(await printSaleHandler.HandleAsync(id, ct));

    [HttpPost("sales-invoices")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.SalesClerk}")]
    public async Task<IActionResult> CreateSale(
        [FromBody] CreateSalesInvoiceRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new CreateSalesInvoiceCommand(
            request.CustomerId,
            request.WarehouseId,
            request.CurrencyCode,
            request.PaidAmount,
            request.CreditOverrideRequested,
            idempotencyKey ?? string.Empty,
            request.Lines,
            request.InvoiceExchangeRate);

        return this.ToActionResult(await createSaleHandler.HandleAsync(cmd, ct), StatusCodes.Status201Created);
    }

    [HttpPost("sales-invoices/{id:guid}/return")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> ReturnSale(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new ReturnSalesInvoiceCommand(id, idempotencyKey ?? string.Empty);
        return this.ToActionResult(await returnSaleHandler.HandleAsync(cmd, ct));
    }

    public sealed record CreatePurchaseInvoiceRequest(
        Guid SupplierId,
        Guid WarehouseId,
        CurrencyCode CurrencyCode,
        decimal InvoiceExchangeRate,
        decimal PaidAmount,
        IReadOnlyList<PurchaseLineRequest> Lines);

    [HttpGet("purchase-invoices")]
    public async Task<IActionResult> ListPurchases(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        this.ToActionResult(await listPurchasesHandler.HandleAsync(page, pageSize, ct));

    [HttpPost("purchase-invoices")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> CreatePurchase(
        [FromBody] CreatePurchaseInvoiceRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new CreatePurchaseInvoiceCommand(
            request.SupplierId,
            request.WarehouseId,
            request.CurrencyCode,
            request.InvoiceExchangeRate,
            request.PaidAmount,
            idempotencyKey ?? string.Empty,
            request.Lines);

        return this.ToActionResult(await createPurchaseHandler.HandleAsync(cmd, ct), StatusCodes.Status201Created);
    }

    [HttpPost("purchase-invoices/{id:guid}/void")]
    [Authorize(Roles = TradeRoles.Owner)]
    public async Task<IActionResult> VoidPurchase(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new VoidPurchaseInvoiceCommand(id, idempotencyKey ?? string.Empty);
        return this.ToActionResult(await voidPurchaseHandler.HandleAsync(cmd, ct));
    }

    [HttpPost("purchase-invoices/{id:guid}/return")]
    [Authorize(Roles = TradeRoles.Owner)]
    public async Task<IActionResult> ReturnPurchase(
        Guid id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ConfirmPurchaseCreditNoteRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new ReturnPurchaseInvoiceCommand(
            id,
            idempotencyKey ?? string.Empty,
            request?.ConfirmedCreditNoteAmount,
            request?.ReturnedLines);
        return this.ToActionResult(await returnPurchaseHandler.HandleAsync(cmd, ct));
    }
}

public sealed record ConfirmPurchaseCreditNoteRequest(
    decimal? ConfirmedCreditNoteAmount,
    IReadOnlyList<PurchaseReturnLineRequest>? ReturnedLines = null);
