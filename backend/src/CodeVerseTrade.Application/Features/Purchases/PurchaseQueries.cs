using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Purchases;

public sealed record PurchaseSummaryLineDto(Guid ProductId, decimal Quantity);

public sealed record PurchaseInvoiceSummaryDto(
    Guid Id,
    string InvoiceNumber,
    Guid SupplierId,
    Guid WarehouseId,
    CurrencyCode CurrencyCode,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal RemainingAmount,
    PurchaseStatus Status,
    DateTime CreatedAtUtc,
    int ItemCount = 1,
    IReadOnlyList<PurchaseSummaryLineDto>? Lines = null);

public sealed class ListPurchasesHandler(ITradeStore store)
{
    public async Task<Result<PagedResult<PurchaseInvoiceSummaryDto>>> HandleAsync(
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 100);
        var (purchases, totalCount) = await store.ListPurchaseInvoicesPagedAsync(safePage, safePageSize, ct);
        var list = new List<PurchaseInvoiceSummaryDto>(purchases.Count);

        foreach (var p in purchases)
        {
            var effectiveStatus = p.Status;
            if (effectiveStatus == PurchaseStatus.Unallocated)
            {
                foreach (var line in p.Lines)
                {
                    if (await store.HasSubsequentStockOutAsync(line.ProductId, p.CreatedAtUtc, ct))
                    {
                        effectiveStatus = PurchaseStatus.PartiallySold;
                        break;
                    }
                }
            }

            list.Add(new PurchaseInvoiceSummaryDto(
                p.Id,
                p.InvoiceNumber,
                p.SupplierId,
                p.WarehouseId,
                p.CurrencyCode,
                p.TotalAmount,
                p.PaidAmount,
                p.RemainingAmount,
                effectiveStatus,
                p.CreatedAtUtc,
                p.Lines.Count > 0 ? p.Lines.Count : 1,
                p.Lines
                    .GroupBy(l => l.ProductId)
                    .Select(g => new PurchaseSummaryLineDto(g.Key, g.Sum(l => l.Quantity)))
                    .ToList()));
        }

        var totalPages = totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)safePageSize);
        return Result<PagedResult<PurchaseInvoiceSummaryDto>>.Success(
            new PagedResult<PurchaseInvoiceSummaryDto>(list, safePage, safePageSize, totalCount, totalPages));
    }
}
