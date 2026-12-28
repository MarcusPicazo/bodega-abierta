using BodegaAbierta.Domain.Common;

namespace BodegaAbierta.Domain.Identity;

/// <summary>What a user may do in their food bank. The names are the role claims in the access token.</summary>
public enum UserRole
{
    /// <summary>Bodeguero: receives donations, manages stock and hands out distributions.</summary>
    Warehouse = 0,

    /// <summary>Coordinador / gerente: everything a warehouse user does, plus approvals, users and the audit log.</summary>
    Coordinator = 1,

    /// <summary>Donante: reads the food bank's impact report.</summary>
    Donor = 2,
}

/// <summary>
/// A person who signs in to one food bank. The email and display name are personal data (LFPDPPP): they are
/// never written to logs or to the audit log (see AuditSaveChangesInterceptor).
/// </summary>
public sealed class UserAccount : Entity, ITenantOwned
{
    public const int EmailMaxLength = 256;
    public const int DisplayNameMaxLength = 200;
    public const int PasswordHashMaxLength = 500;

    /// <summary>Valid base64 but not a hash: verifying any password against it is false.</summary>
    private const string UnusablePasswordHash = "AA==";

    private UserAccount() { } // EF Core

    /// <param name="donorId">Only for the Donor role: whose donations this person sees in the donor portal.</param>
    public UserAccount(
        Guid foodBankId, string email, string displayName, UserRole role, DateTimeOffset createdAt, Guid? donorId = null)
    {
        if (foodBankId == Guid.Empty)
        {
            throw new ArgumentException("A user must belong to a food bank.", nameof(foodBankId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown role.");
        }

        if (donorId is not null && role != UserRole.Donor)
        {
            throw new DomainRuleException("user.donor_link_not_allowed", "Only users with the Donor role can be linked to a donor.");
        }

        FoodBankId = foodBankId;
        DonorId = donorId;
        Email = email.Trim();
        NormalizedEmail = NormalizeEmail(email);
        DisplayName = displayName.Trim();
        Role = role;
        IsActive = true;
        CreatedAt = createdAt;
    }

    public Guid FoodBankId { get; private set; }

    public string Email { get; private set; } = string.Empty;

    /// <summary>Upper-case, trimmed email used to sign in. Unique across all food banks.</summary>
    public string NormalizedEmail { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>Salted, slow hash produced by the API's password hasher. Never the password itself.</summary>
    public string PasswordHash { get; private set; } = string.Empty;

    public UserRole Role { get; private set; }

    /// <summary>The donor this person represents (Donor role only); null = sees only the food bank's totals.</summary>
    public Guid? DonorId { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? LastLoginAt { get; private set; }

    public static string NormalizeEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        return email.Trim().ToUpperInvariant();
    }

    public void SetPasswordHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        PasswordHash = passwordHash;
    }

    public void RecordLogin(DateTimeOffset at) => LastLoginAt = at;

    public void Deactivate() => IsActive = false;

    /// <summary>Removes the personal data and closes the account for good: nobody can sign in with it again.</summary>
    public void Anonymize()
    {
        Email = $"{Id:N}@anonimizado.invalid";
        NormalizedEmail = NormalizeEmail(Email);
        DisplayName = "Cuenta anonimizada";
        PasswordHash = UnusablePasswordHash;
        IsActive = false;
    }
}
