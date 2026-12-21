using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BodegaAbierta.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// ADR 0002: append-only inventory ledger. Creates StockMovements, turns every existing lot into an
    /// opening Intake movement plus one Allocation movement per existing distribution line, and relaxes the
    /// lot check constraint because the cached balance may now go negative after an offline sync.
    /// </summary>
    public partial class InventoryLedger : Migration
    {
        // Base units per unit of measure, as in StockQuantity: grams per kilogram, 1 per piece.
        private const string Factor = "CASE {0}.[Unit] WHEN N'Kilogram' THEN 1000 ELSE 1 END";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryLots_Quantities",
                table: "InventoryLots");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryLots_Quantities",
                table: "InventoryLots",
                sql: "[InitialQuantity] > 0");

            migrationBuilder.CreateTable(
                name: "StockMovements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FoodBankId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InventoryLotId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Quantity = table.Column<long>(type: "bigint", nullable: false),
                    Actor = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ClientMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockMovements", x => x.Id);
                    table.CheckConstraint("CK_StockMovements_Quantity", "[Quantity] <> 0");
                    table.ForeignKey(
                        name: "FK_StockMovements_FoodBanks_FoodBankId",
                        column: x => x.FoodBankId,
                        principalTable: "FoodBanks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockMovements_InventoryLots_InventoryLotId",
                        column: x => x.InventoryLotId,
                        principalTable: "InventoryLots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockMovements_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_FoodBankId_ClientMovementId",
                table: "StockMovements",
                columns: new[] { "FoodBankId", "ClientMovementId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_FoodBankId_Type_OccurredAt",
                table: "StockMovements",
                columns: new[] { "FoodBankId", "Type", "OccurredAt" })
                .Annotation("SqlServer:Include", new[] { "Quantity" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_InventoryLotId_OccurredAt",
                table: "StockMovements",
                columns: new[] { "InventoryLotId", "OccurredAt" })
                .Annotation("SqlServer:Include", new[] { "Quantity" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ProductId",
                table: "StockMovements",
                column: "ProductId");

            // 1. Opening Intake movement per existing lot, for its full received quantity.
            migrationBuilder.Sql($"""
                INSERT INTO [StockMovements] ([Id], [FoodBankId], [InventoryLotId], [ProductId], [Type], [Quantity], [Actor], [OccurredAt], [ClientMovementId], [SourceId], [Reason])
                SELECT NEWID(), l.[FoodBankId], l.[Id], l.[ProductId], N'Intake',
                       CAST(ROUND(l.[InitialQuantity] * {string.Format(null, Factor, "l")}, 0) AS bigint),
                       i.[ReceivedBy], l.[ReceivedAt], NEWID(), l.[DonationIntakeId], N'Opening balance (migration InventoryLedger)'
                FROM [InventoryLots] l
                JOIN [DonationIntakes] i ON i.[Id] = l.[DonationIntakeId]
                WHERE ROUND(l.[InitialQuantity] * {string.Format(null, Factor, "l")}, 0) > 0;
                """);

            // 2. One Allocation movement (negative) per existing distribution line.
            migrationBuilder.Sql($"""
                INSERT INTO [StockMovements] ([Id], [FoodBankId], [InventoryLotId], [ProductId], [Type], [Quantity], [Actor], [OccurredAt], [ClientMovementId], [SourceId], [Reason])
                SELECT NEWID(), a.[FoodBankId], a.[InventoryLotId], a.[ProductId], N'Allocation',
                       -CAST(ROUND(a.[Quantity] * {string.Format(null, Factor, "a")}, 0) AS bigint),
                       d.[CreatedBy], d.[CreatedAt], NEWID(), d.[Id], NULL
                FROM [DistributionAllocations] a
                JOIN [Distributions] d ON d.[Id] = a.[DistributionId]
                WHERE ROUND(a.[Quantity] * {string.Format(null, Factor, "a")}, 0) > 0;
                """);

            // 3. If the old mutable column disagrees with the ledger (it should not), record the difference
            //    as an Adjustment so the ledger matches what the warehouse believed it had.
            migrationBuilder.Sql($"""
                INSERT INTO [StockMovements] ([Id], [FoodBankId], [InventoryLotId], [ProductId], [Type], [Quantity], [Actor], [OccurredAt], [ClientMovementId], [SourceId], [Reason])
                SELECT NEWID(), x.[FoodBankId], x.[Id], x.[ProductId], N'Adjustment', x.[Diff], N'migration', SYSDATETIMEOFFSET(), NEWID(), NULL,
                       N'Reconcile cached QuantityOnHand with the ledger (migration InventoryLedger)'
                FROM (
                    SELECT l.[FoodBankId], l.[Id], l.[ProductId],
                           CAST(ROUND(l.[QuantityOnHand] * {string.Format(null, Factor, "l")}, 0) AS bigint)
                             - ISNULL((SELECT SUM(m.[Quantity]) FROM [StockMovements] m WHERE m.[InventoryLotId] = l.[Id]), 0) AS [Diff]
                    FROM [InventoryLots] l
                ) x
                WHERE x.[Diff] <> 0;
                """);

            // 4. From now on QuantityOnHand is exactly the ledger balance, expressed in the lot's unit.
            migrationBuilder.Sql($"""
                UPDATE l
                SET l.[QuantityOnHand] = CAST(ISNULL((SELECT SUM(m.[Quantity]) FROM [StockMovements] m WHERE m.[InventoryLotId] = l.[Id]), 0) AS decimal(18,3))
                                         / {string.Format(null, Factor, "l")}
                FROM [InventoryLots] l;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // QuantityOnHand already holds the ledger balance, so the movements can be dropped. A negative
            // balance cannot be represented by the old model: clamp it to 0 before restoring the constraint.
            migrationBuilder.Sql("UPDATE [InventoryLots] SET [QuantityOnHand] = 0 WHERE [QuantityOnHand] < 0;");
            migrationBuilder.Sql("UPDATE [InventoryLots] SET [QuantityOnHand] = [InitialQuantity] WHERE [QuantityOnHand] > [InitialQuantity];");

            migrationBuilder.DropTable(
                name: "StockMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryLots_Quantities",
                table: "InventoryLots");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryLots_Quantities",
                table: "InventoryLots",
                sql: "[InitialQuantity] > 0 AND [QuantityOnHand] >= 0 AND [QuantityOnHand] <= [InitialQuantity]");
        }
    }
}
