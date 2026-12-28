using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Common;
using BodegaAbierta.Application.Reports;
using BodegaAbierta.Application.Rules;
using BodegaAbierta.Domain.Common;
using BodegaAbierta.Domain.Products;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BodegaAbierta.Application.DonorPortal;

public sealed record DonatedLineResponse(string ProductName, decimal Quantity, UnitOfMeasure Unit);

public sealed record DonationSummaryResponse(Guid Id, DateTimeOffset ReceivedAt, IReadOnlyList<DonatedLineResponse> Lines);

/// <summary>
/// What one donor gave between two local dates (both inclusive). Rations and CO₂e are estimates over the
/// kilograms donated, with the factors used. This is information, not a receipt of any kind.
/// </summary>
public sealed record DonorPortalResponse(
    string DonorName,
    DateOnly From,
    DateOnly To,
    decimal KilogramsDonated,
    long UnitsDonated,
    long RationsEquivalent,
    decimal Co2eAvoidedKg,
    ImpactFactorsResponse Factors,
    IReadOnlyList<DonationSummaryResponse> Donations);

/// <summary>The signed-in donor's own history. The donor always comes from the user's account, never from the request.</summary>
public sealed class DonorPortalService(
    IBodegaDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IValidator<ImpactReportQuery> validator,
    IOptions<ImpactReportOptions> options)
{
    public async Task<DonorPortalResponse> GetAsync(ImpactReportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        tenant.RequireFoodBankId();
        var userId = currentUser.RequireRole(Roles.Donor);
        await validator.ValidateAndThrowAsync(query, cancellationToken);

        var donorId = Guid.TryParse(userId, out var accountId)
            ? await db.UserAccounts.AsNoTracking().Where(u => u.Id == accountId).Select(u => u.DonorId).FirstOrDefaultAsync(cancellationToken)
            : null;
        if (donorId is null)
        {
            throw new DomainRuleException(
                "donor_portal.not_linked", "This account is not linked to a donor yet; ask the food bank to link it.");
        }

        var donor = await db.Donors.AsNoTracking().FirstOrDefaultAsync(d => d.Id == donorId, cancellationToken)
            ?? throw new NotFoundException("Donor", donorId.Value);

        var (start, endExclusive) = ImpactReportService.ToInstants(query.From!.Value, query.To!.Value, WeeklyWindow.DefaultTimeZoneId);
        var intakes = await db.DonationIntakes.AsNoTracking()
            .Include(i => i.Lots)
            .Where(i => i.DonorId == donorId && i.ReceivedAt >= start && i.ReceivedAt < endExclusive)
            .OrderByDescending(i => i.ReceivedAt).ThenByDescending(i => i.Id)
            .ToListAsync(cancellationToken);

        var lots = intakes.SelectMany(i => i.Lots).ToList();
        var productIds = lots.Select(l => l.ProductId).Distinct().ToList();
        var names = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var kilograms = lots.Where(l => l.Unit == UnitOfMeasure.Kilogram).Sum(l => l.InitialQuantity);
        var units = (long)lots.Where(l => l.Unit == UnitOfMeasure.Unit).Sum(l => l.InitialQuantity);
        var factors = options.Value;

        return new DonorPortalResponse(
            donor.Name,
            query.From.Value,
            query.To.Value,
            kilograms,
            units,
            (long)decimal.Floor(kilograms / factors.KilogramsPerRation),
            Math.Round(kilograms * factors.Co2eKgPerKgFood, 1, MidpointRounding.AwayFromZero),
            new ImpactFactorsResponse(factors.KilogramsPerRation, factors.Co2eKgPerKgFood),
            intakes.Select(i => new DonationSummaryResponse(
                i.Id,
                i.ReceivedAt,
                i.Lots.Select(l => new DonatedLineResponse(names[l.ProductId], l.InitialQuantity, l.Unit)).ToList())).ToList());
    }
}
