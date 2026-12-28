using BodegaAbierta.Application.Auth;
using BodegaAbierta.Application.Rules;
using BodegaAbierta.Domain.Beneficiaries;
using BodegaAbierta.Domain.Distributions;
using BodegaAbierta.Domain.Donors;
using BodegaAbierta.Domain.FoodBanks;
using BodegaAbierta.Domain.Identity;
using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Locations;
using BodegaAbierta.Domain.Policies;
using BodegaAbierta.Domain.Products;
using BodegaAbierta.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.Api.Operations;

/// <summary>
/// A food bank with fictional people and stock, for demonstrations and for the full-stack test in CI. It goes
/// through the domain like real captures do, so the ledger adds up. Dates are relative to the day it runs.
/// </summary>
internal static class DemoSeeder
{
    public const string FoodBankName = "Banco de Alimentos Demo";
    public const string PasswordSetting = "Demo:Password";

    private const int MinPasswordLength = 12;
    private static readonly TimeSpan Mexico = TimeSpan.FromHours(-6);

    public static async Task<int> RunAsync(IServiceProvider services, TextWriter output, CancellationToken cancellationToken)
    {
        var password = services.GetRequiredService<IConfiguration>()[PasswordSetting];
        if (password is null || password.Length < MinPasswordLength)
        {
            await output.WriteLineAsync($"Set Demo__Password (at least {MinPasswordLength} characters): it is the password of the demo accounts.");
            return 1;
        }

        var foodBank = new FoodBank(FoodBankName);
        await using var db = OperatorCommands.ForTenant(services, foodBank.Id);
        if (await db.FoodBanks.AnyAsync(f => f.Name == FoodBankName, cancellationToken))
        {
            await output.WriteLineAsync("The demo food bank already exists; nothing was changed.");
            return 0;
        }

        Fill(db, foodBank, services.GetRequiredService<IPasswordHasher>(), password, services.GetRequiredService<TimeProvider>().GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await output.WriteLineAsync("Demo food bank created. Accounts: bodega@, coordinacion@ and donante@example.org.");
        return 0;
    }

    private static void Fill(BodegaAbiertaDbContext db, FoodBank foodBank, IPasswordHasher hasher, string password, DateTimeOffset utcNow)
    {
        var now = utcNow.ToOffset(Mexico);
        var today = WeeklyWindow.LocalToday(utcNow);
        DateTimeOffset At(int day, int hour) => new(now.Date.AddDays(day).AddHours(hour), Mexico);

        db.FoodBanks.Add(foodBank);

        var dry = new StorageLocation(foodBank.Id, "A-01", "Anaquel seco", StorageType.Dry);
        var cold = new StorageLocation(foodBank.Id, "R-01", "Cámara fría", StorageType.Refrigerated);
        var frozen = new StorageLocation(foodBank.Id, "C-01", "Congelador", StorageType.Frozen);
        db.StorageLocations.AddRange(dry, cold, frozen);

        var bakery = new Donor(foodBank.Id, "Panadería La Espiga", DonorType.Business, null, null);
        var market = new Donor(foodBank.Id, "Mercado Las Flores", DonorType.Business, null, null);
        var farm = new Donor(foodBank.Id, "Huerta San Isidro", DonorType.NonProfit, null, null);
        db.Donors.AddRange(bakery, market, farm);

        Product NewProduct(string name, ProductCategory category, UnitOfMeasure unit, bool perishable)
        {
            var product = new Product(foodBank.Id, name, category, unit, perishable);
            db.Products.Add(product);
            return product;
        }

        var beans = NewProduct("Frijol negro", ProductCategory.Grains, UnitOfMeasure.Kilogram, false);
        var rice = NewProduct("Arroz", ProductCategory.Grains, UnitOfMeasure.Kilogram, false);
        var milk = NewProduct("Leche entera 1 L", ProductCategory.Dairy, UnitOfMeasure.Unit, true);
        var tomato = NewProduct("Jitomate saladet", ProductCategory.FruitsAndVegetables, UnitOfMeasure.Kilogram, true);
        var bread = NewProduct("Pan de caja", ProductCategory.Bakery, UnitOfMeasure.Unit, true);
        var tuna = NewProduct("Atún en lata", ProductCategory.Canned, UnitOfMeasure.Unit, true);

        InventoryLot Receive(Donor donor, int daysAgo, Product product, StorageLocation location, decimal quantity, int? expiresIn)
        {
            var intake = new DonationIntake(donor, "Bodega demo", At(-daysAgo, 9), null);
            var lot = intake.AddLot(product, location.Id, quantity, expiresIn is { } days ? today.AddDays(days) : null);
            db.DonationIntakes.Add(intake);
            return lot;
        }

        var beansLot = Receive(farm, 12, beans, dry, 180m, null);
        var riceLot = Receive(farm, 9, rice, dry, 95.25m, null);
        Receive(market, 2, milk, cold, 72m, 4);
        var tomatoLot = Receive(market, 3, tomato, cold, 38.5m, 0);
        Receive(bakery, 1, bread, dry, 46m, 1);
        Receive(bakery, 6, bread, dry, 30m, -1);
        Receive(market, 20, tuna, dry, 240m, 410);

        tomatoLot.RecordFromDevice(
            StockMovementType.Waste, -3_500, "demo", At(-1, 13), Guid.CreateVersion7(), null, "Se echó a perder");

        var kitchen = new Beneficiary(foodBank.Id, "Comedor El Buen Día", BeneficiaryType.Organization, null);
        var family = new Beneficiary(foodBank.Id, "Familia López", BeneficiaryType.Household, null);
        db.Beneficiaries.AddRange(kitchen, family);

        var slot = new PickupSlot(foodBank.Id, At(1, 10), At(1, 12), 10);
        db.PickupSlots.Add(slot);

        var forKitchen = new Distribution(kitchen, slot, null, "demo", now);
        forKitchen.Allocate(beansLot, 20m);
        forKitchen.Allocate(riceLot, 15m);
        db.Distributions.Add(forKitchen);

        // Approved by somebody other than who submitted it, as the rules require.
        var policy = new PolicySet(foodBank.Id, 1, "Reglas de ejemplo", "demo", At(-30, 9));
        policy.Edit(
            "Reglas de ejemplo",
            [
                new RuleDefinition(RuleType.FefoAllocation, "{}"),
                new RuleDefinition(RuleType.ExpiryAlert, """{"daysBeforeExpiry":7}"""),
                new RuleDefinition(RuleType.BeneficiaryLimit, """{"maxKg":60,"periodDays":14}"""),
            ],
            At(-30, 9));
        policy.Submit("demo", At(-30, 9));
        policy.Approve("demo-coordinacion", At(-30, 10));
        db.PolicySets.Add(policy);

        void AddUser(string email, string name, UserRole role, Guid? donorId = null)
        {
            var user = new UserAccount(foodBank.Id, email, name, role, now, donorId);
            user.SetPasswordHash(hasher.Hash(password));
            db.UserAccounts.Add(user);
        }

        AddUser("bodega@example.org", "Bodega Demo", UserRole.Warehouse);
        AddUser("coordinacion@example.org", "Coordinación Demo", UserRole.Coordinator);
        AddUser("donante@example.org", "Donante Demo", UserRole.Donor, farm.Id);
    }
}
