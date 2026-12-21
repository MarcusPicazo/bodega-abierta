using BodegaAbierta.Domain.Identity;
using Microsoft.AspNetCore.Identity;

namespace BodegaAbierta.Api.Auth;

/// <summary>
/// ASP.NET Core Identity's PasswordHasher (PBKDF2 with a per-password salt, versioned format) without the rest
/// of Identity: the project only needs hashing, so it keeps its own small user table.
/// </summary>
internal sealed class AspNetPasswordHasher : Application.Auth.IPasswordHasher
{
    private static readonly UserAccount HashUser = null!; // PasswordHasher<T> does not use the user instance.

    private readonly PasswordHasher<UserAccount> _hasher = new();

    public string Hash(string password) => _hasher.HashPassword(HashUser, password);

    public bool Verify(string passwordHash, string password)
        => !string.IsNullOrEmpty(passwordHash)
            && _hasher.VerifyHashedPassword(HashUser, passwordHash, password) is not PasswordVerificationResult.Failed;
}
