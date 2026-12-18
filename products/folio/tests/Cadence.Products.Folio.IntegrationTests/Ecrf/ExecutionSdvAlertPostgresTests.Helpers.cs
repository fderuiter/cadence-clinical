using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

public sealed partial class ExecutionSdvAlertPostgresTests
{
    private async Task<(string Code, TenantId Tenant, StudyId Study, string StudyCode, EnrollmentId Enrollment, Guid Form, Guid SystolicObs, Guid DiastolicObs)> SeedAsync(
        CancellationToken ct)
    {
        fixture.Clock.Set(SystemClock.Instance.UtcNow.AddHours(-2));
        var code = $"T-SDV-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, code, "Execution SDV alerts tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        var studyCode = await GetStudyCodeAsync(tenant, study, ct);
        var version = await _scenario.EffectiveVersionAsync(tenant, study, ct);
        var studySite = await _scenario.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.ScreenAsync(tenant, studySite, ct);

        await GrantAsync(
            tenant,
            [
                (Actor.Person(Crc), ["collection.open", "collection.record", "observation.correct"], AuthorityScope.StudySite(studySite)),
                (Actor.Person(Monitor), ["observation.verify", "assertion.retract", "execution.query.raise", "execution.query.manage"], AuthorityScope.Study(study)),
                (Actor.ServiceAccount("execution-forms"), ["execution.form.open"], AuthorityScope.Tenant()),
                (Actor.ServiceAccount("execution-queries"), ["observation.query", "observation.query.answer", "assertion.retract"], AuthorityScope.Tenant()),
                (Actor.ServiceAccount(AlertMonitorOnVerifiedObservationCorrected.Name), ["execution.query.manage"], AuthorityScope.Tenant()),
            ],
            ct);

        var subject = new FolioEcrfScenario.Subject(tenant, study, studySite, enrollment);
        var opened = await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
        var saved = await _scenario.OkAsync(
            Save(new Form(subject, version, opened.CollectionInstanceId), Value(Systolic, Mmhg(120)), Value(Diastolic, Mmhg(80))), ct);
        var sbp = saved.Values.Single(v => v.ItemId == Systolic).ObservationId.Value;
        var dbp = saved.Values.Single(v => v.ItemId == Diastolic).ObservationId.Value;
        return (code, tenant, study, studyCode, enrollment, opened.CollectionInstanceId.Value, sbp, dbp);
    }

