using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BodegaAbierta.IntegrationTests.Infrastructure;

/// <summary>Hosts the real API in memory, pointed at the Testcontainers SQL Server.</summary>
public sealed class BodegaApiFactory(SqlServerFixture sql) : WebApplicationFactory<Program>
{
    public const string TestSigningKey = "integration-tests-only-signing-key-0123456789";
    public const string TestBootstrapToken = "integration-tests-bootstrap-token";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:BodegaAbierta", sql.ConnectionString);

        // Test-only values, not secrets: a fixed signing key and bootstrap token for this in-memory API.
        builder.UseSetting("Auth:Jwt:SigningKey", TestSigningKey);
        builder.UseSetting("Auth:BootstrapToken", TestBootstrapToken);
    }
}
