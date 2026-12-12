using CodeVerseTrade.Application.Features.Customers;
using CodeVerseTrade.Application.Features.Inventory;
using CodeVerseTrade.Application.Features.Inventory.AdjustStock;
using CodeVerseTrade.Application.Features.Inventory.Stocktake;
using CodeVerseTrade.Application.Features.Inventory.TransferStock;
using CodeVerseTrade.Application.Features.Products.UpdateAndArchiveProduct;
using CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Domain.Enums;
using Xunit;

namespace CodeVerseTrade.UnitTests;

public sealed class ValidatorRegressionTests
{
    [Fact]
    public void CreateSalesInvoiceValidator_RejectsEmptyLines_ExcessIqdPrecision_AndMissingIdempotencyKey()
    {
        var validator = new CreateSalesInvoiceValidator();
        var cmd = new CreateSalesInvoiceCommand(
            CustomerId: Guid.Empty,
            WarehouseId: Guid.Empty,
            CurrencyCode: CurrencyCode.IQD,
            PaidAmount: 100.5m,
            CreditOverrideRequested: false,
            IdempotencyKey: "",
            Lines: []);

        var errors = validator.Validate(cmd);
        Assert.True(errors.ContainsKey("customerId"));
        Assert.True(errors.ContainsKey("warehouseId"));
        Assert.True(errors.ContainsKey("paidAmount"));
        Assert.True(errors.ContainsKey("idempotencyKey"));
        Assert.True(errors.ContainsKey("lines"));
    }

    [Fact]
    public void TransferStockValidator_RejectsSameWarehouse_AndNonPositiveQuantity()
    {
        var wh = Guid.NewGuid();
        var validator = new TransferStockValidator();
        var errors = validator.Validate(new TransferStockCommand(Guid.NewGuid(), wh, wh, 0m, ""));

        Assert.True(errors.ContainsKey("destinationWarehouseId"));
        Assert.True(errors.ContainsKey("quantity"));
        Assert.True(errors.ContainsKey("idempotencyKey"));
    }

    [Fact]
    public void StockMutationValidators_RejectCountsThatSqlWouldRound()
    {
        var transfer = new TransferStockValidator().Validate(new TransferStockCommand(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0.0005m, "transfer"));
        var stocktake = new StocktakeValidator().ValidateSubmit(new SubmitStocktakeCommand(
            Guid.NewGuid(), [new StocktakeCountItem(Guid.NewGuid(), 0.0005m)]));

        Assert.True(transfer.ContainsKey("quantity"));
        Assert.True(stocktake.ContainsKey("items[0].countedQuantity"));
    }

    [Fact]
    public void StocktakeValidator_RejectsNegativeCountedQuantity()
    {
        var validator = new StocktakeValidator();
        var errors = validator.ValidateSubmit(new SubmitStocktakeCommand(
            Guid.NewGuid(),
            [new StocktakeCountItem(Guid.NewGuid(), -1m)]));

        Assert.True(errors.ContainsKey("items[0].countedQuantity"));
    }

    [Fact]
    public void RecordCustomerReceiptValidator_RejectsFractionalIqd()
    {
        var validator = new RecordCustomerReceiptValidator();
        var result = validator.Validate(new RecordCustomerReceiptCommand(
            Guid.NewGuid(),
            CurrencyCode.IQD,
            500.25m,
            null,
            null,
            "idem-1"));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.ValidationErrors);
        Assert.True(result.ValidationErrors!.ContainsKey("amount"));
    }

    [Fact]
    public void SalesAndPurchaseValidators_RejectFiveDecimalExchangeRate_AndFourDecimalQuantity()
    {
        var saleValidator = new CreateSalesInvoiceValidator();
        var saleErrors = saleValidator.Validate(new CreateSalesInvoiceCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            CurrencyCode.USD,
            0m,
            false,
            "idem-sale-1",
            [new SalesLineRequest(Guid.NewGuid(), 1.2345m)],
            InvoiceExchangeRate: 1500.12345m));

        Assert.True(saleErrors.ContainsKey("invoiceExchangeRate"));
        Assert.True(saleErrors.ContainsKey("lines[0].quantity"));

        var purchaseValidator = new CreatePurchaseInvoiceValidator();
        var purErrors = purchaseValidator.Validate(new CreatePurchaseInvoiceCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            CurrencyCode.IQD,
            InvoiceExchangeRate: 1480.12345m,
            PaidAmount: 0m,
            IdempotencyKey: "idem-pur-1",
            Lines: [new PurchaseLineRequest(Guid.NewGuid(), 2.5555m, 1000m)]));

        Assert.True(purErrors.ContainsKey("invoiceExchangeRate"));
        Assert.True(purErrors.ContainsKey("lines[0].quantity"));
    }

    [Fact]
    public void UpdateProduct_AdjustStock_And_CreateWarehouse_Validators_RejectInvalidInputs()
    {
        var prodVal = new UpdateProductValidator();
        var prodErrs = prodVal.Validate(new UpdateProductCommand(
            Guid.NewGuid(), "SKU-1", null, "Item", "Carton", 1000m, 1m, 5m, "not-valid-base64!"));
        Assert.True(prodErrs.ContainsKey("rowVersion"));

        var adjVal = new AdjustStockValidator();
        var adjErrs = adjVal.Validate(new AdjustStockCommand(
            Guid.NewGuid(), Guid.NewGuid(), MovementType.SaleOut, 0m, "", "", ""));
        Assert.True(adjErrs.ContainsKey("adjustmentType"));
        Assert.True(adjErrs.ContainsKey("quantity"));
        Assert.True(adjErrs.ContainsKey("reasonCode"));
        Assert.True(adjErrs.ContainsKey("notes"));
        Assert.True(adjErrs.ContainsKey("idempotencyKey"));

        var whVal = new CreateWarehouseValidator();
        var whErrs = whVal.Validate(new CreateWarehouseCommand("", null));
        Assert.True(whErrs.ContainsKey("name"));
    }
}
