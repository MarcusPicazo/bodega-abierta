using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Common;
using BodegaAbierta.Domain.FoodBanks;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.Application.FoodBanks;

public sealed record FoodBankResponse(Guid Id, string Name);

public sealed class FoodBankService(IBodegaDbContext db, ITenantContext tenant)
{
    /// <summary>The food bank of the current request (FoodBank is the tenant itself, so it has no query filter).</summary>
    public async Task<FoodBankResponse> GetCurrentAsync(CancellationToken cancellationToken)
    {
        var id = tenant.RequireFoodBankId();
        return await db.FoodBanks.AsNoTracking()
            .Where(f => f.Id == id)
            .Select(f => new FoodBankResponse(f.Id, f.Name))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(nameof(FoodBank), id);
    }
}
