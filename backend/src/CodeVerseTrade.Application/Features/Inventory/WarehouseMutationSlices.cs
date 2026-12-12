using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;

namespace CodeVerseTrade.Application.Features.Inventory;

public sealed record CreateWarehouseCommand(string Name, string? Location);

public sealed record UpdateWarehouseCommand(Guid Id, string Name, string? Location);

public sealed class CreateWarehouseValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(CreateWarehouseCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name))
            errors["name"] = ["اسم المخزن مطلوب."];
        else if (request.Name.Trim().Length > 150)
            errors["name"] = ["اسم المخزن يجب ألا يتجاوز 150 حرفاً."];
        if (!string.IsNullOrWhiteSpace(request.Location) && request.Location.Trim().Length > 200)
            errors["location"] = ["موقع المخزن يجب ألا يتجاوز 200 حرف."];
        return errors;
    }
}

public sealed class CreateWarehouseHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    ITimeProvider clock,
    CreateWarehouseValidator validator)
{
    public async Task<Result<WarehouseDto>> HandleAsync(CreateWarehouseCommand request, CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<WarehouseDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<WarehouseDto>.ValidationFailure("بيانات المخزن غير صالحة.", errors);

        var name = request.Name.Trim();
        if (await store.GetWarehouseByNameAsync(name, ct) is not null)
            return Result<WarehouseDto>.Conflict($"يوجد مخزن بنفس الاسم ({name}) مسبقاً.");

        var warehouse = new Warehouse
        {
            Id = Guid.NewGuid(),
            TenantId = tenantContext.TenantId,
            Name = name,
            Location = string.IsNullOrWhiteSpace(request.Location) ? string.Empty : request.Location.Trim(),
            IsActive = true,
            CreatedAtUtc = clock.UtcNow
        };

        store.AddWarehouse(warehouse);
        await store.SaveChangesAsync(ct);

        return Result<WarehouseDto>.Success(new WarehouseDto(warehouse.Id, warehouse.Name, warehouse.Location, warehouse.IsActive));
    }
}

public sealed class UpdateWarehouseValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(UpdateWarehouseCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Id == Guid.Empty)
            errors["id"] = ["معرف المخزن مطلوب."];
        if (string.IsNullOrWhiteSpace(request.Name))
            errors["name"] = ["اسم المخزن مطلوب."];
        else if (request.Name.Trim().Length > 150)
            errors["name"] = ["اسم المخزن يجب ألا يتجاوز 150 حرفاً."];
        if (!string.IsNullOrWhiteSpace(request.Location) && request.Location.Trim().Length > 200)
            errors["location"] = ["موقع المخزن يجب ألا يتجاوز 200 حرف."];
        return errors;
    }
}

public sealed class UpdateWarehouseHandler(
    ITradeStore store,
    ITenantContext tenantContext,
    UpdateWarehouseValidator validator)
{
    public async Task<Result<WarehouseDto>> HandleAsync(UpdateWarehouseCommand request, CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result<WarehouseDto>.Forbidden("حساب الشركة غير نشط حالياً.");

        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<WarehouseDto>.ValidationFailure("بيانات تعديل المخزن غير صالحة.", errors);

        var warehouse = await store.GetWarehouseForUpdateAsync(request.Id, ct);
        if (warehouse is null)
            return Result<WarehouseDto>.NotFound("المخزن المحدد غير موجود.");
        if (!warehouse.IsActive)
            return Result<WarehouseDto>.Conflict("لا يمكن تعديل مخزن مؤرشف.");

        var name = request.Name.Trim();
        var duplicate = await store.GetWarehouseByNameAsync(name, ct);
        if (duplicate is not null && duplicate.Id != warehouse.Id)
            return Result<WarehouseDto>.Conflict($"يوجد مخزن آخر بنفس الاسم ({name}).");

        warehouse.Name = name;
        warehouse.Location = string.IsNullOrWhiteSpace(request.Location) ? string.Empty : request.Location.Trim();
        await store.SaveChangesAsync(ct);

        return Result<WarehouseDto>.Success(new WarehouseDto(warehouse.Id, warehouse.Name, warehouse.Location, warehouse.IsActive));
    }
}

public sealed class ArchiveWarehouseHandler(
    ITradeStore store,
    ITenantContext tenantContext)
{
    public async Task<Result> HandleAsync(Guid warehouseId, CancellationToken ct = default)
    {
        if (!tenantContext.IsTenantActive)
            return Result.Forbidden("حساب الشركة غير نشط حالياً.");

        var warehouse = await store.GetWarehouseForUpdateAsync(warehouseId, ct);
        if (warehouse is null)
            return Result.NotFound("المخزن المحدد غير موجود.");

        if (warehouse.IsActive)
        {
            if (await store.HasPositiveWarehouseStockAsync(warehouseId, ct))
                return Result.Conflict("لا يمكن أرشفة مخزن يحتوي على رصيد بضاعة موجب. قم بنقل البضاعة أولاً.");

            warehouse.IsActive = false;
            await store.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}
