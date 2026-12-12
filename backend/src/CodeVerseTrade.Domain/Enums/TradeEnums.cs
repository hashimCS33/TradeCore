namespace CodeVerseTrade.Domain.Enums;

public enum CurrencyCode
{
    IQD = 1,
    USD = 2
}

public enum MovementType
{
    PurchaseIn = 1,
    SaleOut = 2,
    TransferOut = 3,
    TransferIn = 4,
    SalesReturnIn = 5,
    PurchaseVoidOut = 6,
    PurchaseReturnOut = 7,
    AdjustmentIn = 8,
    AdjustmentOut = 9
}

public enum PurchaseStatus
{
    Unallocated = 1,
    PartiallySold = 2,
    Voided = 3,
    CreditNoteIssued = 4
}

public enum StocktakeStatus
{
    PendingReview = 1,
    Approved = 2
}

public static class TradeRoles
{
    public const string Owner = "Owner";
    public const string WarehouseManager = "WarehouseManager";
    public const string SalesClerk = "SalesClerk";
    public const string PlatformAdmin = "PlatformAdmin";
}
