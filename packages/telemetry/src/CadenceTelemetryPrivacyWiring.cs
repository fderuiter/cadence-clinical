using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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

internal enum OtlpSignalKind
{
    Traces,
    Logs,
    Metrics,
}

/// <summary>
/// Internal wiring helpers for the Cadence telemetry privacy boundary, keeping <see cref="CadenceTelemetryExtensions"/>
/// focused and concise.
/// </summary>
internal static class CadenceTelemetryPrivacyWiring
{
    public const string KernelActivitySourceName = "Cadence.Kernel";
    public const string MassTransitActivitySourceName = "MassTransit";

    private const string OtlpHeadersKey = "OTEL_EXPORTER_OTLP_HEADERS";
    private const string OtlpProtocolKey = "OTEL_EXPORTER_OTLP_PROTOCOL";
    private const string OtlpTimeoutKey = "OTEL_EXPORTER_OTLP_TIMEOUT";
    private const string OtlpTracesEndpointKey = "OTEL_EXPORTER_OTLP_TRACES_ENDPOINT";
    private const string OtlpLogsEndpointKey = "OTEL_EXPORTER_OTLP_LOGS_ENDPOINT";
    private const string OtlpMetricsEndpointKey = "OTEL_EXPORTER_OTLP_METRICS_ENDPOINT";

    public static bool HasConfiguredOtlpEndpoint(IConfiguration? configuration) =>
        configuration is not null
        && (!string.IsNullOrWhiteSpace(configuration[CadenceTelemetryExtensions.OtlpEndpointKey])
            || !string.IsNullOrWhiteSpace(configuration[OtlpTracesEndpointKey])
            || !string.IsNullOrWhiteSpace(configuration[OtlpLogsEndpointKey])
            || !string.IsNullOrWhiteSpace(configuration[OtlpMetricsEndpointKey]));

