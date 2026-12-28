using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Common;
using BodegaAbierta.Application.Rules;
using BodegaAbierta.Domain.Distributions;
using BodegaAbierta.Domain.Products;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.Application.Distributions;

public sealed record CreateDistributionRequest(Guid BeneficiaryId, Guid PickupSlotId, IReadOnlyList<DistributionLineRequest> Lines);

public sealed record DistributionAllocationResponse(Guid InventoryLotId, Guid ProductId, UnitOfMeasure Unit, decimal Quantity);

/// <param name="Warnings">Non-blocking findings at creation time (e.g. ExpiryAlert); empty on GET.</param>
public sealed record DistributionResponse(
    Guid Id,
    Guid BeneficiaryId,
    Guid PickupSlotId,
    DateTimeOffset ScheduledFor,
    DistributionStatus Status,
    Guid? PolicySetId,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    IReadOnlyList<DistributionAllocationResponse> Allocations,
    IReadOnlyList<RuleViolation> Warnings);

/// <summary>Filters are optional; From is inclusive and To exclusive, both on the pickup time.</summary>
public sealed record ListDistributionsQuery(
    DistributionStatus? Status = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int Page = 1,
    int PageSize = Paging.DefaultPageSize);

public sealed record DistributionSummaryResponse(
    Guid Id,
    Guid BeneficiaryId,
    string BeneficiaryName,
    Guid PickupSlotId,
    DateTimeOffset ScheduledFor,
    DistributionStatus Status,
    IReadOnlyList<DistributionAllocationResponse> Allocations);

internal sealed class DistributionLinesValidator : AbstractValidator<IReadOnlyList<DistributionLineRequest>>
{
    public const int MaxLines = 50;

    public DistributionLinesValidator()
    {
        RuleFor(lines => lines)
            .NotEmpty().WithMessage("At least one line is required.")
            .Must(lines => lines is null || lines.Count <= MaxLines).WithMessage($"At most {MaxLines} lines.")
            .Must(lines => lines is null || lines.Select(l => l.ProductId).Distinct().Count() == lines.Count)
            .WithMessage("Each product can appear in only one line.");

        RuleForEach(lines => lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0).PrecisionScale(18, 3, ignoreTrailingZeros: true);
        });
    }
}

internal sealed class CreateDistributionRequestValidator : AbstractValidator<CreateDistributionRequest>
{
    public CreateDistributionRequestValidator()
    {
        RuleFor(x => x.BeneficiaryId).NotEmpty();
        RuleFor(x => x.PickupSlotId).NotEmpty();
        RuleFor(x => x.Lines).NotNull().SetValidator(new DistributionLinesValidator()).OverridePropertyName("lines");
    }
}

public sealed class DistributionService(
    IBodegaDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    DistributionPlanner planner,
    PolicyGate policyGate,
    IValidator<CreateDistributionRequest> validator)
{
    /// <summary>
    /// Plan (FEFO) -&gt; evaluate against the Active policy -&gt; allocate lots and reserve the slot in one
    /// SaveChanges. Lots and slot are rowversion-protected: a concurrent request that touched them first
    /// makes this save fail instead of overselling stock or overbooking the slot.
    /// </summary>
    public async Task<DistributionResponse> CreateAsync(CreateDistributionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        tenant.RequireFoodBankId();
        var actor = currentUser.RequireUserId();
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var (proposal, feasibility) = await planner.PlanAsync(
            request.BeneficiaryId, request.PickupSlotId, request.Lines, now, track: true, cancellationToken);

        var evaluation = await policyGate.EvaluateAsync(EvaluationContext.For(proposal), feasibility, cancellationToken);
        evaluation.EnsureAllowed();

        var distribution = new Distribution(proposal.Beneficiary, proposal.Slot, evaluation.Policy?.Id, actor, now);
        foreach (var pick in proposal.Lines.SelectMany(l => l.Plan.Picks))
        {
            distribution.Allocate(pick.Lot, pick.Quantity);
        }

        db.Distributions.Add(distribution);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(
                "Another distribution took some of this stock or slot capacity at the same time. Please retry.", ex);
        }

        return ToResponse(distribution, evaluation.Warnings);
    }

    public async Task<DistributionResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        tenant.RequireFoodBankId();
        var distribution = await db.Distributions.AsNoTracking()
            .Include(d => d.Allocations)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken)
            ?? throw new NotFoundException("Distribution", id);

        return ToResponse(distribution, []);
    }

    /// <summary>Distributions by pickup time, soonest first, with the beneficiary's name.</summary>
    public async Task<PagedResult<DistributionSummaryResponse>> ListAsync(ListDistributionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        tenant.RequireFoodBankId();

        IQueryable<Distribution> distributions = db.Distributions.AsNoTracking().Include(d => d.Allocations);
        if (query.Status is { } status)
        {
            distributions = distributions.Where(d => d.Status == status);
        }

        if (query.From is { } from)
        {
            distributions = distributions.Where(d => d.ScheduledFor >= from);
        }

        if (query.To is { } to)
        {
            distributions = distributions.Where(d => d.ScheduledFor < to);
        }

        var page = await distributions
            .OrderBy(d => d.ScheduledFor).ThenBy(d => d.Id)
            .ToPagedResultAsync(query.Page, query.PageSize, d => d, cancellationToken);

        var beneficiaryIds = page.Items.Select(d => d.BeneficiaryId).Distinct().ToList();
        var names = await db.Beneficiaries.AsNoTracking()
            .Where(b => beneficiaryIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);

        var items = page.Items
            .Select(d => new DistributionSummaryResponse(
                d.Id, d.BeneficiaryId, names[d.BeneficiaryId], d.PickupSlotId, d.ScheduledFor, d.Status, ToAllocations(d)))
            .ToList();
        return new PagedResult<DistributionSummaryResponse>(items, page.Page, page.PageSize, page.TotalCount);
    }

    /// <summary>Scheduled -&gt; PickedUp. Idempotent.</summary>
    public async Task<DistributionResponse> ConfirmPickupAsync(Guid id, CancellationToken cancellationToken)
    {
        tenant.RequireFoodBankId();
        currentUser.RequireUserId();
        var distribution = await db.Distributions
            .Include(d => d.Allocations)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken)
            ?? throw new NotFoundException("Distribution", id);

        distribution.MarkPickedUp();
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("Someone else changed this distribution at the same time. Please retry.", ex);
        }

        return ToResponse(distribution, []);
    }

    private static List<DistributionAllocationResponse> ToAllocations(Distribution d)
        => d.Allocations.Select(a => new DistributionAllocationResponse(a.InventoryLotId, a.ProductId, a.Unit, a.Quantity)).ToList();

    private static DistributionResponse ToResponse(Distribution d, IReadOnlyList<RuleViolation> warnings)
        => new(
            d.Id,
            d.BeneficiaryId,
            d.PickupSlotId,
            d.ScheduledFor,
            d.Status,
            d.PolicySetId,
            d.CreatedBy,
            d.CreatedAt,
            ToAllocations(d),
            warnings);
}
