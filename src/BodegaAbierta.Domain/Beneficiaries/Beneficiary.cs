using BodegaAbierta.Domain.Common;

namespace BodegaAbierta.Domain.Beneficiaries;

public enum BeneficiaryType
{
    Household = 0,
    Organization = 1,
}

/// <summary>Who receives food: a household or an organization (shelter, community kitchen...).</summary>
public sealed class Beneficiary : VersionedEntity, ITenantOwned
{
    public const int NameMaxLength = 200;
    public const int PhoneMaxLength = 32;

    /// <summary>Name left on the row after <see cref="Anonymize"/>.</summary>
    public const string AnonymizedName = "Beneficiario anonimizado";

    private Beneficiary() { } // EF Core

    public Beneficiary(Guid foodBankId, string name, BeneficiaryType type, string? phone)
    {
        if (foodBankId == Guid.Empty)
        {
            throw new ArgumentException("A beneficiary must belong to a food bank.", nameof(foodBankId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        FoodBankId = foodBankId;
        Name = name.Trim();
        Type = type;
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        IsActive = true;
    }

    public Guid FoodBankId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public BeneficiaryType Type { get; private set; }

    public string? Phone { get; private set; }

    public bool IsActive { get; private set; }

    public void SetActive(bool isActive) => IsActive = isActive;

    /// <summary>
    /// Cancellation right (ARCO, LFPDPPP): removes everything that identifies the person and closes the record.
    /// The row stays, so past distributions still add up. Irreversible.
    /// </summary>
    public void Anonymize()
    {
        Name = AnonymizedName;
        Phone = null;
        IsActive = false;
    }
}