    public static void RegisterPrivacyServices(IServiceCollection services, IConfiguration? configuration = null)
    {
        services.TryAddSingleton<IClock>(SystemClock.Instance);

        OptionsBuilder<CadenceTelemetryPrivacyOptions> optionsBuilder = services
            .AddOptions<CadenceTelemetryPrivacyOptions>();

        if (configuration is not null)
        {
            optionsBuilder.Bind(configuration.GetSection(CadenceTelemetryPrivacyOptions.SectionName));
        }
        else
        {
            optionsBuilder.Configure<IServiceProvider>((options, sp) =>
                sp.GetService<IConfiguration>()?.GetSection(CadenceTelemetryPrivacyOptions.SectionName).Bind(options));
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
                OtlpExporterOptions otlpOptions = CreateOtlpOptions(sp, OtlpSignalKind.Traces);
                var innerExporter = new OtlpTraceExporter(otlpOptions);
                var failClosedExporter = new FailClosedPrivacyActivityExporter(
                    innerExporter,
                    sp.GetRequiredService<ITelemetryPrivacyValidator>());
                return new BatchActivityExportProcessor(failClosedExporter);
            });
        }
    }

    public static void ConfigureMetricsPrivacy(
        IServiceCollection services,
        MeterProviderBuilder metrics,
        bool exportOtlp)
    {
        metrics.AddMeter(TelemetryPrivacyDiagnostics.MeterName);

        services.ConfigureOpenTelemetryMeterProvider((sp, builder) =>
        {
            string[] allowedDimensions = sp
                .GetRequiredService<IOptions<CadenceTelemetryPrivacyOptions>>()
                .Value
                .ApprovedMetricDimensions
                .ToArray();

            builder.AddView(_ => new MetricStreamConfiguration { TagKeys = allowedDimensions });
        });

        if (exportOtlp)
        {
            metrics.AddReader(sp =>
            {
                OtlpExporterOptions otlpOptions = CreateOtlpOptions(sp, OtlpSignalKind.Metrics);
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
                OtlpExporterOptions otlpOptions = CreateOtlpOptions(sp, OtlpSignalKind.Logs);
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
            ScrubBaggageChain(activity, sanitizer);
        }

        string? tenantClaim = context.User?.FindFirst("tenant_id")?.Value;
        if (Guid.TryParse(tenantClaim, out Guid tenantId) && tenantId != Guid.Empty)
        {
            activity.SetTag("cadence.tenant_id", tenantId.ToString("D"));
        }

        return safePath;
    }

    internal static void ScrubBaggageChain(
        Activity activity,
        ITelemetryPrivacySanitizer sanitizer,
        int? maxValueLength = null)
    {
        var chain = new Stack<Activity>();
        for (Activity? current = activity; current is not null; current = current.Parent)
        {
            chain.Push(current);
        }

        while (chain.Count > 0)
        {
            Activity current = chain.Pop();
            var baggageSnapshot = new List<KeyValuePair<string, string?>>(current.Baggage);
            foreach (KeyValuePair<string, string?> item in baggageSnapshot)
            {
                if (!sanitizer.IsBaggageKeyAllowed(item.Key))
                {
                    current.SetBaggage(item.Key, null);
                    continue;
                }

                string scrubbed = sanitizer.ScrubText(item.Value, maxValueLength);
                if (!string.Equals(scrubbed, item.Value, StringComparison.Ordinal))
                {
                    current.SetBaggage(item.Key, scrubbed);
                }
            }
        }
    }

    internal static OtlpExporterOptions CreateOtlpOptions(IServiceProvider sp, OtlpSignalKind signal)
    {
        var options = new OtlpExporterOptions();
        IConfiguration? configuration = sp.GetService<IConfiguration>();
        if (configuration is null)
        {
            return options;
        }

        (string signalToken, string httpSignalPath) = signal switch
        {
            OtlpSignalKind.Traces => ("TRACES", "/v1/traces"),
            OtlpSignalKind.Logs => ("LOGS", "/v1/logs"),
            OtlpSignalKind.Metrics => ("METRICS", "/v1/metrics"),
            _ => throw new ArgumentOutOfRangeException(nameof(signal), signal, "Unsupported OTLP signal kind."),
        };

        string? configuredProtocol = GetSignalOrGeneralConfig(
            configuration,
            $"OTEL_EXPORTER_OTLP_{signalToken}_PROTOCOL",
            OtlpProtocolKey);
        if (TryParseProtocol(configuredProtocol, out OtlpExportProtocol parsedProtocol))
        {
            options.Protocol = parsedProtocol;
        }

        string? configuredHeaders = GetSignalOrGeneralConfig(
            configuration,
            $"OTEL_EXPORTER_OTLP_{signalToken}_HEADERS",
            OtlpHeadersKey);
        if (!string.IsNullOrWhiteSpace(configuredHeaders))
        {
            options.Headers = configuredHeaders;
        }

        string? configuredTimeout = GetSignalOrGeneralConfig(
            configuration,
            $"OTEL_EXPORTER_OTLP_{signalToken}_TIMEOUT",
            OtlpTimeoutKey);
        if (!string.IsNullOrWhiteSpace(configuredTimeout)
            && int.TryParse(configuredTimeout, NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeoutMs)
            && timeoutMs > 0)
        {
            options.TimeoutMilliseconds = timeoutMs;
        }

        string? signalEndpoint = configuration[$"OTEL_EXPORTER_OTLP_{signalToken}_ENDPOINT"];
        if (!string.IsNullOrWhiteSpace(signalEndpoint)
            && Uri.TryCreate(signalEndpoint.Trim(), UriKind.Absolute, out Uri? signalUri))
        {
            options.Endpoint = signalUri;
        }
        else
        {
            string? baseEndpoint = configuration[CadenceTelemetryExtensions.OtlpEndpointKey];
            if (!string.IsNullOrWhiteSpace(baseEndpoint)
                && Uri.TryCreate(baseEndpoint.Trim(), UriKind.Absolute, out Uri? baseUri))
            {
                options.Endpoint = options.Protocol == OtlpExportProtocol.HttpProtobuf
                    ? AppendSignalPath(baseUri, httpSignalPath)
                    : baseUri;
            }
            else if (options.Protocol == OtlpExportProtocol.HttpProtobuf)
            {
                options.Endpoint = new Uri($"http://localhost:4318{httpSignalPath}", UriKind.Absolute);
            }
        }

        return options;
    }

    private static string? GetSignalOrGeneralConfig(
        IConfiguration configuration,
        string signalKey,
        string generalKey)
    {
        string? signalValue = configuration[signalKey];
        if (!string.IsNullOrWhiteSpace(signalValue))
        {
            return signalValue.Trim();
        }

        string? generalValue = configuration[generalKey];
        return string.IsNullOrWhiteSpace(generalValue) ? null : generalValue.Trim();
    }

    private static bool TryParseProtocol(string? value, out OtlpExportProtocol protocol)
    {
        if (string.Equals(value, "http/protobuf", StringComparison.OrdinalIgnoreCase))
        {
            protocol = OtlpExportProtocol.HttpProtobuf;
            return true;
        }

        if (string.Equals(value, "grpc", StringComparison.OrdinalIgnoreCase))
        {
            protocol = OtlpExportProtocol.Grpc;
            return true;
        }

        protocol = default;
        return false;
    }

    private static Uri AppendSignalPath(Uri baseUri, string signalPath)
    {
        var builder = new UriBuilder(baseUri);
        string trimmedPath = builder.Path.TrimEnd('/');
        if (!trimmedPath.EndsWith(signalPath, StringComparison.OrdinalIgnoreCase))
        {
            builder.Path = trimmedPath + signalPath;
        }

        return builder.Uri;
    }

    private static string StripQueryOnly(string path)
    {
        int queryIndex = path.IndexOf('?', StringComparison.Ordinal);
        return queryIndex >= 0 ? path[..queryIndex] : path;
    }
}
