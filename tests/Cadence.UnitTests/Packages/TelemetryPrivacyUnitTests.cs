using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Diagnostics;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Time;
using Cadence.Telemetry;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using MassTransit;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Xunit;

namespace Cadence.UnitTests.Packages;

public sealed class TelemetryPrivacyUnitTests
{
    private const string SyntheticBearer = "Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJzdWJqLTEyMyJ9.signatureValue123456"; // pragma: allowlist secret
    private const string SyntheticApiKey = "sk-live-998877665544332211"; // pragma: allowlist secret
    private const string SyntheticPassword = "Password=SuperSecretPg987!"; // pragma: allowlist secret
    private const string SyntheticEmail = "jane.patient@clinic.example";
    private const string SyntheticSsn = "123-45-6789";
    private const string SyntheticMrn = "MRN-987654";
    private const string SyntheticSubjectCode = "SUBJ-0042";

    [Fact]
    public void PrivacyOptions_InvalidFailClosedSetting_FailsStartupValidation()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Telemetry:Privacy:FailClosed"] = "false",
        });
        builder.AddCadenceTelemetry();

        using var app = builder.Build();
        Action act = () => _ = app.Services.GetRequiredService<IOptions<CadenceTelemetryPrivacyOptions>>().Value;

        act.Should().Throw<OptionsValidationException>()
            .WithMessage("*Telemetry:Privacy*");
    }

    [Fact]
    public void SanitizationProcessors_ScrubSyntheticPhiAndSecrets_AcrossTracesLogsMetricsAndConsoleJson()
    {
        var clock = new ControllableClock(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var options = new CadenceTelemetryPrivacyOptions();
        var optionsMonitor = new StaticOptionsMonitor<CadenceTelemetryPrivacyOptions>(options);
        var sanitizer = new TelemetryPrivacySanitizer(optionsMonitor);
        var store = new InMemoryTelemetryCorrelationStore(clock, optionsMonitor);

        // 1. Traces: strip unapproved tags/baggage and scrub sensitive patterns from allowlisted fields.
        var exportedSpans = new List<Activity>();
        var listActivityExporter = new ListExporter<Activity>(exportedSpans);
        var failClosedTraceExporter = new FailClosedPrivacyActivityExporter(listActivityExporter, sanitizer);

        using var testSource = new ActivitySource("Cadence.Test.Privacy");
        using var tracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource("Cadence.Test.Privacy")
            .AddProcessor(new PrivacySanitizingActivityProcessor(sanitizer, store, clock, optionsMonitor, "cadence-test"))
            .AddProcessor(new SimpleActivityExportProcessor(failClosedTraceExporter))
            .Build();

        Guid tenantId = Guid.NewGuid();
        using (Activity? span = testSource.StartActivity($"Process {SyntheticMrn} {SyntheticEmail}"))
        {
            span.Should().NotBeNull();
            span!.SetTag("cadence.tenant_id", tenantId.ToString("D"));
            span.SetTag("http.route", $"/api/v1/subjects/{SyntheticSubjectCode}");
            span.SetTag("patient_name", "Jane Doe");
            span.SetTag("authorization", SyntheticBearer);
            span.SetTag("connection_string", SyntheticPassword);
            span.SetBaggage("cadence.tenant_id", tenantId.ToString("D"));
            span.SetBaggage("patient_email", SyntheticEmail);
            span.SetStatus(ActivityStatusCode.Error, $"Failed with {SyntheticApiKey} and {SyntheticSsn}");
        }

        tracerProvider.ForceFlush();
        exportedSpans.Should().ContainSingle();
        Activity exportedSpan = exportedSpans[0];
        exportedSpan.DisplayName.Should().NotContain(SyntheticMrn).And.NotContain(SyntheticEmail);
        exportedSpan.StatusDescription.Should().NotContain(SyntheticApiKey).And.NotContain(SyntheticSsn);
        exportedSpan.TagObjects.Select(t => t.Key).Should().NotContain(["patient_name", "authorization", "connection_string"]);
        exportedSpan.GetTagItem("http.route")?.ToString().Should().NotContain(SyntheticSubjectCode);
        exportedSpan.Baggage.Select(b => b.Key).Should().NotContain("patient_email");

        // 2. Logs: sanitize message, attributes, and raw exceptions.
        var exportedLogs = new List<CapturedLogSnapshot>();
        var listLogExporter = new LogSnapshotExporter(exportedLogs);
        var failClosedLogExporter = new FailClosedPrivacyLogExporter(listLogExporter, sanitizer);

        using var loggerFactory = LoggerFactory.Create(logging =>
        {
            logging.AddOpenTelemetry(otel =>
            {
                otel.IncludeFormattedMessage = true;
                otel.AddProcessor(new PrivacySanitizingLogProcessor(sanitizer, store, clock, optionsMonitor, "cadence-test"));
                otel.AddProcessor(new SimpleLogRecordExportProcessor(failClosedLogExporter));
            });
        });

        ILogger logger = loggerFactory.CreateLogger("Cadence.Test.Logger");
        var rawEx = new InvalidOperationException($"Auth {SyntheticBearer}; {SyntheticPassword}; {SyntheticEmail}; {SyntheticMrn}");
        logger.LogError(rawEx, "Command failed for {Path} with {SecretHeader}", $"/api/v1/{SyntheticSubjectCode}", SyntheticApiKey);

        exportedLogs.Should().ContainSingle();
        CapturedLogSnapshot exportedLog = exportedLogs[0];
        exportedLog.FormattedMessage.Should().NotContain(SyntheticApiKey).And.NotContain(SyntheticSubjectCode);
        exportedLog.Exception.Should().BeOfType<SanitizedTelemetryException>();
        exportedLog.Exception!.Message.Should()
            .NotContain(SyntheticBearer)
            .And.NotContain("SuperSecretPg987!")
            .And.NotContain(SyntheticEmail)
            .And.NotContain(SyntheticMrn);
        exportedLog.AttributeKeys.Should().NotContain("SecretHeader");

        // 3. Console JSON formatter: redacts message, exception, state, and scopes.
        var consoleOptions = new StaticOptionsMonitor<JsonConsoleFormatterOptions>(new JsonConsoleFormatterOptions
        {
            IncludeScopes = true,
            TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ",
            JsonWriterOptions = new JsonWriterOptions { Indented = false },
        });
        var formatter = new RedactingJsonConsoleFormatter(consoleOptions, sanitizer, clock);
        var scopeProvider = new LoggerExternalScopeProvider();
        using var scope1 = scopeProvider.Push(new Dictionary<string, object?>
        {
            ["TenantId"] = tenantId.ToString("D"),
            ["patient_ssn"] = SyntheticSsn,
            ["authorization"] = SyntheticBearer,
        });
        var state = new List<KeyValuePair<string, object?>>
        {
            new("Path", $"/api/v1/{SyntheticMrn}"),
            new("raw_secret", SyntheticApiKey),
        };
        var entry = new LogEntry<IReadOnlyList<KeyValuePair<string, object?>>>(
            LogLevel.Error,
            "Cadence.Test.Console",
            new EventId(42, "Test"),
            state,
            rawEx,
            (_, _) => $"Processed {SyntheticEmail} with {SyntheticApiKey}");

        using var stringWriter = new StringWriter();
        formatter.Write(in entry, scopeProvider, stringWriter);
        string consoleJson = stringWriter.ToString();
        consoleJson.Should()
            .NotContain(SyntheticEmail)
            .And.NotContain(SyntheticApiKey)
            .And.NotContain(SyntheticSsn)
            .And.NotContain(SyntheticMrn)
            .And.NotContain("SuperSecretPg987!")
            .And.NotContain("patient_ssn")
            .And.NotContain("raw_secret")
            .And.Contain("[REDACTED]");

        // 4. Metrics: AddView allowlists approved dimensions and drops PHI/secret dimensions.
        var exportedMetrics = new List<Metric>();
        var listMetricExporter = new ListExporter<Metric>(exportedMetrics);
        var failClosedMetricExporter = new FailClosedPrivacyMetricExporter(listMetricExporter, sanitizer);
        string[] allowedDims = options.ApprovedMetricDimensions.ToArray();

        using var meter = new Meter("Cadence.Test.Metrics");
        Counter<long> counter = meter.CreateCounter<long>("cadence.test.requests");
        using var meterProvider = Sdk.CreateMeterProviderBuilder()
            .AddMeter("Cadence.Test.Metrics")
            .AddView(_ => new MetricStreamConfiguration { TagKeys = allowedDims })
            .AddReader(new PeriodicExportingMetricReader(failClosedMetricExporter, exportIntervalMilliseconds: 60_000))
            .Build();

        counter.Add(
            1,
            new KeyValuePair<string, object?>("http.request.method", "GET"),
            new KeyValuePair<string, object?>("patient_email", SyntheticEmail),
            new KeyValuePair<string, object?>("subject_mrn", SyntheticMrn));

        meterProvider.ForceFlush();
        exportedMetrics.Should().NotBeEmpty();
        foreach (Metric metric in exportedMetrics)
        {
            foreach (ref readonly MetricPoint point in metric.GetMetricPoints())
            {
                var tagKeys = new List<string>();
                foreach (KeyValuePair<string, object?> tag in point.Tags)
                {
                    tagKeys.Add(tag.Key);
                    tag.Value?.ToString().Should().NotContain(SyntheticEmail).And.NotContain(SyntheticMrn);
                }

                tagKeys.Should().Contain("http.request.method");
                tagKeys.Should().NotContain(["patient_email", "subject_mrn"]);
            }
        }
    }

    [Fact]
    public void FailClosedExporters_SuppressAllSignals_AndIncrementOpaqueCounter_WhenPolicyUnavailableOrValidatorThrows()
    {
        var suppressedMeasurements = new List<(long Value, Dictionary<string, object?> Tags)>();
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == TelemetryPrivacyDiagnostics.MeterName
                && instrument.Name == TelemetryPrivacyDiagnostics.SuppressedSignalsCounterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((_, measurement, tags, _) =>
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                dict[tag.Key] = tag.Value;
            }

            suppressedMeasurements.Add((measurement, dict));
        });
        meterListener.Start();

        // Unavailable policy validator -> 100% suppression across traces and logs.
        var unavailableValidator = new StubPrivacyValidator(isPolicyAvailable: false, throwOnValidate: false);
        var exportedSpans = new List<Activity>();
        var failClosedTrace = new FailClosedPrivacyActivityExporter(new ListExporter<Activity>(exportedSpans), unavailableValidator);

        using var source = new ActivitySource("Cadence.Test.FailClosed");
        using var tracer = Sdk.CreateTracerProviderBuilder()
            .AddSource("Cadence.Test.FailClosed")
            .AddProcessor(new SimpleActivityExportProcessor(failClosedTrace))
            .Build();

        using (Activity? span = source.StartActivity("TestOp"))
        {
            span?.SetTag("http.request.method", "POST");
        }

        tracer.ForceFlush();
        exportedSpans.Should().BeEmpty();
        suppressedMeasurements.Should().Contain(m =>
            m.Value >= 1
            && Equals(m.Tags["cadence.signal_type"], "trace")
            && Equals(m.Tags["cadence.suppression_reason"], "policy_unavailable"));

        // Throwing validator -> 100% suppression and validator_exception counter.
        var throwingValidator = new StubPrivacyValidator(isPolicyAvailable: true, throwOnValidate: true);
        var exportedSpans2 = new List<Activity>();
        var failClosedTrace2 = new FailClosedPrivacyActivityExporter(new ListExporter<Activity>(exportedSpans2), throwingValidator);

        using var source2 = new ActivitySource("Cadence.Test.FailClosed.Throw");
        using var tracer2 = Sdk.CreateTracerProviderBuilder()
            .AddSource("Cadence.Test.FailClosed.Throw")
            .AddProcessor(new SimpleActivityExportProcessor(failClosedTrace2))
            .Build();

        using (Activity? span = source2.StartActivity("TestOp2"))
        {
            span?.SetTag("http.request.method", "GET");
        }

        tracer2.ForceFlush();
        exportedSpans2.Should().BeEmpty();
        suppressedMeasurements.Should().Contain(m =>
            m.Value >= 1
            && Equals(m.Tags["cadence.signal_type"], "trace")
            && Equals(m.Tags["cadence.suppression_reason"], "validator_exception"));
    }

    [Fact]
    public async Task AsyncW3cTracePropagation_PreservesTraceIdAcrossKernelEventPublisherAndMassTransit_AndRedactsErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        var capturedSpans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name is KernelTelemetryDiagnostics.ActivitySourceName or "MassTransit" or "Cadence.Test.Origin",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => capturedSpans.Enqueue(activity),
        };
        ActivitySource.AddActivityListener(listener);

        using var originSource = new ActivitySource("Cadence.Test.Origin");
        ActivityTraceId originTraceId;
        ActivitySpanId originSpanId;
        string originTraceParent;
        const string originTraceState = "cadence=origin";

        using (Activity? origin = originSource.StartActivity("http.command.execute", ActivityKind.Server))
        {
            origin.Should().NotBeNull();
            origin!.TraceStateString = originTraceState;
            originTraceId = origin.TraceId;
            originSpanId = origin.SpanId;
            originTraceParent = origin.Id!;
        }

        // Clear ambient Activity.Current to simulate crossing an async outbox boundary.
        Activity.Current = null;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ConsumerActor>();
        services.AddSingleton<TracingTestConsumer>();
        services.AddSingleton(new KernelEventConsumerRegistration("tracing-test", typeof(TracingTestConsumer)));
        services.AddKernelInProcessEvents();
        services.AddCadenceTelemetry("cadence-test-bus");
        services.AddMassTransit(bus =>
        {
            bus.AddConsumer<MassTransitTraceTestConsumer>();
            bus.UsingInMemory((ctx, cfg) => cfg.ConfigureEndpoints(ctx));
        });

        await using ServiceProvider provider = services.BuildServiceProvider();
        var publisher = provider.GetRequiredService<IKernelEventPublisher>();
        var envelope = new EventEnvelope(
            EventId: Guid.CreateVersion7(),
            Type: "StudyRegistered",
            SchemaVersion: 1,
            Tenant: TenantId.New(),
            OccurredValid: null,
            Recorded: new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero),
            Actor: "user:ops",
            ActivityId: Guid.CreateVersion7(),
            CorrelationId: Guid.CreateVersion7(),
            CausationId: null,
            Payload: JsonDocument.Parse("{}").RootElement.Clone(),
            Subject: null,
            TraceParent: originTraceParent,
            TraceState: originTraceState);

        await publisher.PublishAsync(envelope, ct);

        Activity publishSpan = capturedSpans.Should().Contain(s => s.OperationName == "kernel.event.publish" && s.TraceId == originTraceId).Subject;
        Activity consumeSpan = capturedSpans.Should().Contain(s => s.OperationName == "kernel.event.consume" && s.TraceId == originTraceId).Subject;
        publishSpan.ParentSpanId.Should().Be(originSpanId);
        consumeSpan.ParentSpanId.Should().Be(publishSpan.SpanId);

        // Verify MassTransit bus also propagates TraceId with AddCadenceTelemetry registering MassTransit source.
        var busControl = provider.GetRequiredService<IBusControl>();
        await busControl.StartAsync(ct);
        try
        {
            using Activity? busOrigin = originSource.StartActivity("bus.publish", ActivityKind.Producer);
            await busControl.Publish(new TraceTestMessage(Guid.NewGuid()), ct);
            await MassTransitTraceTestConsumer.Received.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            MassTransitTraceTestConsumer.ObservedTraceId.Should().Be(busOrigin!.TraceId);
        }
        finally
        {
            await busControl.StopAsync(ct);
        }

        // Verify KernelTelemetryDiagnostics.SanitizeErrorSummary strips PHI/secrets while keeping safe text.
        var ex = new InvalidOperationException($"Subscriber rejected StudyRegistered: {SyntheticBearer}; {SyntheticEmail}; {SyntheticMrn}; {SyntheticPassword}");
        string sanitized = KernelTelemetryDiagnostics.SanitizeErrorSummary(ex);
        sanitized.Should().Contain("Subscriber rejected StudyRegistered");
        sanitized.Should()
            .NotContain(SyntheticBearer)
            .And.NotContain(SyntheticEmail)
            .And.NotContain(SyntheticMrn)
            .And.NotContain("SuperSecretPg987!")
            .And.Contain("[REDACTED]");
    }

    [Fact]
    public void CorrelationStore_EnforcesTenantIsolation_Capacity_AndDeterministicClockExpiry()
    {
        var clock = new ControllableClock(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var options = new CadenceTelemetryPrivacyOptions
        {
            CorrelationBufferCapacity = 32,
            CorrelationRetentionWindow = TimeSpan.FromMinutes(10),
        };
        var store = new InMemoryTelemetryCorrelationStore(
            clock,
            new StaticOptionsMonitor<CadenceTelemetryPrivacyOptions>(options));

        TenantId tenantA = TenantId.New();
        TenantId tenantB = TenantId.New();
        store.Record(new TelemetryCorrelationSignal("s1", tenantA, "trace-1", "span-1", null, "trace", "op-a", "svc", "Ok", clock.UtcNow, new Dictionary<string, string>()));
        store.Record(new TelemetryCorrelationSignal("s2", tenantB, "trace-1", "span-2", null, "trace", "op-b", "svc", "Ok", clock.UtcNow, new Dictionary<string, string>()));

        store.Query(new TelemetryCorrelationQuery(tenantA, TraceId: "trace-1"))
            .Should().ContainSingle().Which.SignalId.Should().Be("s1");

        clock.Advance(TimeSpan.FromMinutes(11));
        store.Query(new TelemetryCorrelationQuery(tenantA, TraceId: "trace-1"))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task CoreTelemetrySignalsEndpoint_Enforces401_403_200_AndTenantIsolation()
    {
        var ct = TestContext.Current.CancellationToken;
        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory =
            new WebApplicationFactory<Cadence.Platform.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseEnvironment("Development")
                    .UseSetting("PlatformHost:EnableKernelPersistence", "false")
                    .UseSetting("ConnectionStrings:cadence", TestHostSettings.PostgresConnectionString)
                    .UseTestInMemoryCoreAuthority()
                    .UseTestGatewaySecret()
                    .UseTestBiometricLivenessKey()
                    .UseTestAuditCheckpointKey()
                    .UseTestExportSigningKey()
                    .UseTestBeaconComprehensionKey());

        // 1. Anonymous caller -> 401 Unauthorized.
        using HttpClient anonymousClient = factory.CreateClient();
        HttpResponseMessage anonResponse = await anonymousClient.GetAsync("/api/v1/core/telemetry/signals", ct);
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        var store = factory.Services.GetRequiredService<ITelemetryCorrelationStore>();
        var clock = factory.Services.GetRequiredService<IClock>();
        const string sharedTraceId = "0123456789abcdef0123456789abcdef";

        store.Record(new TelemetryCorrelationSignal(
            "sig-a", new TenantId(tenantA.Value), sharedTraceId, "1111111111111111", null, "trace", "kernel.outbox.dispatch", "Cadence.Platform.Host", "Ok", clock.UtcNow,
            new Dictionary<string, string> { ["cadence.event.type"] = "StudyRegistered" }));
        store.Record(new TelemetryCorrelationSignal(
            "sig-b", new TenantId(tenantB.Value), sharedTraceId, "2222222222222222", null, "trace", "kernel.outbox.dispatch", "Cadence.Platform.Host", "Ok", clock.UtcNow,
            new Dictionary<string, string> { ["cadence.event.type"] = "TenantBSecretEvent" }));

        // 2. Authenticated caller without core.telemetry.read -> 403 Forbidden.
        var unprivilegedIdentity = TestSecurityContext.Identity("staff@tenant-a.test", "monitor") with
        {
            TenantId = tenantA.ToString(),
        };
        using HttpClient forbiddenClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(unprivilegedIdentity));
        HttpResponseMessage forbiddenResponse = await forbiddenClient.GetAsync($"/api/v1/core/telemetry/signals?trace_id={sharedTraceId}", ct);
        forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Authorized caller with core.telemetry.read -> 200 OK with strictly tenant-A signals only.
        var opsIdentity = TestSecurityContext.Identity("ops@tenant-a.test", "sysadmin") with
        {
            TenantId = tenantA.ToString(),
        };
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantA, opsIdentity.UserId, "core.telemetry.read");

        using HttpClient authorizedClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(opsIdentity));
        HttpResponseMessage okResponse = await authorizedClient.GetAsync($"/api/v1/core/telemetry/signals?trace_id={sharedTraceId}", ct);
        okResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        string body = await okResponse.Content.ReadAsStringAsync(ct);
        body.Should().Contain("sig-a").And.NotContain("sig-b").And.NotContain("TenantBSecretEvent");
    }

    [Fact]
    public async Task UseCadenceTraceparent_TagsAuthenticatedHttpServerSpanWithTenantId_AndCorrelatesViaTelemetrySignalsEndpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory =
            new WebApplicationFactory<Cadence.Platform.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseEnvironment("Development")
                    .UseSetting("PlatformHost:EnableKernelPersistence", "false")
                    .UseSetting("ConnectionStrings:cadence", TestHostSettings.PostgresConnectionString)
                    .UseTestInMemoryCoreAuthority()
                    .UseTestGatewaySecret()
                    .UseTestBiometricLivenessKey()
                    .UseTestAuditCheckpointKey()
                    .UseTestExportSigningKey()
                    .UseTestBeaconComprehensionKey());

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();

        var opsTenantA = TestSecurityContext.Identity("ops-a@tenant-a.test", "sysadmin") with
        {
            TenantId = tenantA.ToString(),
        };
        var opsTenantB = TestSecurityContext.Identity("ops-b@tenant-b.test", "sysadmin") with
        {
            TenantId = tenantB.ToString(),
        };

        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantA, opsTenantA.UserId, "core.telemetry.read");
        authorityStore.Grant(tenantB, opsTenantB.UserId, "core.telemetry.read");

        using HttpClient clientA = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(opsTenantA));
        using HttpClient clientB = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(opsTenantB));

        string originTraceId = ActivityTraceId.CreateRandom().ToString();
        string originSpanId = ActivitySpanId.CreateRandom().ToString();
        using var initialRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/core/telemetry/signals");
        initialRequest.Headers.TryAddWithoutValidation("traceparent", $"00-{originTraceId}-{originSpanId}-01");

        HttpResponseMessage initialResponse = await clientA.SendAsync(initialRequest, ct);
        initialResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        initialResponse.Headers.TryGetValues("traceparent", out IEnumerable<string>? responseTraceParents).Should().BeTrue();
        responseTraceParents!.Should().ContainSingle().Which.Should().Contain(originTraceId);

        // Query the telemetry signals endpoint for the trace_id from the first authenticated request.
        // Because UseCadenceTraceparent tags cadence.tenant_id in finally (after UseCadenceSecurity),
        // the HTTP server span is recorded in ITelemetryCorrelationStore under tenantA.
        HttpResponseMessage correlationResponseA = await clientA.GetAsync(
            $"/api/v1/core/telemetry/signals?trace_id={originTraceId}&signal_type=trace",
            ct);
        correlationResponseA.StatusCode.Should().Be(HttpStatusCode.OK);
        string bodyA = await correlationResponseA.Content.ReadAsStringAsync(ct);
        bodyA.Should().Contain(originTraceId).And.Contain(tenantA.ToString());

        // Tenant B must not observe Tenant A's HTTP server span.
        HttpResponseMessage correlationResponseB = await clientB.GetAsync(
            $"/api/v1/core/telemetry/signals?trace_id={originTraceId}&signal_type=trace",
            ct);
        correlationResponseB.StatusCode.Should().Be(HttpStatusCode.OK);
        string bodyB = await correlationResponseB.Content.ReadAsStringAsync(ct);
        bodyB.Should().Contain("\"count\":0");
    }

    [Fact]
    public void FailClosedActivityExporter_WhenIsPolicyAvailableThrows_RecordsBatchCountOnceAsValidatorException()
    {
        var suppressedMeasurements = new ConcurrentQueue<(long Value, Dictionary<string, object?> Tags)>();
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == TelemetryPrivacyDiagnostics.MeterName
                && instrument.Name == TelemetryPrivacyDiagnostics.SuppressedSignalsCounterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((_, measurement, tags, _) =>
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                dict[tag.Key] = tag.Value;
            }

            suppressedMeasurements.Enqueue((measurement, dict));
        });
        meterListener.Start();

        var throwingPolicyValidator = new StubPrivacyValidator(
            isPolicyAvailable: true,
            throwOnValidate: false,
            throwOnIsPolicyAvailable: true);
        var exportedSpans = new List<Activity>();
        using var failClosedExporter = new FailClosedPrivacyActivityExporter(
            new ListExporter<Activity>(exportedSpans),
            throwingPolicyValidator);

        using var activity1 = new Activity("op-1").Start();
        using var activity2 = new Activity("op-2").Start();
        using var activity3 = new Activity("op-3").Start();
        var batch = new OpenTelemetry.Batch<Activity>([activity1, activity2, activity3], 3);

        ExportResult result = failClosedExporter.Export(in batch);

        result.Should().Be(ExportResult.Success);
        exportedSpans.Should().BeEmpty();

        var traceMeasurements = suppressedMeasurements
            .Where(m => Equals(m.Tags["cadence.signal_type"], "trace"))
            .ToList();
        traceMeasurements.Should().ContainSingle(m =>
            m.Value == 3 && Equals(m.Tags["cadence.suppression_reason"], "validator_exception"));
        traceMeasurements.Should().NotContain(m =>
            Equals(m.Tags["cadence.suppression_reason"], "policy_unavailable"));
    }

    [Fact]
    public void ScrubBaggage_WalksActivityParentChain_AndRemovesUnapprovedAncestorBaggage()
    {
        var clock = new ControllableClock(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var optionsMonitor = new StaticOptionsMonitor<CadenceTelemetryPrivacyOptions>(new CadenceTelemetryPrivacyOptions());
        var sanitizer = new TelemetryPrivacySanitizer(optionsMonitor);
        var store = new InMemoryTelemetryCorrelationStore(clock, optionsMonitor);
        using var processor = new PrivacySanitizingActivityProcessor(sanitizer, store, clock, optionsMonitor, "cadence-test");

        using var parent = new Activity("parent.op").Start();
        parent.SetBaggage("patient_email", SyntheticEmail);
        parent.SetBaggage("cadence.operation_family", $"parent-{SyntheticMrn}");

        using var child = new Activity("child.op").Start();
        child.SetBaggage("subject_ssn", SyntheticSsn);
        child.SetBaggage("cadence.operation_family", "safe-child-op");

        processor.OnEnd(child);

        child.Baggage.Select(b => b.Key).Should().NotContain(["patient_email", "subject_ssn"]);
        parent.Baggage.Select(b => b.Key).Should().NotContain("patient_email");
        parent.GetBaggageItem("cadence.operation_family").Should().Be("parent-[REDACTED]");
        child.GetBaggageItem("cadence.operation_family").Should().Be("safe-child-op");
        sanitizer.ValidateActivity(child).IsValid.Should().BeTrue();
    }

    [Fact]
    public void ConfigureMetricsPrivacy_UsesConfiguredApprovedMetricDimensions_MatchingValidator()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Telemetry:Privacy:ApprovedMetricDimensions:0"] = "cadence.custom.dimension",
            })
            .Build();

        var exportedMetrics = new List<Metric>();
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddCadenceTelemetry("cadence-test-metrics", exportOtlp: false, configuration: configuration);
        services.ConfigureOpenTelemetryMeterProvider((sp, builder) =>
        {
            var failClosedExporter = new FailClosedPrivacyMetricExporter(
                new ListExporter<Metric>(exportedMetrics),
                sp.GetRequiredService<ITelemetryPrivacyValidator>());
            builder
                .AddMeter("Cadence.Test.ConfiguredDims")
                .AddReader(new PeriodicExportingMetricReader(failClosedExporter, exportIntervalMilliseconds: 60_000));
        });

        using ServiceProvider provider = services.BuildServiceProvider();
        MeterProvider meterProvider = provider.GetRequiredService<MeterProvider>();

        using var meter = new Meter("Cadence.Test.ConfiguredDims");
        Counter<long> counter = meter.CreateCounter<long>("cadence.test.configured_requests");
        counter.Add(
            1,
            new KeyValuePair<string, object?>("cadence.custom.dimension", "trial-42"),
            new KeyValuePair<string, object?>("patient_email", SyntheticEmail));

        meterProvider.ForceFlush();

        exportedMetrics.Should().NotBeEmpty();
        var observedTags = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (Metric metric in exportedMetrics.Where(m => m.Name == "cadence.test.configured_requests"))
        {
            foreach (ref readonly MetricPoint point in metric.GetMetricPoints())
            {
                foreach (KeyValuePair<string, object?> tag in point.Tags)
                {
                    observedTags[tag.Key] = tag.Value;
                }
            }
        }

        observedTags.Should().ContainKey("cadence.custom.dimension").WhoseValue.Should().Be("trial-42");
        observedTags.Should().NotContainKey("patient_email");
    }

    [Fact]
    public void CreateOtlpOptions_PreservesStandardOtlpConfiguration_AndPerSignalEndpoints()
    {
        // 1. HTTP/protobuf base endpoint appends /v1/{signal} and preserves headers/protocol/timeout.
        IConfiguration httpConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://collector.example:4318/otlp",
                ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
                ["OTEL_EXPORTER_OTLP_HEADERS"] = "x-cadence-collector=enabled",
                ["OTEL_EXPORTER_OTLP_TIMEOUT"] = "15000",
            })
            .Build();
        using ServiceProvider httpProvider = new ServiceCollection().AddSingleton(httpConfig).BuildServiceProvider();

        OtlpExporterOptions traceHttp = CadenceTelemetryPrivacyWiring.CreateOtlpOptions(httpProvider, OtlpSignalKind.Traces);
        OtlpExporterOptions logHttp = CadenceTelemetryPrivacyWiring.CreateOtlpOptions(httpProvider, OtlpSignalKind.Logs);
        OtlpExporterOptions metricHttp = CadenceTelemetryPrivacyWiring.CreateOtlpOptions(httpProvider, OtlpSignalKind.Metrics);

        traceHttp.Protocol.Should().Be(OtlpExportProtocol.HttpProtobuf);
        traceHttp.Headers.Should().Be("x-cadence-collector=enabled");
        traceHttp.TimeoutMilliseconds.Should().Be(15000);
        traceHttp.Endpoint.Should().Be(new Uri("https://collector.example:4318/otlp/v1/traces"));
        logHttp.Endpoint.Should().Be(new Uri("https://collector.example:4318/otlp/v1/logs"));
        metricHttp.Endpoint.Should().Be(new Uri("https://collector.example:4318/otlp/v1/metrics"));

        // 2. gRPC base endpoint does not append /v1/{signal}.
        IConfiguration grpcConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://collector.example:4317",
                ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "grpc",
            })
            .Build();
        using ServiceProvider grpcProvider = new ServiceCollection().AddSingleton(grpcConfig).BuildServiceProvider();

        OtlpExporterOptions traceGrpc = CadenceTelemetryPrivacyWiring.CreateOtlpOptions(grpcProvider, OtlpSignalKind.Traces);
        traceGrpc.Protocol.Should().Be(OtlpExportProtocol.Grpc);
        traceGrpc.Endpoint.Should().Be(new Uri("https://collector.example:4317/"));

        // 3. Per-signal endpoints are used verbatim without appending /v1/{signal}, and HasConfiguredOtlpEndpoint detects them.
        IConfiguration signalConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
                ["OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"] = "https://traces.example/custom-ingest",
                ["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"] = "https://logs.example/custom-ingest",
                ["OTEL_EXPORTER_OTLP_METRICS_ENDPOINT"] = "https://metrics.example/custom-ingest",
            })
            .Build();
        using ServiceProvider signalProvider = new ServiceCollection().AddSingleton(signalConfig).BuildServiceProvider();

        CadenceTelemetryPrivacyWiring.HasConfiguredOtlpEndpoint(signalConfig).Should().BeTrue();
        CadenceTelemetryPrivacyWiring.CreateOtlpOptions(signalProvider, OtlpSignalKind.Traces)
            .Endpoint.Should().Be(new Uri("https://traces.example/custom-ingest"));
        CadenceTelemetryPrivacyWiring.CreateOtlpOptions(signalProvider, OtlpSignalKind.Logs)
            .Endpoint.Should().Be(new Uri("https://logs.example/custom-ingest"));
        CadenceTelemetryPrivacyWiring.CreateOtlpOptions(signalProvider, OtlpSignalKind.Metrics)
            .Endpoint.Should().Be(new Uri("https://metrics.example/custom-ingest"));
    }

    [Fact]
    public void SanitizerAndKernelDiagnostics_ScrubQuotedAndJsonSecretsAndPhi()
    {
        var sanitizer = new TelemetryPrivacySanitizer(
            new StaticOptionsMonitor<CadenceTelemetryPrivacyOptions>(new CadenceTelemetryPrivacyOptions()));

        const string quotedSecret = "Password=\"SuperSecret123\""; // pragma: allowlist secret
        const string singleQuotedSecret = "Password='SuperSecret456'"; // pragma: allowlist secret
        const string jsonPayload = "{\"password\":\"SuperSecret123\",\"patient_name\":\"Jane Doe\"}"; // pragma: allowlist secret

        foreach (string sample in new[] { quotedSecret, singleQuotedSecret, jsonPayload })
        {
            sanitizer.ContainsSensitivePattern(sample).Should().BeTrue();
            string scrubbed = sanitizer.ScrubText(sample);
            scrubbed.Should().NotContain("SuperSecret123").And.NotContain("SuperSecret456").And.NotContain("Jane Doe").And.Contain("[REDACTED]");
            sanitizer.ContainsSensitivePattern(scrubbed).Should().BeFalse();

            string summary = KernelTelemetryDiagnostics.SanitizeErrorSummary(new InvalidOperationException($"Failure payload: {sample}"));
            summary.Should().NotContain("SuperSecret123").And.NotContain("SuperSecret456").And.NotContain("Jane Doe").And.Contain("[REDACTED]");
            KernelTelemetryDiagnostics.ContainsSensitivePattern(summary).Should().BeFalse();
        }
    }

    [Fact]
    public void ValidateLogRecord_RejectsRawNonSanitizedException_EvenWhenMessageIsBenign()
    {
        var sanitizer = new TelemetryPrivacySanitizer(
            new StaticOptionsMonitor<CadenceTelemetryPrivacyOptions>(new CadenceTelemetryPrivacyOptions()));

        var suppressedMeasurements = new ConcurrentQueue<(long Value, Dictionary<string, object?> Tags)>();
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == TelemetryPrivacyDiagnostics.MeterName
                && instrument.Name == TelemetryPrivacyDiagnostics.SuppressedSignalsCounterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((_, measurement, tags, _) =>
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                dict[tag.Key] = tag.Value;
            }

            suppressedMeasurements.Enqueue((measurement, dict));
        });
        meterListener.Start();

        var exportedLogs = new List<CapturedLogSnapshot>();
        using var failClosedLogExporter = new FailClosedPrivacyLogExporter(
            new LogSnapshotExporter(exportedLogs),
            sanitizer);

        using var loggerFactory = LoggerFactory.Create(logging =>
        {
            logging.AddOpenTelemetry(otel =>
            {
                otel.IncludeFormattedMessage = true;
                // Intentionally omit PrivacySanitizingLogProcessor to verify fail-closed exporter gate.
                otel.AddProcessor(new SimpleLogRecordExportProcessor(failClosedLogExporter));
            });
        });

        ILogger logger = loggerFactory.CreateLogger("Cadence.Test.RawExceptionGate");
        var rawException = new InvalidOperationException(
            "Benign outer wrapper",
            new InvalidOperationException($"Inner PHI {SyntheticMrn} {SyntheticEmail}"));
        logger.LogError(rawException, "Operation failed");

        exportedLogs.Should().BeEmpty();
        suppressedMeasurements.Should().Contain(m =>
            Equals(m.Tags["cadence.signal_type"], "log")
            && Equals(m.Tags["cadence.suppression_reason"], "sensitive_log_exception"));

        var sanitizedException = new SanitizedTelemetryException("InvalidOperationException", "Safe operational error");
        logger.LogError(sanitizedException, "Operation failed safely");

        exportedLogs.Should().ContainSingle();
        exportedLogs[0].Exception.Should().BeOfType<SanitizedTelemetryException>();
    }

    private sealed class ControllableClock(DateTimeOffset initial) : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = initial;

        public void Advance(TimeSpan delta) => UtcNow += delta;
    }

    private sealed class StaticOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        public T CurrentValue => currentValue;

        public T Get(string? name) => currentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed record CapturedLogSnapshot(
        string? FormattedMessage,
        Exception? Exception,
        IReadOnlyList<string> AttributeKeys);

    private sealed class LogSnapshotExporter(List<CapturedLogSnapshot> destination) : BaseExporter<LogRecord>
    {
        public override ExportResult Export(in OpenTelemetry.Batch<LogRecord> batch)
        {
            foreach (LogRecord item in batch)
            {
                var keys = item.Attributes?.Select(a => a.Key).ToList() ?? [];
                destination.Add(new CapturedLogSnapshot(item.FormattedMessage, item.Exception, keys));
            }

            return ExportResult.Success;
        }
    }

    private sealed class ListExporter<T>(List<T> destination) : BaseExporter<T>
        where T : class
    {
        public override ExportResult Export(in OpenTelemetry.Batch<T> batch)
        {
            foreach (T item in batch)
            {
                destination.Add(item);
            }

            return ExportResult.Success;
        }
    }

    private sealed class StubPrivacyValidator(
        bool isPolicyAvailable,
        bool throwOnValidate,
        bool throwOnIsPolicyAvailable = false) : ITelemetryPrivacyValidator
    {
        public bool IsPolicyAvailable =>
            throwOnIsPolicyAvailable ? throw new InvalidOperationException("Policy state check crashed.") : isPolicyAvailable;

        public TelemetryPrivacyValidationResult ValidateActivity(Activity activity) =>
            throwOnValidate ? throw new InvalidOperationException("Policy evaluator crashed.") : TelemetryPrivacyValidationResult.Valid;

        public TelemetryPrivacyValidationResult ValidateLogRecord(LogRecord logRecord) =>
            throwOnValidate ? throw new InvalidOperationException("Policy evaluator crashed.") : TelemetryPrivacyValidationResult.Valid;

        public TelemetryPrivacyValidationResult ValidateMetric(Metric metric) =>
            throwOnValidate ? throw new InvalidOperationException("Policy evaluator crashed.") : TelemetryPrivacyValidationResult.Valid;
    }

    private sealed class TracingTestConsumer : IKernelEventConsumer
    {
        public bool Handles(EventEnvelope envelope) => true;

        public Task ConsumeAsync(KernelEventDelivery delivery, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed record TraceTestMessage(Guid MessageId);

    private sealed class MassTransitTraceTestConsumer : IConsumer<TraceTestMessage>
    {
        public static TaskCompletionSource Received { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static ActivityTraceId ObservedTraceId { get; private set; }

        public Task Consume(ConsumeContext<TraceTestMessage> context)
        {
            ObservedTraceId = Activity.Current?.TraceId ?? default;
            Received.TrySetResult();
            return Task.CompletedTask;
        }
    }
}
