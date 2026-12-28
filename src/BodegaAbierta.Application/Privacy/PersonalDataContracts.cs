using BodegaAbierta.Domain.Beneficiaries;
using BodegaAbierta.Domain.Distributions;
using BodegaAbierta.Domain.Donors;

namespace BodegaAbierta.Application.Privacy;

/// <summary>Everything the food bank holds about one donor (access right, ARCO).</summary>
/// <param name="Donations">Newest first. Notes are free text, so they may mention the person.</param>
public sealed record DonorPersonalDataResponse(
    Guid DonorId,
    DateTimeOffset GeneratedAt,
    string Name,
    DonorType Type,
    string? Email,
    string? Phone,
    bool IsActive,
    IReadOnlyList<DonationRecord> Donations);

public sealed record DonationRecord(Guid DonationIntakeId, DateTimeOffset ReceivedAt, string? Notes);

/// <summary>Everything the food bank holds about one beneficiary (access right, ARCO).</summary>
/// <param name="Distributions">Newest first.</param>
public sealed record BeneficiaryPersonalDataResponse(
    Guid BeneficiaryId,
    DateTimeOffset GeneratedAt,
    string Name,
    BeneficiaryType Type,
    string? Phone,
    bool IsActive,
    IReadOnlyList<DistributionRecord> Distributions);

public sealed record DistributionRecord(Guid DistributionId, DateTimeOffset ScheduledFor, DistributionStatus Status);
