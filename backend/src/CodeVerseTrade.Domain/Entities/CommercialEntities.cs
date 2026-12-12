using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Domain.Entities;

public sealed class SalesInvoice : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public Guid WarehouseId { get; set; }
    public CurrencyCode CurrencyCode { get; set; }
    public decimal InvoiceExchangeRate { get; set; } = 1m;
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public decimal TotalCostAtSale { get; set; }
    public bool CreditOverrideApproved { get; set; }
    public Guid? CreditOverrideApprovedByUserId { get; set; }
    public bool IsReturned { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public List<SalesInvoiceLine> Lines { get; set; } = [];
}

public sealed class SalesInvoiceLine : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid SalesInvoiceId { get; set; }
    public Guid ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal UnitCostAtSale { get; set; }
    public decimal LineTotal { get; set; }
}

public sealed class PurchaseInvoice : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public Guid WarehouseId { get; set; }
    public CurrencyCode CurrencyCode { get; set; }
    public decimal InvoiceExchangeRate { get; set; } = 1m;
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public PurchaseStatus Status { get; set; } = PurchaseStatus.Unallocated;
    public Guid? VoidPaymentCheckpoint { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public List<PurchaseInvoiceLine> Lines { get; set; } = [];
}

public sealed class PurchaseInvoiceLine : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid PurchaseInvoiceId { get; set; }
    public Guid ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal UnitCostInCostCurrency { get; set; }
    public decimal? PreReceiptQuantity { get; set; }
    public decimal? PreReceiptMwac { get; set; }
    public byte[]? ReceiptInventoryVersion { get; set; }
    public decimal LineTotal { get; set; }
}

public sealed class CostVarianceAudit : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid PurchaseInvoiceId { get; set; }
    public Guid ProductId { get; set; }
    public decimal ReturnedQuantity { get; set; }
    public decimal OriginalUnitCost { get; set; }
    public decimal CurrentAvgCost { get; set; }
    public decimal VarianceAmount { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class StocktakeSession : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid WarehouseId { get; set; }
    public StocktakeStatus Status { get; set; } = StocktakeStatus.PendingReview;
    public Guid CreatedByUserId { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public List<StocktakeLine> Lines { get; set; } = [];
}

public sealed class StocktakeLine : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid StocktakeSessionId { get; set; }
    public Guid ProductId { get; set; }
    public decimal BookQuantity { get; set; }
    public byte[]? BookRowVersion { get; set; }
    public decimal CountedQuantity { get; set; }
    public decimal VarianceQuantity { get; set; }
}

public sealed class IdempotencyRecord : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string OperationName { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public int ResponseStatusCode { get; set; }
    public string ResponseBodyJson { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}
