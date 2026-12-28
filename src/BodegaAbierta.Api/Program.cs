using System.Text.Json.Serialization;
using Asp.Versioning;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Api.Http;
using BodegaAbierta.Api.Observability;
using BodegaAbierta.Api.Operations;
using BodegaAbierta.Api.Tenancy;
using BodegaAbierta.Application;
using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Reports;
using BodegaAbierta.Infrastructure;
using BodegaAbierta.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.AddObservability();

builder.Services
    .AddControllers(options =>
    {
        // FluentValidation is the single source of validation rules; don't let MVC add implicit
        // [Required] errors for non-nullable reference types with different keys and messages.
        options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
    })
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ProblemDetails bodies are written with the minimal-API JSON options, not MVC's: enums as strings there too.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services
    .AddApiVersioning(options =>
    {
        options.DefaultApiVersion = new ApiVersion(1, 0);
        options.ReportApiVersions = true;
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
    })
    .AddMvc()
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        options.SubstituteApiVersionInUrl = true;
    })
    .AddOpenApi(); // one OpenAPI document per API version (v1, v2, ...)

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, HttpTenantContext>();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

// JWT bearer tokens (POST /api/v1/auth/login), role policies per endpoint, fallback = signed-in user.
// Development/Testing also accept the X-User-Id / X-User-Roles headers.
builder.AddBodegaAuthentication();

builder.Services.AddApplication();
builder.Services.Configure<ImpactReportOptions>(builder.Configuration.GetSection(ImpactReportOptions.SectionName));
builder.Services.AddInfrastructure();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<BodegaAbiertaDbContext>("database");

var app = builder.Build();

// Operator chores (migrate, create-food-bank, seed-demo) run and exit instead of starting the server.
if (await OperatorCommands.TryRunAsync(app.Services, args, Console.Out, CancellationToken.None) is { } exitCode)
{
    Environment.ExitCode = exitCode;
    return;
}

app.UseRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().WithDocumentPerVersion().AllowAnonymous();
}

app.UseAuthentication();
app.UseMiddleware<TenantClaimGuardMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();

// /health and /health/ready run every check (including SQL Server); /health/live only says the process is up.
app.MapHealthChecks("/health").AllowAnonymous();
app.MapHealthChecks("/health/ready").AllowAnonymous();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();

await app.RunAsync();

/// <summary>Entry point; public partial so WebApplicationFactory&lt;Program&gt; can reference it.</summary>
public partial class Program;
