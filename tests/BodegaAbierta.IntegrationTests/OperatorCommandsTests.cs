using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BodegaAbierta.Api.Operations;
using BodegaAbierta.Application.Auth;
using BodegaAbierta.Application.Common;
using BodegaAbierta.Application.DonorPortal;
using BodegaAbierta.Application.Inventory;
using BodegaAbierta.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BodegaAbierta.IntegrationTests;

/// <summary>The commands an operator runs from the server's shell (docs/runbook.md).</summary>
public sealed class OperatorCommandsTests(SqlServerFixture sql) : JwtTestBase(sql)
{
    private static async Task<(int? ExitCode, string Output)> RunAsync(IServiceProvider services, params string[] args)
    {
        await using var output = new StringWriter();
        var exitCode = await OperatorCommands.TryRunAsync(services, args, output, Ct);
        return (exitCode, output.ToString());
    }

    [Fact]
    public async Task Without_a_known_command_the_server_starts_normally()
    {
        (await RunAsync(Factory.Services)).ExitCode.Should().BeNull();
        (await RunAsync(Factory.Services, "--urls=http://localhost:1")).ExitCode.Should().BeNull();
    }

    [Fact]
    public async Task Migrate_can_be_run_again_on_an_up_to_date_database()
    {
        var (exitCode, output) = await RunAsync(Factory.Services, OperatorCommands.Migrate);

        exitCode.Should().Be(0);
        output.Should().Contain("already up to date");
    }

    [Fact]
    public async Task A_new_food_bank_can_bootstrap_its_first_coordinator()
    {
        var name = $"Banco nuevo {Guid.NewGuid():N}";

        var (exitCode, output) = await RunAsync(Factory.Services, OperatorCommands.CreateFoodBank, name);

        exitCode.Should().Be(0);
        var id = JsonDocument.Parse(output).RootElement.GetProperty("Id").GetGuid();
        var email = NewEmail("coordinadora");
        await BootstrapAsync(new TestTenant(id, Guid.Empty, Factory.CreateClient()), email);
        (await TokensAsync(email)).User.FoodBankId.Should().Be(id);
    }

    [Fact]
    public async Task Creating_a_food_bank_needs_a_name()
        => (await RunAsync(Factory.Services, OperatorCommands.CreateFoodBank)).ExitCode.Should().Be(1);

    [Fact]
    public async Task The_demo_needs_a_password_and_is_created_only_once()
    {
        (await RunAsync(Factory.Services, OperatorCommands.SeedDemo)).ExitCode.Should().Be(1);

        await using var configured = Factory.WithWebHostBuilder(b => b.UseSetting(DemoSeeder.PasswordSetting, Password));
        (await RunAsync(configured.Services, OperatorCommands.SeedDemo)).ExitCode.Should().Be(0);
        var second = await RunAsync(configured.Services, OperatorCommands.SeedDemo);
        second.ExitCode.Should().Be(0);
        second.Output.Should().Contain("already exists");

        await using (var db = Sql.CreateDbContext(foodBankId: null))
        {
            (await db.FoodBanks.CountAsync(f => f.Name == DemoSeeder.FoodBankName, Ct)).Should().Be(1);
        }

        // Every lot's cached quantity agrees with its ledger.
        using var staff = BearerClient(await TokensAsync("bodega@example.org"));
        var lots = await staff.GetFromJsonAsync<PagedResult<InventoryLotResponse>>("/api/v1/inventory-lots", Json, Ct);
        lots!.TotalCount.Should().Be(7);
        foreach (var lot in lots.Items)
        {
            var ledger = await staff.GetFromJsonAsync<InventoryLotLedgerResponse>($"/api/v1/inventory-lots/{lot.Id}/movements", Json, Ct);
            ledger!.IsConsistent.Should().BeTrue();
        }

        using var donor = BearerClient(await TokensAsync("donante@example.org"));
        var period = $"from={DateTime.UtcNow.AddDays(-30):yyyy-MM-dd}&to={DateTime.UtcNow:yyyy-MM-dd}";
        (await donor.GetFromJsonAsync<DonorPortalResponse>($"/api/v1/donor-portal?{period}", Json, Ct))!.KilogramsDonated.Should().Be(275.25m);
    }

    [Fact]
    public async Task Readiness_checks_the_database()
        => (await Factory.CreateClient().GetAsync("/health/ready", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
}
