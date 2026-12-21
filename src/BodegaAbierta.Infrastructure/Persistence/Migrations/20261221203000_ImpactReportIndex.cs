using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BodegaAbierta.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Phase 6: the impact report index also covers InventoryLotId, so the report's join to InventoryLots
    /// needs no key lookup into StockMovements (docs/query-tuning.md).
    /// </summary>
    public partial class ImpactReportIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockMovements_FoodBankId_Type_OccurredAt",
                table: "StockMovements");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_FoodBankId_Type_OccurredAt",
                table: "StockMovements",
                columns: new[] { "FoodBankId", "Type", "OccurredAt" })
                .Annotation("SqlServer:Include", new[] { "Quantity", "InventoryLotId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockMovements_FoodBankId_Type_OccurredAt",
                table: "StockMovements");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_FoodBankId_Type_OccurredAt",
                table: "StockMovements",
                columns: new[] { "FoodBankId", "Type", "OccurredAt" })
                .Annotation("SqlServer:Include", new[] { "Quantity" });
        }
    }
}
