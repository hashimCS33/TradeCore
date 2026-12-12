using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;

namespace CodeVerseTrade.Application.Features.Inventory;

public sealed record WarehouseDto(
    Guid Id,
    string Name,
    string Location,
    bool IsActive);

public sealed class ListWarehousesHandler(ITradeStore store)
{
    public async Task<Result<IReadOnlyList<WarehouseDto>>> HandleAsync(CancellationToken ct = default)
    {
        var list = await store.ListWarehousesAsync(ct);
        return Result<IReadOnlyList<WarehouseDto>>.Success(
            list.Select(w => new WarehouseDto(w.Id, w.Name, w.Location, w.IsActive)).ToList());
    }
}
