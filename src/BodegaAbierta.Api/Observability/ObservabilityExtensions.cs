using System.Globalization;
using BodegaAbierta.Application.Observability;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace BodegaAbierta.Api.Observability;

/// <summary>
/// Structured logs (Serilog) and traces + metrics (OpenTelemetry). Nothing here may record personal data
/// (LFPDPPP): request logs carry the path without the query string, EF Core never logs parameter values
/// (sensitive data logging stays off) and the OpenTelemetry HTTP instrumentation redacts query values.
/// </summary>
internal static class ObservabilityExtensions
{
    public const string ServiceName = "bodega-abierta-api";

    /// <summary>Standard OpenTelemetry variable; without it traces and metrics are collected but not exported.</summary>
    public const string OtlpEndpointSetting = "OTEL_EXPORTER_OTLP_ENDPOINT";

    public static WebApplicationBuilder AddObservability(this WebApplicationBuilder builder)
    {
        // Levels come from the "Serilog" section (appsettings*.json or Serilog__... environment variables).
        // Not a static bootstrap logger, so several hosts (integration tests) can run in one process.
        var configuration = builder.Configuration;
        var isDevelopment = builder.Environment.IsDevelopment();
        builder.Services.AddSerilog((services, logger) =>
        {
            logger
                .ReadFrom.Configuration(configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Application", ServiceName);

            // Default sink when the configuration names none: readable text on a developer's machine,
            // one JSON object per line everywhere else (what log collectors expect).
            if (!configuration.GetSection("Serilog:WriteTo").Exists())
            {
                if (isDevelopment)
                {
                    logger.WriteTo.Console(
                        outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}",
                        formatProvider: CultureInfo.InvariantCulture);
                }
                else
                {
                    logger.WriteTo.Console(new CompactJsonFormatter());
                }
            }
        });

        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithTracing(tracing => tracing
                .AddSource(BodegaTelemetry.SourceName)
                .AddAspNetCoreInstrumentation(options => options.Filter = context => !IsHealthCheck(context))
                .AddHttpClientInstrumentation())
            .WithMetrics(metrics => metrics
                .AddMeter(BodegaTelemetry.SourceName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation());

        if (!string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpointSetting]))
        {
            // Reads the standard OTEL_EXPORTER_OTLP_* variables (endpoint, headers, protocol).
            otel.UseOtlpExporter();
        }

        return builder;
    }

    public static WebApplication UseRequestLogging(this WebApplication app)
    {
        app.UseSerilogRequestLogging(options =>
        {
            // RequestPath excludes the query string on purpose: ?search= could hold a person's name.
            options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0} ms";
            options.GetLevel = (context, _, exception) => exception is not null || context.Response.StatusCode >= 500
                ? LogEventLevel.Error
                : IsHealthCheck(context) ? LogEventLevel.Verbose : LogEventLevel.Information;
        });

        return app;
    }

    private static bool IsHealthCheck(HttpContext context) => context.Request.Path.StartsWithSegments("/health");
}
