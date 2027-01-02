using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.OpenApi;

using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

using Scalar.AspNetCore;

namespace Cadence.Telemetry;

/// <summary>
/// Startup-validated CORS options bound from the <c>Cors</c> section (<c>Cors:AllowedOrigins</c>).
/// Wildcards and non-HTTPS origins fail host startup; an empty list emits no CORS headers.
/// </summary>
public sealed class CadenceCorsOptions
{
    public const string SectionName = "Cors";
    public const string PolicyName = "CadenceAllowedOrigins";

    [Required]
    public IList<string> AllowedOrigins { get; set; } = [];

    public static bool IsValidOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin) || origin.Contains('*', StringComparison.Ordinal))
        {
            return false;
        }

        return Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrEmpty(uri.UserInfo)
            && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment)
            && (string.IsNullOrEmpty(uri.AbsolutePath) || string.Equals(uri.AbsolutePath, "/", StringComparison.Ordinal));
    }
}

public static partial class CadenceTelemetryExtensions
{
    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Debug,
        Message = "Traceparent header '{TraceParent}' attached to response for request path '{Path}'")]
    public static partial void LogTraceparentHeaderInjected(this ILogger logger, string traceParent, string? path);

    [LoggerMessage(
        EventId = 1002,
        Level = LogLevel.Information,
        Message = "Cadence telemetry and logging initialized for service '{ServiceName}'")]
    public static partial void LogTelemetryInitialized(this ILogger logger, string serviceName);

    [LoggerMessage(
        EventId = 1003,
        Level = LogLevel.Trace,
        Message = "Tracing request '{Method}' '{Path}' with ActivityId '{ActivityId}'")]
    public static partial void LogRequestTracingEvent(this ILogger logger, string method, string? path, string? activityId);

    public static WebApplicationBuilder AddCadenceLogging(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        CadenceTelemetryPrivacyWiring.RegisterPrivacyServices(builder.Services, builder.Configuration);
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.FormatterName = RedactingJsonConsoleFormatter.FormatterName);
        builder.Logging.AddConsoleFormatter<RedactingJsonConsoleFormatter, JsonConsoleFormatterOptions>(options =>
        {
            options.IncludeScopes = true;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
            options.JsonWriterOptions = new JsonWriterOptions
            {
                Indented = false
            };
        });

        return builder;
    }

    /// <summary>Configuration key that switches on OTLP export for traces, metrics and logs.</summary>
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>Health check tag for dependencies that must be reachable before a service takes traffic.</summary>
    public const string ReadinessTag = "ready";

    public static IServiceCollection AddCadenceTelemetry(
        this IServiceCollection services,
        string? serviceName = null,
        bool exportOtlp = false,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        CadenceTelemetryPrivacyWiring.RegisterPrivacyServices(services, configuration);
        string resolvedServiceName = string.IsNullOrWhiteSpace(serviceName) ? "cadence-service" : serviceName.Trim();

        var telemetry = services.AddOpenTelemetry()
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation(options =>
                        options.Filter = context => !context.Request.Path.StartsWithSegments("/healthz"))
                    .AddHttpClientInstrumentation()
                    .AddSource("Npgsql");
                CadenceTelemetryPrivacyWiring.ConfigureTracingPrivacy(tracing, resolvedServiceName, exportOtlp);
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter("Npgsql");
                CadenceTelemetryPrivacyWiring.ConfigureMetricsPrivacy(services, metrics, exportOtlp);
            })
            .WithLogging(logging =>
                CadenceTelemetryPrivacyWiring.ConfigureLoggingPrivacy(logging, resolvedServiceName, exportOtlp));

        if (!string.IsNullOrWhiteSpace(serviceName))
        {
            telemetry.ConfigureResource(resource => resource.AddService(serviceName));
        }

        return services;
    }

    /// <summary>
    /// Registers tracing, metrics and runtime instrumentation named after the service. When
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is configured (the Aspire AppHost sets it), traces, metrics and
    /// logs are exported over OTLP through the fail-closed privacy boundary; otherwise nothing is exported.
    /// </summary>
    public static WebApplicationBuilder AddCadenceTelemetry(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        string serviceName = builder.Configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } configured
            ? configured
            : builder.Environment.ApplicationName;

        builder.Services.AddCadenceTelemetry(
            serviceName,
            exportOtlp: CadenceTelemetryPrivacyWiring.HasConfiguredOtlpEndpoint(builder.Configuration),
            configuration: builder.Configuration);

        return builder;
    }

    /// <summary>Named OpenAPI document for the Clinical Kernel host's core endpoints (<c>/openapi/kernel.json</c>).</summary>
    public const string KernelOpenApiDocument = "kernel";

    /// <summary>
    /// Registers a named OpenAPI document served at <c>/openapi/{documentName}.json</c>. When
    /// <paramref name="includeUngrouped"/> is <see langword="true"/>, ungrouped host probes (<c>/healthz</c> and
    /// <c>/status</c>) are included alongside endpoints whose <c>WithGroupName</c> matches <paramref name="documentName"/>;
    /// otherwise only endpoints explicitly assigned to <paramref name="documentName"/> are included.
    /// </summary>
    public static IServiceCollection AddCadenceOpenApiDocument(
        this IServiceCollection services,
        string documentName,
        bool includeUngrouped = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentName);

        services.AddHttpContextAccessor();
        services.AddOpenApi(documentName, options =>
        {
            options.OpenApiVersion = PublishedOpenApiVersion;
            options.AddSchemaTransformer<KernelWireTypesOpenApiTransformer>();
            options.ShouldInclude = includeUngrouped
                ? description => description.GroupName is null
                    || string.Equals(description.GroupName, documentName, StringComparison.Ordinal)
                : description => string.Equals(description.GroupName, documentName, StringComparison.Ordinal);
            AddCadenceOpenApiServerTransformer(options);
        });

        return services;
    }

    public static WebApplicationBuilder AddCadenceWebDefaults(
        this WebApplicationBuilder builder,
        Action<ProblemDetailsOptions>? configureProblemDetails = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCadenceLogging();
        builder.AddCadenceTelemetry();
        if (!string.IsNullOrWhiteSpace(builder.Environment.ApplicationName))
        {
            builder.Services.AddDataProtection().SetApplicationName(builder.Environment.ApplicationName.Trim());
        }

        // Don't advertise the server software, honour X-Forwarded-* only from the configured proxies, validate
        // forwarded host allowlists and HTTPS redirect settings eagerly, and tell browsers to stay on HTTPS.
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);
        string? trustedProxies = builder.Configuration[CadenceHttpHardening.TrustedProxiesKey];
        string? allowedHosts = builder.Configuration[CadenceHttpHardening.AllowedHostsKey];
        string? configuredOpenApiOrigin = builder.Configuration[CadenceHttpHardening.OpenApiPublicOriginKey];
        bool httpsRedirectEnabled = CadenceHttpHardening.ParseHttpsRedirectEnabled(
            builder.Configuration[CadenceHttpHardening.HttpsRedirectEnabledKey]);
        int? httpsPort = CadenceHttpHardening.ParseHttpsPort(
            builder.Configuration[CadenceHttpHardening.HttpsPortKey]);

        CadenceHttpHardening.ConfigureForwardedHeaders(new ForwardedHeadersOptions(), trustedProxies, allowedHosts); // fail at startup on a bad entry
        _ = CadenceHttpHardening.ValidateAllowedHosts(allowedHosts, builder.Environment);
        _ = CadenceHttpHardening.NormalizeOpenApiPublicOrigin(configuredOpenApiOrigin);
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
            CadenceHttpHardening.ConfigureForwardedHeaders(options, trustedProxies, allowedHosts));
        builder.Services.AddHsts(options => options.MaxAge = CadenceHttpHardening.HstsMaxAge);
        if (httpsRedirectEnabled)
        {
            builder.Services.AddHttpsRedirection(options =>
            {
                options.RedirectStatusCode = StatusCodes.Status307TemporaryRedirect;
                options.HttpsPort = httpsPort ?? 443;
            });
        }

        builder.Services.AddHttpContextAccessor();

        var corsSection = builder.Configuration.GetSection(CadenceCorsOptions.SectionName);
        var allowedOriginsSection = corsSection.GetSection(nameof(CadenceCorsOptions.AllowedOrigins));
        builder.Services.AddOptions<CadenceCorsOptions>()
            .Bind(corsSection)
            .ValidateDataAnnotations()
            .Validate(
                options => options.AllowedOrigins is not null
                    && allowedOriginsSection.GetChildren().All(child => CadenceCorsOptions.IsValidOrigin(child.Value))
                    && options.AllowedOrigins.All(CadenceCorsOptions.IsValidOrigin),
                "Cors:AllowedOrigins must contain only explicit https origins without wildcards.")
            .ValidateOnStart();

        builder.Services.AddCors();
        builder.Services.AddOptions<CorsOptions>()
            .Configure<IOptions<CadenceCorsOptions>>((corsOptions, cadenceCors) =>
            {
                string[] origins = cadenceCors.Value.AllowedOrigins
                    .Select(origin => origin.Trim().TrimEnd('/'))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (origins.Length > 0)
                {
                    corsOptions.AddPolicy(CadenceCorsOptions.PolicyName, policy =>
                        policy.WithOrigins(origins)
                            .AllowAnyHeader()
                            .AllowAnyMethod());
                }
            });
        builder.Services.AddHealthChecks();
        if (configureProblemDetails != null)
        {
            builder.Services.AddProblemDetails(configureProblemDetails);
        }
        else
        {
            builder.Services.AddProblemDetails();
        }
        builder.Services.AddOpenApi(options =>
        {
            options.OpenApiVersion = PublishedOpenApiVersion;
            options.AddSchemaTransformer<KernelWireTypesOpenApiTransformer>();
            AddCadenceOpenApiServerTransformer(options);
        });
        builder.Services.ConfigureAll<OpenApiOptions>(options => options.AddSchemaTransformer<KernelWireTypesOpenApiTransformer>());

        return builder;
    }

    // ASP.NET Core 11 defaults to OpenAPI 3.2. The published contracts in docs/openapi and the generated web client
    // stay on OpenAPI 3.1 (ADR-PLATFORM-20261207-dotnet-11-platform-upgrade).
    private const OpenApiSpecVersion PublishedOpenApiVersion = OpenApiSpecVersion.OpenApi3_1;

    private static void AddCadenceOpenApiServerTransformer(OpenApiOptions options)
    {
        options.AddDocumentTransformer((document, context, _) =>
        {
            HttpContext? httpContext = context.ApplicationServices.GetService<IHttpContextAccessor>()?.HttpContext;
            IConfiguration? configuration = context.ApplicationServices.GetService<IConfiguration>();
            string serverUrl = CadenceHttpHardening.ResolveOpenApiServerUrl(
                httpContext,
                configuration?[CadenceHttpHardening.OpenApiPublicOriginKey]);
            document.Servers = [new OpenApiServer { Url = serverUrl }];
            return Task.CompletedTask;
        });
    }

    public static IApplicationBuilder UseCadenceTraceparent(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(async (context, next) =>
        {
            var activity = Activity.Current;
            var sanitizer = context.RequestServices?.GetService<ITelemetryPrivacySanitizer>();
            if (activity != null)
            {
                var traceParent = $"00-{activity.TraceId}-{activity.SpanId}-{(activity.Recorded ? "01" : "00")}";
                context.Response.Headers["traceparent"] = traceParent;

                string safePath = CadenceTelemetryPrivacyWiring.ScrubRequestContextAndBaggage(context, activity, sanitizer);

                var logger = context.RequestServices?.GetService<ILogger<IApplicationBuilder>>();
                if (logger != null)
                {
                    logger.LogTraceparentHeaderInjected(traceParent, safePath);
                }
            }

            try
            {
                await next(context);
            }
            finally
            {
                if (activity != null)
                {
                    _ = CadenceTelemetryPrivacyWiring.ScrubRequestContextAndBaggage(context, activity, sanitizer);
                }
            }
        });
    }

    public static IEndpointRouteBuilder MapCadenceApiDocumentation(this IEndpointRouteBuilder endpoints, IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(environment);

        if (environment.IsDevelopment())
        {
            endpoints.MapOpenApi().AllowAnonymous();
            endpoints.MapScalarApiReference().AllowAnonymous();
        }

        return endpoints;
    }

    private static readonly object TrustedForwardedHostTokenCountKey = new();

    public static WebApplication UseCadenceWebDefaults(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        IReadOnlyList<string> configuredAllowedHosts = CadenceHttpHardening.ValidateAllowedHosts(
            app.Configuration[CadenceHttpHardening.AllowedHostsKey],
            app.Environment);
        ForwardedHeadersOptions forwardedHeadersOptions = app.Services.GetService<IOptions<ForwardedHeadersOptions>>()?.Value
            ?? CreateFallbackForwardedHeadersOptions(app.Configuration);
        IReadOnlyList<string> effectiveAllowedHosts = configuredAllowedHosts.Count > 0
            ? configuredAllowedHosts
            : forwardedHeadersOptions.AllowedHosts.ToArray();
        bool enforceAllowedHosts = effectiveAllowedHosts.Count > 0
            && !effectiveAllowedHosts.Contains("*", StringComparer.Ordinal);

        if (enforceAllowedHosts)
        {
            app.Use((context, next) =>
            {
                if (!CadenceHttpHardening.IsHealthProbePath(context.Request.Path)
                    && CadenceHttpHardening.IsTrustedProxy(context.Connection.RemoteIpAddress, forwardedHeadersOptions)
                    && context.Request.Headers.TryGetValue(ForwardedHeadersDefaults.XForwardedHostHeaderName, out StringValues forwardedHosts))
                {
                    int tokenCount = CountForwardedHostTokens(forwardedHosts);
                    if (tokenCount > 0)
                    {
                        context.Items[TrustedForwardedHostTokenCountKey] = tokenCount;
                    }
                }

                return next(context);
            });
        }

        app.UseForwardedHeaders();

        if (enforceAllowedHosts)
        {
            app.Use(async (context, next) =>
            {
                if (!CadenceHttpHardening.IsHealthProbePath(context.Request.Path))
                {
                    bool rejectedTrustedForwardedHost =
                        context.Items.TryGetValue(TrustedForwardedHostTokenCountKey, out object? rawBeforeCount)
                        && rawBeforeCount is int beforeCount
                        && CountForwardedHostTokens(context.Request.Headers[ForwardedHeadersDefaults.XForwardedHostHeaderName]) >= beforeCount;

                    if (rejectedTrustedForwardedHost || !CadenceHttpHardening.IsHostAllowed(context.Request.Host, effectiveAllowedHosts))
                    {
                        await Results.Problem(
                            title: "Bad Request",
                            detail: "The request host is not permitted.",
                            statusCode: StatusCodes.Status400BadRequest).ExecuteAsync(context);
                        return;
                    }
                }

                await next(context);
            });
        }

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            if (CadenceHttpHardening.ParseHttpsRedirectEnabled(app.Configuration[CadenceHttpHardening.HttpsRedirectEnabledKey]))
            {
                app.UseWhen(
                    context => !CadenceHttpHardening.IsHealthProbePath(context.Request.Path),
                    branch => branch.UseHttpsRedirection());
            }
        }

        app.UseExceptionHandler();

        string contentSecurityPolicy = CadenceHttpHardening.BuildContentSecurityPolicy(
            app.Environment,
            app.Configuration[CadenceHttpHardening.CspOidcOriginKey]);

        app.Use((context, next) =>
        {
            bool skipSecurityHeaders = CadenceHttpHardening.IsHealthProbePath(context.Request.Path)
                || (app.Environment.IsDevelopment() && CadenceHttpHardening.IsScalarDocumentationPath(context.Request.Path));
            if (!skipSecurityHeaders)
            {
                context.Response.OnStarting(static state =>
                {
                    var (httpContext, csp) = ((HttpContext, string))state;
                    CadenceSecurityHeaders.ApplyTo(httpContext.Response.Headers, csp);
                    return Task.CompletedTask;
                }, (context, contentSecurityPolicy));
            }

            return next(context);
        });

        app.UseCadenceTraceparent();
        app.UseWhen(
            context => context.RequestServices.GetService<IOptions<CadenceCorsOptions>>()?.Value.AllowedOrigins is { Count: > 0 },
            branch => branch.UseCors(CadenceCorsOptions.PolicyName));
        app.MapCadenceApiDocumentation(app.Environment);
        app.MapCadenceProbeEndpoints();

        return app;
    }

    private static ForwardedHeadersOptions CreateFallbackForwardedHeadersOptions(IConfiguration configuration)
    {
        var options = new ForwardedHeadersOptions();
        CadenceHttpHardening.ConfigureForwardedHeaders(
            options,
            configuration[CadenceHttpHardening.TrustedProxiesKey],
            configuration[CadenceHttpHardening.AllowedHostsKey]);
        return options;
    }

    private static int CountForwardedHostTokens(StringValues values)
    {
        int count = 0;
        for (int i = 0; i < values.Count; i++)
        {
            string? value = values[i];
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            foreach (string part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!string.IsNullOrWhiteSpace(part))
                {
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>
    /// Maps <c>/healthz/live</c> (process is up; runs no checks) and <c>/healthz/ready</c> (every check
    /// tagged <see cref="ReadinessTag"/>, e.g. the service's database, must pass). Orchestrators should use
    /// these rather than the static <c>/healthz</c> payload.
    /// </summary>
    public static IEndpointRouteBuilder MapCadenceProbeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Orchestrators probe without credentials, so the probes opt out of the services' authenticate-by-default
        // fallback policy. They return only Healthy/Unhealthy.
        endpoints.MapHealthChecks("/healthz/live", new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous();
        endpoints.MapHealthChecks("/healthz/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadinessTag)
        })
            .AllowAnonymous();

        return endpoints;
    }

    public static WebApplication MapCadenceHealthAndStatusEndpoints(
        this WebApplication app,
        string serviceName,
        string routePrefix,
        string healthSummary,
        string statusSummary)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(serviceName);
        ArgumentNullException.ThrowIfNull(routePrefix);
        ArgumentNullException.ThrowIfNull(healthSummary);
        ArgumentNullException.ThrowIfNull(statusSummary);

        string pascalRoutePrefix = routePrefix.Length > 0
            ? char.ToUpper(routePrefix[0]) + routePrefix[1..]
            : routePrefix;

        app.MapGet("/healthz", () => TypedResults.Ok(new { status = "healthy", service = serviceName }))
            .WithName($"{pascalRoutePrefix}HealthCheck")
            .WithSummary(healthSummary)
            .AllowAnonymous();

        var api = app.MapGroup($"/api/v1/{routePrefix}");
        api.MapGet("/status", () => TypedResults.Ok(new { mode = "Active", service = serviceName }))
            .WithName($"{pascalRoutePrefix}Status")
            .WithSummary(statusSummary)
            .AllowAnonymous();

        return app;
    }
}
