using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;

public sealed record PurchaseLineRequest(Guid ProductId, decimal Quantity, decimal UnitCost);

public sealed record CreatePurchaseInvoiceCommand(
    Guid SupplierId,
    Guid WarehouseId,
    CurrencyCode CurrencyCode,
    decimal InvoiceExchangeRate,
    decimal PaidAmount,
    string IdempotencyKey,
    IReadOnlyList<PurchaseLineRequest> Lines);

public sealed record PurchaseInvoiceDto(
    Guid Id,
    string InvoiceNumber,
    Guid SupplierId,
    string SupplierName,
    Guid WarehouseId,
    string WarehouseName,
    CurrencyCode CurrencyCode,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal RemainingAmount,
    int ItemCount,
    PurchaseStatus Status,
    DateTime CreatedAtUtc);

public sealed class CreatePurchaseInvoiceValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(CreatePurchaseInvoiceCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(request.CurrencyCode))
            errors["currencyCode"] = ["عملة الفاتورة يجب أن تكون IQD أو USD."];
        if (request.SupplierId == Guid.Empty)
            errors["supplierId"] = ["المورد مطلوب."];
        if (request.WarehouseId == Guid.Empty)
            errors["warehouseId"] = ["المخزن المستلم مطلوب."];
        if (request.InvoiceExchangeRate <= 0 || MoneyMath.HasExcessRatePrecision(request.InvoiceExchangeRate))
            errors["invoiceExchangeRate"] = ["سعر الصرف يجب أن يكون أكبر من صفر وبحد أقصى 4 منازل عشرية."];
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 128)
            errors["idempotencyKey"] = ["معرف منع التكرار مطلوب."];
        if (request.Lines is null || request.Lines.Count == 0)
            errors["lines"] = ["يجب إضافة صنف واحد على الأقل لفاتورة الشراء."];
        else
        {
            for (var i = 0; i < request.Lines.Count; i++)
            {
                var line = request.Lines[i];
                if (line.ProductId == Guid.Empty)
                    errors[$"lines[{i}].productId"] = ["معرف الصنف غير صالح."];
                if (line.Quantity <= 0)
                    errors[$"lines[{i}].quantity"] = ["كمية الصنف يجب أن تكون أكبر من صفر."];
                else if (MoneyMath.HasExcessQuantityPrecision(line.Quantity))
                    errors[$"lines[{i}].quantity"] = ["كمية الصنف تقبل 3 منازل عشرية كحد أقصى."];
                if (line.UnitCost <= 0 || MoneyMath.HasExcessPrecision(line.UnitCost, request.CurrencyCode))
                    errors[$"lines[{i}].unitCost"] = ["تكلفة الوحدة غير صالحة."];
            }
        }
        if (request.PaidAmount < 0 || MoneyMath.HasExcessPrecision(request.PaidAmount, request.CurrencyCode))
            errors["paidAmount"] = ["المبلغ المدفوع للمورد غير صالح."];
        return errors;
    }
}
