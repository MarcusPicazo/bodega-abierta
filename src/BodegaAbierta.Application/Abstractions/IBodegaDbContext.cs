using BodegaAbierta.Domain.Auditing;
using BodegaAbierta.Domain.Beneficiaries;
using BodegaAbierta.Domain.Distributions;
using BodegaAbierta.Domain.Common;
using BodegaAbierta.Domain.Policies;
using BodegaAbierta.Domain.Donors;
using BodegaAbierta.Domain.FoodBanks;
using BodegaAbierta.Domain.Identity;
using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Locations;
using BodegaAbierta.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.Application.Abstractions;

/// <summary>
/// What the use cases need from persistence. Every tenant-owned DbSet is already filtered by the
/// current food bank (global query filter), so services never write <c>Where(x =&gt; x.FoodBankId == ...)</c>.
/// </summary>
public interface IBodegaDbContext
{
    /// <summary>
    /// Name of the tenant query filter. Bypass it only with <c>IgnoreQueryFilters([TenantQueryFilterName])</c>
    /// and a comment explaining why (CLAUDE.md).
    /// </summary>
    const string TenantQueryFilterName = "Tenant";

    DbSet<FoodBank> FoodBanks { get; }

    DbSet<StorageLocation> StorageLocations { get; }

    DbSet<Donor> Donors { get; }

    DbSet<Product> Products { get; }

    DbSet<DonationIntake> DonationIntakes { get; }

    DbSet<InventoryLot> InventoryLots { get; }

    /// <summary>The append-only inventory ledger (ADR 0002). Only ever inserted into.</summary>
    DbSet<StockMovement> StockMovements { get; }

    DbSet<PolicySet> PolicySets { get; }

    DbSet<Beneficiary> Beneficiaries { get; }

    DbSet<PickupSlot> PickupSlots { get; }

    DbSet<Distribution> Distributions { get; }

    DbSet<AuditEntry> AuditEntries { get; }

    /// <summary>People who sign in (one food bank each). Not copied into the audit log.</summary>
    DbSet<UserAccount> UserAccounts { get; }

    /// <summary>Hashed, rotating refresh tokens. Not copied into the audit log.</summary>
    DbSet<RefreshToken> RefreshTokens { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="work"/> (which may call SaveChangesAsync several times) inside one database
    /// transaction, wrapped in EF Core's execution strategy so it plays well with retry-on-failure.
    /// </summary>
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken);

    /// <summary>
    /// Forgets every loaded entity, so a unit of work that is run again (a retry) reads fresh rows instead of
    /// reusing instances whose changes were already "accepted" by a transaction that did not commit.
    /// </summary>
    void ClearTracking();

    /// <summary>
    /// Tells EF Core which version the client last saw. The UPDATE then includes
    /// <c>WHERE RowVersion = @expected</c>; if someone else saved first, 0 rows match and
    /// <see cref="DbUpdateConcurrencyException"/> is thrown.
    /// </summary>
    void SetExpectedRowVersion<TEntity>(TEntity entity, byte[] expectedRowVersion)
        where TEntity : class, IVersioned;
}
