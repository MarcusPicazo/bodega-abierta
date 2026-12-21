using BodegaAbierta.Domain.FoodBanks;
using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BodegaAbierta.Infrastructure.Persistence.Configurations;

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("StockMovements", t => t.HasCheckConstraint("CK_StockMovements_Quantity", "[Quantity] <> 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Actor).HasMaxLength(StockMovement.ActorMaxLength).IsRequired();
        builder.Property(x => x.Reason).HasMaxLength(StockMovement.ReasonMaxLength);

        builder.HasOne<FoodBank>().WithMany().HasForeignKey(x => x.FoodBankId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);

        // Offline sync: re-sending a movement must not create a second row.
        builder.HasIndex(x => new { x.FoodBankId, x.ClientMovementId }).IsUnique();

        // A lot's history / balance: SUM(Quantity) WHERE InventoryLotId = @id.
        builder.HasIndex(x => new { x.InventoryLotId, x.OccurredAt }).IncludeProperties(x => x.Quantity);

        // Impact report (Phase 6): "kg received / distributed / wasted between two dates". Covering: the
        // report reads Quantity and joins on InventoryLotId, so neither needs a lookup into the table
        // (see docs/query-tuning.md).
        builder.HasIndex(x => new { x.FoodBankId, x.Type, x.OccurredAt })
            .IncludeProperties(x => new { x.Quantity, x.InventoryLotId });
    }
}
