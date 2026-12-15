using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Cadence.Telemetry;

/// <summary>
/// Internal wiring helpers for the Cadence telemetry privacy boundary, keeping <see cref="CadenceTelemetryExtensions"/>
/// focused and concise.
/// </summary>
internal static class CadenceTelemetryPrivacyWiring
{
    public const string KernelActivitySourceName = "Cadence.Kernel";
    public const string MassTransitActivitySourceName = "MassTransit";

    public static void RegisterPrivacyServices(IServiceCollection services, IConfiguration? configuration = null)
    {
        services.TryAddSingleton<IClock>(SystemClock.Instance);

        OptionsBuilder<CadenceTelemetryPrivacyOptions> optionsBuilder = services
            .AddOptions<CadenceTelemetryPrivacyOptions>();

        if (configuration is not null)
        {
            optionsBuilder.Bind(configuration.GetSection(CadenceTelemetryPrivacyOptions.SectionName));
        }

        optionsBuilder
            .Validate(
                static options => options.TryValidate(out _),
                "Telemetry:Privacy configuration is invalid. Ensure FailClosed=true, valid bounds, non-empty allowlists, and valid DestinationRetention entries.")
            .ValidateOnStart();

        services.TryAddSingleton<TelemetryPrivacySanitizer>();
        services.TryAddSingleton<ITelemetryPrivacySanitizer>(sp => sp.GetRequiredService<TelemetryPrivacySanitizer>());
        services.TryAddSingleton<ITelemetryPrivacyValidator>(sp => sp.GetRequiredService<TelemetryPrivacySanitizer>());
        services.TryAddSingleton<ITelemetryCorrelationStore, InMemoryTelemetryCorrelationStore>();
    }

    public static void ConfigureTracingPrivacy(
        TracerProviderBuilder tracing,
        string resolvedServiceName,
        bool exportOtlp)
    {
        tracing
            .AddSource(MassTransitActivitySourceName)
            .AddSource(KernelActivitySourceName)
            .AddProcessor(sp => new PrivacySanitizingActivityProcessor(
                sp.GetRequiredService<ITelemetryPrivacySanitizer>(),
                sp.GetRequiredService<ITelemetryCorrelationStore>(),
                sp.GetRequiredService<IClock>(),
                sp.GetRequiredService<IOptionsMonitor<CadenceTelemetryPrivacyOptions>>(),
                resolvedServiceName));

        if (exportOtlp)
        {
            tracing.AddProcessor(sp =>
            {
                OtlpExporterOptions otlpOptions = CreateOtlpOptions(sp);
                var innerExporter = new OtlpTraceExporter(otlpOptions);
                var failClosedExporter = new FailClosedPrivacyActivityExporter(
                    innerExporter,
                    sp.GetRequiredService<ITelemetryPrivacyValidator>());
                return new BatchActivityExportProcessor(failClosedExporter);
            });
        }
    }

    public static void ConfigureMetricsPrivacy(
        MeterProviderBuilder metrics,
        bool exportOtlp)
    {
        string[] defaultAllowedDimensions = CadenceTelemetryPrivacyOptions
            .CreateDefaultApprovedMetricDimensions()
            .ToArray();

        metrics
            .AddMeter(TelemetryPrivacyDiagnostics.MeterName)
            .AddView(_ => new MetricStreamConfiguration { TagKeys = defaultAllowedDimensions });

        if (exportOtlp)
        {
            metrics.AddReader(sp =>
            {
                OtlpExporterOptions otlpOptions = CreateOtlpOptions(sp);
                var innerExporter = new OtlpMetricExporter(otlpOptions);
                var failClosedExporter = new FailClosedPrivacyMetricExporter(
                    innerExporter,
                    sp.GetRequiredService<ITelemetryPrivacyValidator>());
                return new PeriodicExportingMetricReader(failClosedExporter);
            });
        }
    }

    public static void ConfigureLoggingPrivacy(
        LoggerProviderBuilder logging,
        string resolvedServiceName,
        bool exportOtlp)
    {
        logging.AddProcessor(sp => new PrivacySanitizingLogProcessor(
            sp.GetRequiredService<ITelemetryPrivacySanitizer>(),
            sp.GetRequiredService<ITelemetryCorrelationStore>(),
            sp.GetRequiredService<IClock>(),
            sp.GetRequiredService<IOptionsMonitor<CadenceTelemetryPrivacyOptions>>(),
            resolvedServiceName));

        if (exportOtlp)
        {
            logging.AddProcessor(sp =>
            {
                OtlpExporterOptions otlpOptions = CreateOtlpOptions(sp);
                var innerExporter = new OtlpLogExporter(otlpOptions);
                var failClosedExporter = new FailClosedPrivacyLogExporter(
                    innerExporter,
                    sp.GetRequiredService<ITelemetryPrivacyValidator>());
                return new BatchLogRecordExportProcessor(failClosedExporter);
            });
        }
    }

    public static string ScrubRequestContextAndBaggage(
        HttpContext context,
        Activity activity,
        ITelemetryPrivacySanitizer? sanitizer)
    {
        string rawPath = context.Request.Path.Value ?? "/";
        string safePath = sanitizer?.ScrubPath(rawPath) ?? StripQueryOnly(rawPath);

        if (sanitizer is not null)
        {
            var baggageSnapshot = new List<KeyValuePair<string, string?>>(activity.Baggage);
            foreach (KeyValuePair<string, string?> item in baggageSnapshot)
            {
                if (!sanitizer.IsBaggageKeyAllowed(item.Key))
                {
                    activity.SetBaggage(item.Key, null);
                }
                else
                {
                    activity.SetBaggage(item.Key, sanitizer.ScrubText(item.Value));
                }
            }
        }

        string? tenantClaim = context.User?.FindFirst("tenant_id")?.Value;
        if (Guid.TryParse(tenantClaim, out Guid tenantId) && tenantId != Guid.Empty)
        {
            activity.SetTag("cadence.tenant_id", tenantId.ToString("D"));
        }

        return safePath;
    }

    private static OtlpExporterOptions CreateOtlpOptions(IServiceProvider sp)
    {
        var options = new OtlpExporterOptions();
        IConfiguration? configuration = sp.GetService<IConfiguration>();
        string? configuredEndpoint = configuration?[CadenceTelemetryExtensions.OtlpEndpointKey];
        if (!string.IsNullOrWhiteSpace(configuredEndpoint)
            && Uri.TryCreate(configuredEndpoint.Trim(), UriKind.Absolute, out Uri? endpointUri))
        {
            options.Endpoint = endpointUri;
        }

        return options;
    }

    private static string StripQueryOnly(string path)
    {
        int queryIndex = path.IndexOf('?', StringComparison.Ordinal);
        return queryIndex >= 0 ? path[..queryIndex] : path;
    }
}
