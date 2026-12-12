using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;

public sealed record SalesLineRequest(Guid ProductId, decimal Quantity);

public sealed record CreateSalesInvoiceCommand(
    Guid CustomerId,
    Guid WarehouseId,
    CurrencyCode CurrencyCode,
    decimal PaidAmount,
    bool CreditOverrideRequested,
    string IdempotencyKey,
    IReadOnlyList<SalesLineRequest> Lines,
    decimal InvoiceExchangeRate = 1m);

public sealed record SalesInvoiceLineDto(
    Guid ProductId,
    string ProductName,
    decimal Quantity,
    decimal UnitPrice,
    decimal UnitCostAtSale,
    decimal LineTotal);

public sealed record SalesInvoiceDto(
    Guid Id,
    string InvoiceNumber,
    Guid CustomerId,
    string CustomerName,
    Guid WarehouseId,
    string WarehouseName,
    CurrencyCode CurrencyCode,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal RemainingAmount,
    decimal TotalCostAtSale,
    bool CreditOverrideApproved,
    bool IsReturned,
    DateTime CreatedAtUtc,
    IReadOnlyList<SalesInvoiceLineDto> Lines);

public sealed class CreateSalesInvoiceValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(CreateSalesInvoiceCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(request.CurrencyCode))
            errors["currencyCode"] = ["عملة الفاتورة يجب أن تكون IQD أو USD."];
        if (request.CustomerId == Guid.Empty)
            errors["customerId"] = ["العميل مطلوب."];
        if (request.WarehouseId == Guid.Empty)
            errors["warehouseId"] = ["المخزن مطلوب."];
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 128)
            errors["idempotencyKey"] = ["معرف منع التكرار مطلوب (1-128 حرف)."];
        if (request.InvoiceExchangeRate <= 0 || MoneyMath.HasExcessRatePrecision(request.InvoiceExchangeRate))
            errors["invoiceExchangeRate"] = ["سعر الصرف يجب أن يكون أكبر من صفر وبحد أقصى 4 منازل عشرية."];
        if (request.Lines is null || request.Lines.Count == 0)
            errors["lines"] = ["يجب إضافة صنف واحد على الأقل للفاتورة."];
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
            }
        }
        if (request.PaidAmount < 0)
            errors["paidAmount"] = ["المبلغ المدفوع لا يمكن أن يكون سالباً."];
        else if (MoneyMath.HasExcessPrecision(request.PaidAmount, request.CurrencyCode))
            errors["paidAmount"] = [request.CurrencyCode == CurrencyCode.IQD
                ? "الدينار العراقي يقبل أعداداً صحيحة فقط."
                : "الدولار الأمريكي يقبل منزلتين عشريتين كحد أقصى."];

        return errors;
    }
}
