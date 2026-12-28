using System.Security.Cryptography;
using System.Text;
using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Common;
using BodegaAbierta.Domain.Common;
using BodegaAbierta.Domain.FoodBanks;
using BodegaAbierta.Domain.Identity;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BodegaAbierta.Application.Auth;

/// <summary>Users of the current food bank, managed by its Coordinators.</summary>
public sealed class UserService(
    IBodegaDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IPasswordHasher passwordHasher,
    TimeProvider timeProvider,
    IOptions<AuthOptions> options,
    IValidator<CreateUserRequest> createValidator,
    IValidator<BootstrapCoordinatorRequest> bootstrapValidator)
{
    public async Task<UserResponse> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var foodBankId = tenant.RequireFoodBankId();
        currentUser.RequireRole(Roles.Coordinator); // the controller checks too; defense in depth
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);

        // The tenant filter makes a donor of another food bank "not found".
        if (request.DonorId is { } donorId && !await db.Donors.AnyAsync(d => d.Id == donorId, cancellationToken))
        {
            throw new ValidationException([new ValidationFailure("donorId", $"Donor '{donorId}' was not found.")]);
        }

        // The food bank always comes from the caller's tenant, never from the request body. A duplicate email
        // (in any food bank) hits the unique index and becomes 409.
        var user = new UserAccount(foodBankId, request.Email, request.DisplayName, request.Role, timeProvider.GetUtcNow(), request.DonorId);
        user.SetPasswordHash(passwordHasher.Hash(request.Password));
        db.UserAccounts.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        return user.ToResponse();
    }

    public async Task<IReadOnlyList<UserResponse>> ListAsync(CancellationToken cancellationToken)
    {
        tenant.RequireFoodBankId();
        currentUser.RequireRole(Roles.Coordinator);

        var users = await db.UserAccounts.AsNoTracking()
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .ToListAsync(cancellationToken);
        return users.Select(u => u.ToResponse()).ToList();
    }

    /// <summary>
    /// Creates the first Coordinator of a food bank. Allowed only with the configured one-time bootstrap token
    /// and only while that food bank has no users at all.
    /// </summary>
    public async Task<UserResponse> BootstrapCoordinatorAsync(
        BootstrapCoordinatorRequest request, string? bootstrapToken, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsValidBootstrapToken(bootstrapToken))
        {
            throw new ForbiddenException("Bootstrapping is disabled or the bootstrap token is wrong.");
        }

        await bootstrapValidator.ValidateAndThrowAsync(request, cancellationToken);

        if (!await db.FoodBanks.AnyAsync(f => f.Id == request.FoodBankId, cancellationToken))
        {
            throw new NotFoundException(nameof(FoodBank), request.FoodBankId);
        }

        // Tenant filter bypassed on purpose: there is no signed-in user (and so no tenant) yet; this only asks
        // whether the target food bank already has users.
        var hasUsers = await db.UserAccounts.IgnoreQueryFilters([IBodegaDbContext.TenantQueryFilterName])
            .AnyAsync(u => u.FoodBankId == request.FoodBankId, cancellationToken);
        if (hasUsers)
        {
            throw new DomainRuleException(
                "auth.bootstrap_not_allowed", "This food bank already has users; a Coordinator must create new ones.");
        }

        var user = new UserAccount(
            request.FoodBankId, request.Email, request.DisplayName, UserRole.Coordinator, timeProvider.GetUtcNow());
        user.SetPasswordHash(passwordHasher.Hash(request.Password));
        db.UserAccounts.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        return user.ToResponse();
    }

    private bool IsValidBootstrapToken(string? provided)
    {
        var expected = options.Value.BootstrapToken;
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrEmpty(provided))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided));
    }
}