    private async Task<string> GetStudyCodeAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(tenant);
        return await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.StudyCode).SingleAsync(ct);
    }

    private Task<ConceptRef> DefineConceptAsync(TenantId tenant, string preferredLabel, CancellationToken ct) =>
        _scenario.OkAsync(
            new DefineConcept(
                tenant,
                ConceptId.New(),
                ConceptOrigin.Sponsor,
                null,
                ConceptKind.BiomedicalConcept,
                preferredLabel,
                $"{preferredLabel}.",
                FolioEcrfScenario.Key(),
                "Defined test concept"),
            ct);

    private async Task<ProtocolVersionId> MakeEffectiveAsync(TenantId tenant, StudyId study, ProtocolDesign design, CancellationToken ct)
    {
        var version = ProtocolVersionId.New();
        var draft = await _scenario.CreateDraftAsync(tenant, study, version, ct, ProtocolDesignDocument.Write(design));
        draft.IsSuccess.Should().BeTrue(draft.Error?.Message);
        var inReview = await _scenario.OkAsync(new SubmitProtocolVersionForReview(tenant, version, FolioEcrfScenario.Key(), "Ready for review"), ct);
        var signature = await _scenario.OkAsync(
            _scenario.AttestCommand(tenant, AttestationMeaning.Approved, FolioEcrfScenario.Target(inReview)), ct);
        await _scenario.OkAsync(new ApproveProtocolVersion(tenant, version, signature, FolioEcrfScenario.Key(), "Approved protocol"), ct);

        var effectivity = EffectivityId.New();
        await _scenario.OkAsync(
            new DeclareEffectivity(tenant, effectivity, version, EffectivityScope.Study(), _scenario.Tick(), FolioEcrfScenario.Key(), "Study-wide"), ct);
        var ethicsBytes = $"ethics-{Guid.NewGuid():N}";
        var ethicsVersion = ArtifactVersionId.New();
        var content = new ArtifactContent(
            ContentHash.OfBytes(Encoding.UTF8.GetBytes(ethicsBytes)),
            ethicsBytes.Length,
            "application/pdf",
            $"blob://evidence/{ethicsBytes}");
        await _scenario.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                ethicsVersion,
                ArtifactKind.EthicsApproval,
                study,
                "Ethics approval",
                content,
                FolioEcrfScenario.Key(),
                "IRB approval"),
            ct);
        await _scenario.OkAsync(
            new ChangeEffectivityStatus(tenant, effectivity, EffectivityStatus.Effective, _scenario.Tick(), [ethicsVersion], FolioEcrfScenario.Key(), "Made effective"),
            ct);
        return version;
    }

    private async Task GrantAsync(TenantId tenant, IEnumerable<(Actor Actor, string[] Capabilities, AuthorityScope Scope)> grants, CancellationToken ct)
    {
        foreach (var (actor, capabilities, scope) in grants)
        {
            foreach (var capability in capabilities)
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), actor, capability, null, scope, _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Appointed to role"),
                    ct);
            }
        }
    }

    private ExecutionModuleDbContext CreateExecutionContext()
    {
        var options = new DbContextOptionsBuilder<ExecutionModuleDbContext>()
            .UseNpgsql(fixture.AdminConnectionString)
            .Options;
        return new ExecutionModuleDbContext(options);
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.AddProvider(_sql);
            })
            .ConfigureTestServices(services =>
            {
                services.AddDeclaredKernelErrorsCheck();
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(fixture.Clock);
                services.RemoveAll<KernelBackgroundOptions>();
                services.AddSingleton(new KernelBackgroundOptions
                {
                    RelayInterval = TimeSpan.FromHours(1),
                    ActivityInterval = TimeSpan.FromHours(1),
                });
                DecorateService<IObservationRecords>(services, inner => new CountingObservationRecords(inner, _probes));
                DecorateService<IKernelReadAccess>(services, inner => new CountingKernelReadAccess(inner, _probes));
            }));
        _host.Server.PreserveExecutionContext = true;
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }

    private static void DecorateService<TService>(IServiceCollection services, Func<TService, TService> wrap)
        where TService : class
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(TService))
            ?? throw new InvalidOperationException($"Service {typeof(TService).Name} is not registered.");
        services.Remove(existing);
        services.Add(ServiceDescriptor.Describe(
            typeof(TService),
            sp =>
            {
                var inner = existing.ImplementationInstance as TService
                    ?? (existing.ImplementationFactory is not null
                        ? (TService)existing.ImplementationFactory(sp)
                        : (TService)ActivatorUtilities.CreateInstance(sp, existing.ImplementationType!));
                return wrap(inner);
            },
            existing.Lifetime));
    }

    private async Task RelayOutboxAsync(TenantId tenant, CancellationToken ct)
    {
        var now = SystemClock.Instance.UtcNow;
        if (now > fixture.Clock.UtcNow)
        {
            fixture.Clock.Set(now);
        }

        for (var pass = 0; pass < 40; pass++)
        {
            await fixture.OutboxRelay.RelayBatchAsync(10_000, ct);
            await using var db = fixture.CreateAdminContext();
            var errors = await db.OutboxMessages
                .Where(m => m.TenantId == tenant && m.LastError != null)
                .Select(m => m.LastError!)
                .ToListAsync(ct);
            errors.Should().BeEmpty(string.Join(" | ", errors));

            var remaining = await db.OutboxMessages
                .AnyAsync(m => m.TenantId == tenant && m.DispatchedAt == null, ct);
            if (!remaining)
            {
                break;
            }

            await Task.Delay(25, ct);
        }
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode expected, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(method, path, reason, body), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected, text);
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? reason, object? body)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Add(FormEndpoints.IdempotencyKeyHeader, FolioEcrfScenario.Key());
        if (reason is not null)
        {
            request.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode(reason));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private sealed class ObservationProbeCounters
    {
        private readonly AsyncLocal<ProbeFrame?> _frame = new();

        public int FindForReaderCalls => _frame.Value?.FindForReaderCalls ?? 0;

        public int FindUnverifiedSdvTargetsCalls => _frame.Value?.FindUnverifiedSdvTargetsCalls ?? 0;

        public int CanUnblindCalls => _frame.Value?.CanUnblindCalls ?? 0;

        public void Reset() => _frame.Value = new ProbeFrame();

        public void RecordFindForReader()
        {
            if (_frame.Value is { } frame)
            {
                Interlocked.Increment(ref frame.FindForReaderCalls);
            }
        }

        public void RecordFindUnverifiedSdvTargets()
        {
            if (_frame.Value is { } frame)
            {
                Interlocked.Increment(ref frame.FindUnverifiedSdvTargetsCalls);
            }
        }

        public void RecordCanUnblind()
        {
            if (_frame.Value is { } frame)
            {
                Interlocked.Increment(ref frame.CanUnblindCalls);
            }
        }

        private sealed class ProbeFrame
        {
            public int FindForReaderCalls;
            public int FindUnverifiedSdvTargetsCalls;
            public int CanUnblindCalls;
        }
    }

    private sealed class CountingObservationRecords(IObservationRecords inner, ObservationProbeCounters counters) : IObservationRecords
    {
        public Task<ObservationRecord?> FindAsync(TenantId tenant, ObservationId observation, CancellationToken cancellationToken) =>
            inner.FindAsync(tenant, observation, cancellationToken);

        public Task<ObservationRecord?> FindForReaderAsync(
            TenantId tenant, ObservationId observation, bool unblinded, CancellationToken cancellationToken)
        {
            counters.RecordFindForReader();
            return inner.FindForReaderAsync(tenant, observation, unblinded, cancellationToken);
        }

        public Task<ObservationRecord?> FindForReaderAsync(
            TenantId tenant,
            ObservationId observation,
            Func<EnrollmentId, CancellationToken, ValueTask<bool>> canUnblindAsync,
            CancellationToken cancellationToken)
        {
            counters.RecordFindForReader();
            return inner.FindForReaderAsync(tenant, observation, canUnblindAsync, cancellationToken);
        }

        public Task<ObservationRecord?> FindForReaderAsync(TenantId tenant, ObservationId observation, CancellationToken cancellationToken)
        {
            counters.RecordFindForReader();
            return inner.FindForReaderAsync(tenant, observation, cancellationToken);
        }

        public Task<IReadOnlyDictionary<ObservationId, ObservationSdvAlertTarget>> FindUnverifiedSdvTargetsAsync(
            TenantId tenant,
            IReadOnlyCollection<ObservationId> observations,
            Func<EnrollmentId, CancellationToken, ValueTask<bool>> canUnblindAsync,
            CancellationToken cancellationToken = default)
        {
            counters.RecordFindUnverifiedSdvTargets();
            return inner.FindUnverifiedSdvTargetsAsync(tenant, observations, canUnblindAsync, cancellationToken);
        }
    }

    private sealed class CountingKernelReadAccess(IKernelReadAccess inner, ObservationProbeCounters counters) : IKernelReadAccess
    {
        public ValueTask<bool> CanSeeAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            inner.CanSeeAsync(tenant, node, cancellationToken);

        public ValueTask<MaskReason?> MaskForAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            inner.MaskForAsync(tenant, node, cancellationToken);

        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            inner.MaskAsync(tenant, nodes, cancellationToken);

        public ValueTask<IReadOnlySet<NodeRef>> FilterVisibleAsync(
            TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            inner.FilterVisibleAsync(tenant, nodes, cancellationToken);

        public ValueTask<bool> CoversScopeAsync(TenantId tenant, NodeRef scope, CancellationToken cancellationToken) =>
            inner.CoversScopeAsync(tenant, scope, cancellationToken);

        public ValueTask<bool> CanExerciseAsync(
            TenantId tenant, Capability capability, NodeRef resource, CancellationToken cancellationToken) =>
            inner.CanExerciseAsync(tenant, capability, resource, cancellationToken);

        public ValueTask<bool> CanUnblindAsync(TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken)
        {
            counters.RecordCanUnblind();
            return inner.CanUnblindAsync(tenant, enrollment, cancellationToken);
        }

        public ValueTask<IReadOnlySet<EnrollmentId>> CanUnblindManyAsync(
            TenantId tenant, IReadOnlyCollection<EnrollmentId> enrollments, CancellationToken cancellationToken) =>
            inner.CanUnblindManyAsync(tenant, enrollments, cancellationToken);
    }
}
