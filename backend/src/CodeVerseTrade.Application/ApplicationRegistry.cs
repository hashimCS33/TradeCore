using CodeVerseTrade.Application.Features.Auth;
using CodeVerseTrade.Application.Features.Auth.Login;
using CodeVerseTrade.Application.Features.Customers;
using CodeVerseTrade.Application.Features.Dashboard;
using CodeVerseTrade.Application.Features.Inventory;
using CodeVerseTrade.Application.Features.Inventory.AdjustStock;
using CodeVerseTrade.Application.Features.Inventory.Stocktake;
using CodeVerseTrade.Application.Features.Inventory.TransferStock;
using CodeVerseTrade.Application.Features.Products;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Products.UpdateAndArchiveProduct;
using CodeVerseTrade.Application.Features.Purchases;
using CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;
using CodeVerseTrade.Application.Features.Purchases.VoidOrReturnPurchase;
using CodeVerseTrade.Application.Features.Reports;
using CodeVerseTrade.Application.Features.Sales;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Application.Features.Sales.ReturnSalesInvoice;
using CodeVerseTrade.Application.Features.Suppliers;

namespace CodeVerseTrade.Application;

/// <summary>
/// Explicit, reflection-free registration table of Application handlers and validators.
/// Infrastructure/Api registers these into IServiceCollection without Application needing DI NuGet packages.
/// </summary>
public static class ApplicationRegistry
{
    public static IReadOnlyList<Type> ScopedServiceTypes { get; } =
    [
        // Auth
        typeof(LoginValidator),
        typeof(LoginHandler),
        typeof(LogoutHandler),
        typeof(GetCurrentUserHandler),

        // Dashboard
        typeof(GetDashboardSummaryHandler),

        // Products
        typeof(CreateProductValidator),
        typeof(CreateProductHandler),
        typeof(UpdateProductValidator),
        typeof(UpdateProductHandler),
        typeof(ArchiveProductHandler),
        typeof(ListProductsHandler),
        typeof(LookupBarcodeHandler),

        // Sales
        typeof(CreateSalesInvoiceValidator),
        typeof(CreateSalesInvoiceHandler),
        typeof(ReturnSalesInvoiceValidator),
        typeof(ReturnSalesInvoiceHandler),
        typeof(ListSalesInvoicesHandler),
        typeof(GetSalesInvoicePrintHandler),

        // Purchases
        typeof(CreatePurchaseInvoiceValidator),
        typeof(CreatePurchaseInvoiceHandler),
        typeof(VoidPurchaseValidator),
        typeof(VoidPurchaseInvoiceHandler),
        typeof(ReturnPurchaseInvoiceHandler),
        typeof(ListPurchasesHandler),

        // Inventory (Warehouses, Adjustments, Transfers & Stocktake US-06 / US-14)
        typeof(ListWarehousesHandler),
        typeof(CreateWarehouseValidator),
        typeof(CreateWarehouseHandler),
        typeof(UpdateWarehouseValidator),
        typeof(UpdateWarehouseHandler),
        typeof(ArchiveWarehouseHandler),
        typeof(AdjustStockValidator),
        typeof(AdjustStockHandler),
        typeof(TransferStockValidator),
        typeof(TransferStockHandler),
        typeof(StocktakeValidator),
        typeof(SubmitStocktakeHandler),
        typeof(ApproveStocktakeHandler),
        typeof(ListStocktakesHandler),

        // Customers
        typeof(CreateCustomerValidator),
        typeof(CreateCustomerHandler),
        typeof(UpdateCustomerValidator),
        typeof(UpdateCustomerHandler),
        typeof(ArchiveCustomerHandler),
        typeof(RecordCustomerReceiptValidator),
        typeof(RecordCustomerReceiptHandler),
        typeof(ListCustomersHandler),
        typeof(GetCustomerStatementHandler),

        // Suppliers
        typeof(CreateSupplierValidator),
        typeof(CreateSupplierHandler),
        typeof(UpdateSupplierValidator),
        typeof(UpdateSupplierHandler),
        typeof(ArchiveSupplierHandler),
        typeof(RecordSupplierPaymentValidator),
        typeof(RecordSupplierPaymentHandler),
        typeof(ListSuppliersHandler),

        // Reports (US-15)
        typeof(GetOperationalReportsHandler)
    ];
}
