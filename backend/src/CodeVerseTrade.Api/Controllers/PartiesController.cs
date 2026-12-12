using CodeVerseTrade.Api.Common;
using CodeVerseTrade.Application.Features.Customers;
using CodeVerseTrade.Application.Features.Suppliers;
using CodeVerseTrade.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CodeVerseTrade.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1")]
public sealed class PartiesController(
    ListCustomersHandler listCustomersHandler,
    CreateCustomerHandler createCustomerHandler,
    UpdateCustomerHandler updateCustomerHandler,
    ArchiveCustomerHandler archiveCustomerHandler,
    RecordCustomerReceiptHandler recordCustomerReceiptHandler,
    GetCustomerStatementHandler customerStatementHandler,
    ListSuppliersHandler listSuppliersHandler,
    CreateSupplierHandler createSupplierHandler,
    UpdateSupplierHandler updateSupplierHandler,
    ArchiveSupplierHandler archiveSupplierHandler,
    RecordSupplierPaymentHandler recordSupplierPaymentHandler) : ControllerBase
{
    [HttpGet("customers")]
    public async Task<IActionResult> ListCustomers(CancellationToken ct) =>
        this.ToActionResult(await listCustomersHandler.HandleAsync(ct));

    [HttpPost("customers")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.SalesClerk}")]
    public async Task<IActionResult> CreateCustomer(
        [FromBody] CreateCustomerCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct) =>
        this.ToActionResult(await createCustomerHandler.HandleAsync(command, idempotencyKey, ct), StatusCodes.Status201Created);

    public sealed record UpdateCustomerRequest(
        string Name,
        string? City,
        decimal IqdCreditLimit,
        decimal UsdCreditLimit);

    [HttpPut("customers/{id:guid}")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.SalesClerk}")]
    public async Task<IActionResult> UpdateCustomer(Guid id, [FromBody] UpdateCustomerRequest request, CancellationToken ct) =>
        this.ToActionResult(await updateCustomerHandler.HandleAsync(
            new UpdateCustomerCommand(id, request.Name, request.City, request.IqdCreditLimit, request.UsdCreditLimit), ct));

    [HttpDelete("customers/{id:guid}")]
    [Authorize(Roles = TradeRoles.Owner)]
    public async Task<IActionResult> ArchiveCustomer(Guid id, CancellationToken ct)
    {
        var result = await archiveCustomerHandler.HandleAsync(id, ct);
        return result.IsSuccess ? NoContent() : this.ToActionResult(result);
    }

    public sealed record CustomerReceiptRequest(
        CurrencyCode CurrencyCode,
        decimal Amount,
        string? ReferenceNumber,
        string? Description);

    [HttpPost("customers/{id:guid}/receipts")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.SalesClerk}")]
    public async Task<IActionResult> RecordReceipt(
        Guid id,
        [FromBody] CustomerReceiptRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new RecordCustomerReceiptCommand(
            id,
            request.CurrencyCode,
            request.Amount,
            request.ReferenceNumber,
            request.Description,
            idempotencyKey ?? string.Empty);

        return this.ToActionResult(await recordCustomerReceiptHandler.HandleAsync(cmd, ct), StatusCodes.Status201Created);
    }

    [HttpGet("customers/{id:guid}/statement")]
    public async Task<IActionResult> GetStatement(
        Guid id,
        [FromQuery] CurrencyCode currency = CurrencyCode.IQD,
        CancellationToken ct = default) =>
        this.ToActionResult(await customerStatementHandler.HandleAsync(id, currency, ct));

    [HttpGet("suppliers")]
    public async Task<IActionResult> ListSuppliers(CancellationToken ct) =>
        this.ToActionResult(await listSuppliersHandler.HandleAsync(ct));

    [HttpPost("suppliers")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> CreateSupplier(
        [FromBody] CreateSupplierCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct) =>
        this.ToActionResult(await createSupplierHandler.HandleAsync(command, idempotencyKey, ct), StatusCodes.Status201Created);

    public sealed record UpdateSupplierRequest(string Name, string? Contact);

    [HttpPut("suppliers/{id:guid}")]
    [Authorize(Roles = $"{TradeRoles.Owner},{TradeRoles.WarehouseManager}")]
    public async Task<IActionResult> UpdateSupplier(Guid id, [FromBody] UpdateSupplierRequest request, CancellationToken ct) =>
        this.ToActionResult(await updateSupplierHandler.HandleAsync(new UpdateSupplierCommand(id, request.Name, request.Contact), ct));

    [HttpDelete("suppliers/{id:guid}")]
    [Authorize(Roles = TradeRoles.Owner)]
    public async Task<IActionResult> ArchiveSupplier(Guid id, CancellationToken ct)
    {
        var result = await archiveSupplierHandler.HandleAsync(id, ct);
        return result.IsSuccess ? NoContent() : this.ToActionResult(result);
    }

    public sealed record SupplierPaymentRequest(
        CurrencyCode CurrencyCode,
        decimal Amount,
        string? ReferenceNumber,
        string? Description);

    [HttpPost("suppliers/{id:guid}/payments")]
    [Authorize(Roles = TradeRoles.Owner)]
    public async Task<IActionResult> RecordSupplierPayment(
        Guid id,
        [FromBody] SupplierPaymentRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var cmd = new RecordSupplierPaymentCommand(
            id,
            request.CurrencyCode,
            request.Amount,
            request.ReferenceNumber,
            request.Description,
            idempotencyKey ?? string.Empty);

        return this.ToActionResult(await recordSupplierPaymentHandler.HandleAsync(cmd, ct), StatusCodes.Status201Created);
    }
}
