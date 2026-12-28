using System.Text.Json;
using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Domain.FoodBanks;
using BodegaAbierta.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.Api.Operations;

/// <summary>
/// Chores for whoever operates the system, run with the same build that serves the API
/// (<c>dotnet BodegaAbierta.Api.dll migrate</c>). They are not endpoints, so nobody can reach them from
/// outside. See docs/runbook.md.
/// </summary>
internal static class OperatorCommands
{
    public const string Migrate = "migrate";
    public const string CreateFoodBank = "create-food-bank";
    public const string SeedDemo = "seed-demo";

    /// <summary>Runs the command named by the first argument. Null = there is none, so start the web server.</summary>
    public static async Task<int?> TryRunAsync(IServiceProvider services, string[] args, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length == 0 || args[0] is not (Migrate or CreateFoodBank or SeedDemo))
        {
            return null;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BodegaAbiertaDbContext>();

        switch (args[0])
        {
            case Migrate:
                var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
                await db.Database.MigrateAsync(cancellationToken);
                await output.WriteLineAsync(pending.Count == 0
                    ? "The database is already up to date."
                    : $"Applied {pending.Count} migration(s): {string.Join(", ", pending)}");
                return 0;

            case CreateFoodBank:
                if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]) || args[1].Trim().Length > FoodBank.NameMaxLength)
                {
                    await output.WriteLineAsync($"Usage: {CreateFoodBank} \"<name, at most {FoodBank.NameMaxLength} characters>\"");
                    return 1;
                }

                var foodBank = new FoodBank(args[1]);
                await using (var tenantDb = ForTenant(scope.ServiceProvider, foodBank.Id))
                {
                    tenantDb.FoodBanks.Add(foodBank);
                    await tenantDb.SaveChangesAsync(cancellationToken);
                }

                await output.WriteLineAsync(JsonSerializer.Serialize(new { foodBank.Id, foodBank.Name }));
                return 0;

            default:
                return await DemoSeeder.RunAsync(scope.ServiceProvider, output, cancellationToken);
        }
    }

    /// <summary>A context that belongs to one food bank, as a request would: there is no HTTP request here.</summary>
    internal static BodegaAbiertaDbContext ForTenant(IServiceProvider services, Guid foodBankId)
        => new(services.GetRequiredService<DbContextOptions<BodegaAbiertaDbContext>>(), new FixedTenant(foodBankId));

    private sealed record FixedTenant(Guid? FoodBankId) : ITenantContext;
}
