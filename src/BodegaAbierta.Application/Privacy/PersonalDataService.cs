using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Common;
using BodegaAbierta.Application.Donors;
using BodegaAbierta.Application.Beneficiaries;
using BodegaAbierta.Domain.Beneficiaries;
using BodegaAbierta.Domain.Common;
using BodegaAbierta.Domain.Distributions;
using BodegaAbierta.Domain.Donors;
using BodegaAbierta.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.Application.Privacy;

/// <summary>
/// ARCO rights (access, rectification, cancellation, opposition) under Mexico's LFPDPPP, for donors and
/// beneficiaries. Access = export; cancellation = anonymize. Rectification is the normal update endpoint.
/// Coordinators only. See docs/privacidad.md.
/// </summary>
public sealed class PersonalDataService(
    IBodegaDbContext db, ITenantContext tenant, ICurrentUser currentUser, TimeProvider timeProvider)
{
    /// <summary>Replaces audit snapshots of an anonymized person. Who changed what row and when is kept.</summary>
    public const string RedactedSnapshot = """{"Redacted":"arco"}""";

    public async Task<DonorPersonalDataResponse> ExportDonorAsync(Guid id, CancellationToken cancellationToken)
    {
        RequireCoordinator();
        var donor = await db.Donors.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken)
            ?? throw new NotFoundException("Donor", id);

        var donations = await db.DonationIntakes.AsNoTracking()
            .Where(i => i.DonorId == id)
            .OrderByDescending(i => i.ReceivedAt).ThenByDescending(i => i.Id)
            .Select(i => new DonationRecord(i.Id, i.ReceivedAt, i.Notes))
            .ToListAsync(cancellationToken);

        return new DonorPersonalDataResponse(
            donor.Id, timeProvider.GetUtcNow(), donor.Name, donor.Type, donor.Email, donor.Phone, donor.IsActive, donations);
    }

    public async Task<BeneficiaryPersonalDataResponse> ExportBeneficiaryAsync(Guid id, CancellationToken cancellationToken)
    {
        RequireCoordinator();
        var beneficiary = await db.Beneficiaries.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, cancellationToken)
            ?? throw new NotFoundException("Beneficiary", id);

        var distributions = await db.Distributions.AsNoTracking()
            .Where(d => d.BeneficiaryId == id)
            .OrderByDescending(d => d.ScheduledFor).ThenByDescending(d => d.Id)
            .Select(d => new DistributionRecord(d.Id, d.ScheduledFor, d.Status))
            .ToListAsync(cancellationToken);

        return new BeneficiaryPersonalDataResponse(
            beneficiary.Id,
            timeProvider.GetUtcNow(),
            beneficiary.Name,
            beneficiary.Type,
            beneficiary.Phone,
            beneficiary.IsActive,
            distributions);
    }

    /// <summary>
    /// Removes the donor's name, contact data and the notes of their donations, and redacts the audit
    /// snapshots that still held them. One transaction: there is no moment with half of the data removed.
    /// </summary>
    public async Task<DonorResponse> AnonymizeDonorAsync(Guid id, byte[] expectedVersion, CancellationToken cancellationToken)
    {
        RequireCoordinator();
        DonorResponse? response = null;

        await db.ExecuteInTransactionAsync(async ct =>
        {
            db.ClearTracking(); // the execution strategy may run this block again after a transient failure
            var donor = await db.Donors.FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundException("Donor", id);

            db.SetExpectedRowVersion(donor, expectedVersion);
            donor.Anonymize();

            // Their portal accounts hold an email and a name too. Closing them also ends their sessions: a
            // refresh token of an inactive user is refused.
            var accounts = await db.UserAccounts.Where(u => u.DonorId == id).ToListAsync(ct);
            foreach (var account in accounts)
            {
                account.Anonymize();
            }

            await db.SaveChangesAsync(ct); // DbUpdateConcurrencyException -> 412

            var annotated = await db.DonationIntakes
                .Where(i => i.DonorId == id && i.Notes != null)
                .Select(i => i.Id)
                .ToListAsync(ct);

            // Set-based on purpose: going through the change tracker would copy the old notes into a new audit row.
            await db.DonationIntakes
                .Where(i => annotated.Contains(i.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Notes, (string?)null), ct);

            await RedactAuditAsync(nameof(DonationIntake), annotated, ct);

            // After SaveChanges, so it also covers the row this very change wrote (its "before" has the name).
            await RedactAuditAsync(nameof(Donor), [id], ct);
            response = donor.ToResponse();
        }, cancellationToken);

        return response!;
    }

    /// <summary>
    /// Same for a beneficiary. Food already scheduled for them must be handed out first: the warehouse still
    /// needs to know who is coming.
    /// </summary>
    public async Task<BeneficiaryResponse> AnonymizeBeneficiaryAsync(
        Guid id, byte[] expectedVersion, CancellationToken cancellationToken)
    {
        RequireCoordinator();
        if (!await db.Beneficiaries.AnyAsync(b => b.Id == id, cancellationToken))
        {
            throw new NotFoundException("Beneficiary", id);
        }

        var now = timeProvider.GetUtcNow();
        var hasPending = await db.Distributions.AnyAsync(
            d => d.BeneficiaryId == id && d.Status == DistributionStatus.Scheduled && d.ScheduledFor >= now, cancellationToken);
        if (hasPending)
        {
            throw new DomainRuleException(
                "privacy.pending_distribution", "This beneficiary still has a scheduled pickup; anonymize them after it.");
        }

        BeneficiaryResponse? response = null;
        await db.ExecuteInTransactionAsync(async ct =>
        {
            db.ClearTracking();
            var beneficiary = await db.Beneficiaries.FirstAsync(b => b.Id == id, ct);
            db.SetExpectedRowVersion(beneficiary, expectedVersion);
            beneficiary.Anonymize();
            await db.SaveChangesAsync(ct);
            await RedactAuditAsync(nameof(Beneficiary), [id], ct);
            response = BeneficiaryService.ToResponse(beneficiary);
        }, cancellationToken);

        return response!;
    }

    private async Task RedactAuditAsync(string entityType, List<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return;
        }

        var keys = ids.Select(i => i.ToString()).ToList();
        await db.AuditEntries
            .Where(e => e.EntityType == entityType && keys.Contains(e.EntityId))
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(e => e.BeforeJson, e => e.BeforeJson == null ? null : RedactedSnapshot)
                    .SetProperty(e => e.AfterJson, e => e.AfterJson == null ? null : RedactedSnapshot),
                cancellationToken);
    }

    private void RequireCoordinator()
    {
        tenant.RequireFoodBankId();
        currentUser.RequireRole(Roles.Coordinator); // the controller checks too; defense in depth
    }
}
