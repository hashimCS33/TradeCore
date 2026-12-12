using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Sales;

public sealed record SalesInvoiceSummaryDto(
    Guid Id,
    string InvoiceNumber,
    Guid CustomerId,
    Guid WarehouseId,
    CurrencyCode CurrencyCode,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal RemainingAmount,
    bool IsReturned,
    bool CreditOverrideApproved,
    DateTime CreatedAtUtc);

public sealed record SalesInvoicePrintLineDto(
    Guid ProductId,
    string ProductName,
    string Sku,
    decimal Quantity,
    decimal UnitPrice,
    decimal LineTotal);

public sealed record SalesInvoicePrintDto(
    Guid Id,
    string InvoiceNumber,
    string TenantName,
    string CustomerName,
    string CustomerCity,
    string WarehouseName,
    CurrencyCode CurrencyCode,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal RemainingAmount,
    bool IsReturned,
    DateTime CreatedAtUtc,
    IReadOnlyList<SalesInvoicePrintLineDto> Lines);

public sealed class ListSalesInvoicesHandler(ITradeStore store)
{
    public async Task<Result<PagedResult<SalesInvoiceSummaryDto>>> HandleAsync(
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 100);
        var (invoices, totalCount) = await store.ListSalesInvoicesPagedAsync(safePage, safePageSize, ct);
        var list = invoices
            .Select(i => new SalesInvoiceSummaryDto(
                i.Id,
                i.InvoiceNumber,
                i.CustomerId,
                i.WarehouseId,
                i.CurrencyCode,
                i.TotalAmount,
                i.PaidAmount,
                i.RemainingAmount,
                i.IsReturned,
                i.CreditOverrideApproved,
                i.CreatedAtUtc))
            .ToList();

        var totalPages = totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)safePageSize);
        return Result<PagedResult<SalesInvoiceSummaryDto>>.Success(
            new PagedResult<SalesInvoiceSummaryDto>(list, safePage, safePageSize, totalCount, totalPages));
    }
}

public sealed class GetSalesInvoicePrintHandler(ITradeStore store, ITenantContext tenant)
{
    public async Task<Result<SalesInvoicePrintDto>> HandleAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var invoice = await store.GetSalesInvoiceWithLinesAsync(invoiceId, ct);
        if (invoice is null)
            return Result<SalesInvoicePrintDto>.NotFound("Sales invoice not found.");

        var tenantEntity = await store.GetTenantAsync(tenant.TenantId, ct);
        var customer = await store.GetCustomerByIdAsync(invoice.CustomerId, ct);
        var warehouse = await store.GetWarehouseAsync(invoice.WarehouseId, ct);
        var products = (await store.ListProductsAsync(ct)).ToDictionary(p => p.Id);

        var lines = invoice.Lines
            .Select(l =>
            {
                products.TryGetValue(l.ProductId, out var p);
                return new SalesInvoicePrintLineDto(
                    l.ProductId,
                    p?.Name ?? "Unknown Product",
                    p?.Sku ?? string.Empty,
                    l.Quantity,
                    l.UnitPrice,
                    l.LineTotal);
            })
            .ToList();

        return Result<SalesInvoicePrintDto>.Success(new SalesInvoicePrintDto(
            invoice.Id,
            invoice.InvoiceNumber,
            tenantEntity?.Name ?? "TradeCore",
            customer?.Name ?? "Unknown Customer",
            customer?.City ?? string.Empty,
            warehouse?.Name ?? "Warehouse",
            invoice.CurrencyCode,
            invoice.TotalAmount,
            invoice.PaidAmount,
            invoice.RemainingAmount,
            invoice.IsReturned,
            invoice.CreatedAtUtc,
            lines));
    }
}
