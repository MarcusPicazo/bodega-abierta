using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace BodegaAbierta.Application.Observability;

/// <summary>
/// The application's own traces and metrics (OpenTelemetry picks them up by name in Program.cs).
/// Tags never carry personal data (LFPDPPP): only ids, counts and durations.
/// </summary>
public static class BodegaTelemetry
{
    public const string SourceName = "BodegaAbierta";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);

    /// <summary>Impact reports served, tagged with the number of days they cover.</summary>
    public static readonly Counter<long> ImpactReports = Meter.CreateCounter<long>(
        "bodega.reports.impact", unit: "{report}", description: "Impact reports computed.");
}
