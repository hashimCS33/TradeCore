using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodeVerseTrade.Infrastructure.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261208120000_AddStocktakeBookRowVersion")]
public sealed class AddStocktakeBookRowVersion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<byte[]>(
            name: "BookRowVersion", table: "StocktakeLines", type: "varbinary(8)", maxLength: 8, nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "BookRowVersion", table: "StocktakeLines");
}
