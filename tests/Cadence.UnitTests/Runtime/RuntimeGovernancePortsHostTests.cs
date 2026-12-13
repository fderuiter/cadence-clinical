using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.References;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Host-level tests verifying that every BC-07 runtime governance port registered in DI
/// (<see cref="IConfigurationActivationGuard"/>, <see cref="IDestructiveDispositionGuard"/>,
/// <see cref="IReleasePromotionLedger"/>, <see cref="IOperationalIncidentLog"/>, and
/// <see cref="Cadence.Telemetry.IAlertPayloadRedactor"/>) has a real production HTTP/health entry point
/// on <c>Cadence.Kernel.Host</c> and records redacted incidents on readiness transitions, admission rejections,
/// and operator requalification (<c>CORE-FEAT-751</c>, <c>CORE-FEAT-752</c>, <c>CORE-FEAT-756</c>, <c>CORE-FEAT-758</c>).
/// </summary>
public sealed class RuntimeGovernancePortsHostTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 12, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task KernelHost_AllRuntimeGovernancePorts_AreWiredToProductionEndpointsAndRecordRedactedIncidents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = TenantId.New();
        const string tenantCode = "TENANT-GOV-HOST";
        const string operatorSub = "ops-admin-host";
        var clock = new FixedClock(FixedNow);
        var latchStore = new InMemoryOperationFamilyRequalificationLatchStore(clock);
        var probe = new ControllableReadinessProbe();
        var authorityStore = new InMemoryAuthorityStore();
        var incidentLog = new InMemoryIncidentLog();
        var configGuard = new StubConfigurationActivationGuard(clock);
        var promotionLedger = new StubReleasePromotionLedger(clock);
        var dispositionGuard = new StubDestructiveDispositionGuard();
        var tenantDirectory = new FakeTenantDirectory(tenantCode, tenantId);

        authorityStore.AddGrant(CreateGrant(tenantId, Actor.Person(operatorSub), "core.operations.read"));
        authorityStore.AddGrant(CreateGrant(tenantId, Actor.Person(operatorSub), "core.operations.manage"));

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> factory =
            new WebApplicationFactory<Cadence.Kernel.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseTestGatewaySecret()
                    .UseTestBiometricLivenessKey()
                    .UseTestPostgresConnectionString()
                    .UseSetting("RELEASE_TENANT_ID", tenantId.Value.ToString("D"))
                    .ConfigureServices(services =>
                    {
                        services.RemoveAll<IClock>();
                        services.AddSingleton<IClock>(clock);
                        services.RemoveAll<IOperationFamilyRequalificationLatchStore>();
                        services.AddSingleton<IOperationFamilyRequalificationLatchStore>(latchStore);
                        services.RemoveAll<IOperationFamilyReadinessDependency>();
                        services.AddSingleton<IOperationFamilyReadinessDependency>(probe);
                        services.PostConfigure<HealthCheckServiceOptions>(options =>
                        {
                            HealthCheckRegistration? dbCheck = options.Registrations.FirstOrDefault(r => r.Name == "kernel-database");
                            if (dbCheck is not null)
                            {
                                options.Registrations.Remove(dbCheck);
                            }
                        });
                        services.RemoveAll<ITenantDirectory>();
                        services.AddSingleton<ITenantDirectory>(tenantDirectory);
                        services.RemoveAll<IAuthorityStore>();
                        services.AddSingleton<IAuthorityStore>(authorityStore);
                        services.RemoveAll<IOperationalIncidentLog>();
                        services.AddSingleton<IOperationalIncidentLog>(incidentLog);
                        services.RemoveAll<IConfigurationActivationGuard>();
                        services.AddSingleton<IConfigurationActivationGuard>(configGuard);
                        services.RemoveAll<IReleasePromotionLedger>();
                        services.AddSingleton<IReleasePromotionLedger>(promotionLedger);
                        services.RemoveAll<IDestructiveDispositionGuard>();
                        services.AddSingleton<IDestructiveDispositionGuard>(dispositionGuard);
                    }));

        using HttpClient client = factory.CreateSignedClient(
            new GatewayIdentity(operatorSub, ["sysadmin"], [], TenantId: tenantCode));

        // 1. Healthy baseline on /healthz/ready, then inject failure with synthetic secret & email in reason.
        (await client.GetAsync("/healthz/ready", ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        probe.SetState(false, "Validation fault: Password=synthetic-secret-val email=subject@example.invalid");
        (await client.GetAsync("/healthz/ready", ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // 2. Admission gate rejects write with 503 and resolves tenant code via IKernelTenantResolver to record redacted incident.
        HttpResponseMessage blockedWrite = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-GATED", title = "Blocked write" },
            ct);
        blockedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // 3. Restore probe and requalify via operator endpoint with synthetic email in reason (must be redacted).
        probe.SetState(true, "Healthy");
        HttpResponseMessage requalifyResp = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/requalify",
            new { family = "ClinicalWrite", reason = "Verified by operator@example.invalid" },
            ct);
        requalifyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Health check observes transition back to Ready and records runtime.readiness_recovered.
        (await client.GetAsync("/healthz/ready", ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. GET /api/v1/kernel/operations/incidents returns non-empty list with all transition/gate/requalify categories
        //    and proves IAlertPayloadRedactor scrubbed all synthetic secrets and emails before persistence.
        HttpResponseMessage incidentsResp = await client.GetAsync("/api/v1/kernel/operations/incidents", ct);
        incidentsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string incidentsRaw = await incidentsResp.Content.ReadAsStringAsync(ct);
        incidentsRaw.Should().NotContain("synthetic-secret-val");
        incidentsRaw.Should().NotContain("subject@example.invalid");
        incidentsRaw.Should().NotContain("operator@example.invalid");
        incidentsRaw.Should().Contain("[REDACTED]");

        using JsonDocument doc = JsonDocument.Parse(incidentsRaw);
        List<string?> categories = doc.RootElement
            .GetProperty("incidents")
            .EnumerateArray()
            .Select(e => e.GetProperty("category").GetString())
            .ToList();
        categories.Should().Contain("runtime.readiness_degraded");
        categories.Should().Contain("runtime.admission_rejected");
        categories.Should().Contain("runtime.requalification");
        categories.Should().Contain("runtime.readiness_recovered");

        // 6. IConfigurationActivationGuard wired to POST /api/v1/kernel/operations/config/activate (200 OK & 422).
        HttpResponseMessage cfgOk = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/config/activate",
            new
            {
                revision_id = "cfg-v2",
                environment_name = "production",
                schema_version = "1.0",
                content_sha256 = new string('a', 64),
                secret_bindings = Array.Empty<object>(),
                submitted_by = "spoofed-actor",
                change_reason = "Activate cfg-v2",
            },
            ct);
        cfgOk.StatusCode.Should().Be(HttpStatusCode.OK);
        configGuard.LastSubmittedBy.Should().Be(operatorSub);

        configGuard.ShouldSucceed = false;
        HttpResponseMessage cfgFail = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/config/activate",
            new
            {
                revision_id = "cfg-bad",
                environment_name = "production",
                schema_version = "99.0",
                content_sha256 = new string('a', 64),
                secret_bindings = Array.Empty<object>(),
                submitted_by = operatorSub,
                change_reason = "Bad schema",
            },
            ct);
        cfgFail.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 7. IReleasePromotionLedger wired to POST /api/v1/kernel/operations/releases/promote (200 OK & 409 Conflict).
        var envelope = new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v1");
        string digest = "sha256:" + new string('1', 64);
        string cfgSha = new string('c', 64);
        HttpResponseMessage promoteOk = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/releases/promote",
            new
            {
                release_tag = "v2.5.0",
                image_digest_sha256 = digest,
                config_revision_id = "cfg-v2",
                config_revision_sha256 = cfgSha,
                target_environment = "production",
                envelope = new
                {
                    min_compatible_reader_version = envelope.MinCompatibleReaderVersion,
                    max_writer_version = envelope.MaxWriterVersion,
                    accepted_state_format = envelope.AcceptedStateFormat,
                },
                promoted_by = "spoofed-promoter",
                qualification = new
                {
                    qualification_id = "qual-250",
                    image_digest_sha256 = digest,
                    config_revision_id = "cfg-v2",
                    config_revision_sha256 = cfgSha,
                    target_environment = "production",
                    envelope = new
                    {
                        min_compatible_reader_version = envelope.MinCompatibleReaderVersion,
                        max_writer_version = envelope.MaxWriterVersion,
                        accepted_state_format = envelope.AcceptedStateFormat,
                    },
                    qualified_by = "ci-pipeline",
                    qualified_at_utc = FixedNow,
                },
            },
            ct);
        promoteOk.StatusCode.Should().Be(HttpStatusCode.OK, await promoteOk.Content.ReadAsStringAsync(ct));
        promotionLedger.LastPromotedBy.Should().Be(operatorSub);

        promotionLedger.ShouldSucceed = false;
        HttpResponseMessage promoteDrift = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/releases/promote",
            new
            {
                release_tag = "v2.5.1",
                image_digest_sha256 = "sha256:" + new string('9', 64),
                config_revision_id = "cfg-v2",
                config_revision_sha256 = cfgSha,
                target_environment = "production",
                envelope = new
                {
                    min_compatible_reader_version = envelope.MinCompatibleReaderVersion,
                    max_writer_version = envelope.MaxWriterVersion,
                    accepted_state_format = envelope.AcceptedStateFormat,
                },
                promoted_by = operatorSub,
                qualification = new
                {
                    qualification_id = "qual-250",
                    image_digest_sha256 = digest,
                    config_revision_id = "cfg-v2",
                    config_revision_sha256 = cfgSha,
                    target_environment = "production",
                    envelope = new
                    {
                        min_compatible_reader_version = envelope.MinCompatibleReaderVersion,
                        max_writer_version = envelope.MaxWriterVersion,
                        accepted_state_format = envelope.AcceptedStateFormat,
                    },
                    qualified_by = "ci-pipeline",
                    qualified_at_utc = FixedNow,
                },
            },
            ct);
        promoteDrift.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 8. IDestructiveDispositionGuard wired to POST /api/v1/kernel/operations/disposition/evaluate (403 & 200 OK).
        HttpResponseMessage dispBlocked = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/disposition/evaluate",
            new
            {
                tenant_id = tenantId,
                context = DestructiveResetContext.RoutineStartup,
                target_scope = $"tenant:{tenantId.Value:D}",
                entity_set = "kernel.release_promotions",
                requested_by = "spoofed-caller",
            },
            ct);
        dispBlocked.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        dispositionGuard.LastRequestedBy.Should().Be(operatorSub);

        dispositionGuard.ShouldPermit = true;
        HttpResponseMessage dispAllowed = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/disposition/evaluate",
            new
            {
                tenant_id = tenantId,
                context = DestructiveResetContext.IndependentDispositionWorkflow,
                target_scope = $"tenant:{tenantId.Value:D}",
                entity_set = "kernel.release_promotions",
                requested_by = operatorSub,
            },
            ct);
        dispAllowed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task KernelHost_DispositionEndpoint_RequiresBothApproversToSignThroughTheRealGuard()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = TenantId.New();
        const string tenantCode = "TENANT-DISP-HOST";
        const string primaryApprover = "qa-director-host";
        const string secondaryApprover = "clinical-ops-vp-host";
        const string manifestHash = "sha256:9999999999999999999999999999999999999999999999999999999999999999";
        const string dispositionUrl = "/api/v1/kernel/operations/disposition/evaluate";
        var clock = new FixedClock(FixedNow);
        var authorityStore = new InMemoryAuthorityStore();
        var attestations = new InMemoryAttestationVerifier();
        var legalHolds = new RecordingLegalHoldGuard();
        Guid authorizationId = Guid.NewGuid();

        authorityStore.AddGrant(CreateGrant(tenantId, Actor.Person(primaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability));
        authorityStore.AddGrant(CreateGrant(tenantId, Actor.Person(secondaryApprover), KernelDestructiveDispositionGuard.RequiredDispositionCapability));

        AttestationId primarySignature = attestations.Sign(tenantId, Actor.Person(primaryApprover), authorizationId, manifestHash);
        AttestationId secondarySignature = attestations.Sign(tenantId, Actor.Person(secondaryApprover), authorizationId, manifestHash);
        AttestationId primarySecondSignature = attestations.Sign(tenantId, Actor.Person(primaryApprover), authorizationId, manifestHash);
        AttestationId secondaryOtherDisposition = attestations.Sign(tenantId, Actor.Person(secondaryApprover), Guid.NewGuid(), manifestHash);

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> factory =
            new WebApplicationFactory<Cadence.Kernel.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseTestGatewaySecret()
                    .UseTestBiometricLivenessKey()
                    .UseTestPostgresConnectionString()
                    .UseSetting("RELEASE_TENANT_ID", tenantId.Value.ToString("D"))
                    .ConfigureServices(services =>
                    {
                        services.RemoveAll<IClock>();
                        services.AddSingleton<IClock>(clock);
                        services.RemoveAll<IOperationFamilyRequalificationLatchStore>();
                        services.AddSingleton<IOperationFamilyRequalificationLatchStore>(new InMemoryOperationFamilyRequalificationLatchStore(clock));
                        services.RemoveAll<IOperationFamilyReadinessDependency>();
                        services.AddSingleton<IOperationFamilyReadinessDependency>(new ControllableReadinessProbe());
                        services.PostConfigure<HealthCheckServiceOptions>(options =>
                        {
                            HealthCheckRegistration? dbCheck = options.Registrations.FirstOrDefault(r => r.Name == "kernel-database");
                            if (dbCheck is not null)
                            {
                                options.Registrations.Remove(dbCheck);
                            }
                        });
                        services.RemoveAll<ITenantDirectory>();
                        services.AddSingleton<ITenantDirectory>(new FakeTenantDirectory(tenantCode, tenantId));
                        services.RemoveAll<IOperationalIncidentLog>();
                        services.AddSingleton<IOperationalIncidentLog>(new InMemoryIncidentLog());

                        // The guard itself stays as the host registers it; only its stores are replaced.
                        services.RemoveAll<IAuthorityStore>();
                        services.AddSingleton<IAuthorityStore>(authorityStore);
                        services.RemoveAll<IAttestationVerifier>();
                        services.AddSingleton<IAttestationVerifier>(attestations);
                        services.RemoveAll<ILegalHoldGuard>();
                        services.AddSingleton<ILegalHoldGuard>(legalHolds);
                    }));

        factory.Services.GetRequiredService<IDestructiveDispositionGuard>().Should().BeOfType<KernelDestructiveDispositionGuard>();

        using HttpClient client = factory.CreateSignedClient(
            new GatewayIdentity(primaryApprover, ["sysadmin"], [], TenantId: tenantCode));

        async Task<(HttpStatusCode Status, string? Code)> EvaluateAsync(string secondaryToken)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                dispositionUrl,
                new
                {
                    tenant_id = tenantId,
                    context = DestructiveResetContext.IndependentDispositionWorkflow,
                    target_scope = $"tenant:{tenantId.Value:D}",
                    entity_set = "kernel.release_promotions",
                    requested_by = primaryApprover,
                    authorization = new
                    {
                        authorization_id = authorizationId,
                        tenant_id = tenantId,
                        target_scope = $"tenant:{tenantId.Value:D}",
                        entity_set = "kernel.release_promotions",
                        primary_approver_id = primaryApprover,
                        secondary_approver_id = secondaryApprover,
                        signature_token_id = primarySignature.Value.ToString("D"),
                        secondary_signature_token_id = secondaryToken,
                        signature_manifest_hash = manifestHash,
                        approved_at_utc = FixedNow,
                        reason = "Post-retention archival disposition.",
                    },
                },
                ct);
            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return (response.StatusCode, body.RootElement.GetProperty("code").GetString());
        }

        // The primary approver alone cannot approve: no second signature, a reused token, a second signature the
        // primary made under the colleague's name, or the colleague's signature from another disposition.
        (await EvaluateAsync(string.Empty)).Should().Be((HttpStatusCode.Forbidden, "K.Disposition.AuthorizationIncomplete"));
        (await EvaluateAsync(Guid.NewGuid().ToString("D"))).Should().Be((HttpStatusCode.Forbidden, "K.Disposition.SignatureUnverified"));
        (await EvaluateAsync(primarySignature.Value.ToString("D"))).Should().Be((HttpStatusCode.Forbidden, "K.Disposition.SignatureReused"));
        (await EvaluateAsync(primarySecondSignature.Value.ToString("D"))).Should().Be((HttpStatusCode.Forbidden, "K.Disposition.SignatureUnverified"));
        (await EvaluateAsync(secondaryOtherDisposition.Value.ToString("D"))).Should().Be((HttpStatusCode.Forbidden, "K.Disposition.SignatureUnverified"));

        // Both approvers signed the same manifest for this disposition: approved.
        (await EvaluateAsync(secondarySignature.Value.ToString("D"))).Should().Be((HttpStatusCode.OK, "K.Disposition.Approved"));

        // The same signed authorization cannot approve a second disposition.
        (await EvaluateAsync(secondarySignature.Value.ToString("D"))).Should().Be((HttpStatusCode.Forbidden, "K.Disposition.AuthorizationAlreadyUsed"));

        // Every evaluation, refused or approved, left a disposition decision record, and only one was approved.
        legalHolds.Decisions.Should().HaveCount(7);
        legalHolds.Decisions.Select(d => d.Decision).Should().Equal(
            LegalHoldDecision.BlockedUnconfirmed,
            LegalHoldDecision.BlockedUnconfirmed,
            LegalHoldDecision.BlockedUnconfirmed,
            LegalHoldDecision.BlockedUnconfirmed,
            LegalHoldDecision.BlockedUnconfirmed,
            LegalHoldDecision.Clear,
            LegalHoldDecision.BlockedUnconfirmed);
    }

    private static Grant CreateGrant(TenantId tenantId, Actor holder, string capability)
    {
        CommandResult<Grant> result = Grant.Issue(
            GrantId.New(),
            tenantId,
            holder,
            capability,
            roleId: null,
            AuthorityScope.Tenant(),
            validFrom: FixedNow.AddMinutes(-5),
            validTo: null,
            withGrantOption: false,
            parentGrantId: null,
            issuedBy: Actor.ServiceAccount("platform-admin"),
            recordedAt: FixedNow.AddMinutes(-5));
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class ControllableReadinessProbe : IOperationFamilyReadinessDependency
    {
        private bool _healthy = true;
        private string _reason = "Healthy";

        public string Name => "controllable-host-probe";

        public IReadOnlySet<OperationFamily> AffectedFamilies { get; } =
            new HashSet<OperationFamily> { OperationFamily.ClinicalWrite };

        public void SetState(bool healthy, string reason)
        {
            _healthy = healthy;
            _reason = reason;
        }

        public Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DependencyProbeResult(Name, _healthy, _reason, FixedNow));
    }

    private sealed class FakeTenantDirectory(string expectedCode, TenantId tenantId) : ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(string.Equals(code, expectedCode, StringComparison.OrdinalIgnoreCase)
                ? tenantId
                : (TenantId?)null);
    }

    private sealed class InMemoryAuthorityStore : IAuthorityStore
    {
        private readonly List<Grant> _grants = [];

        public void AddGrant(Grant grant) => _grants.Add(grant);

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>(_grants.Where(g => g.TenantId == tenant && g.Grantee == actor).ToList());

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult(_grants.SingleOrDefault(g => g.TenantId == tenant && g.Id == grant));

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(ScopePath.TenantWide);

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);
    }

    private sealed class InMemoryIncidentLog : IOperationalIncidentLog
    {
        private readonly ConcurrentQueue<OperationalIncidentRecord> _records = new();

        public Task<OperationalIncidentRecord> RecordAsync(OperationalIncidentRecord incident, CancellationToken cancellationToken = default)
        {
            _records.Enqueue(incident);
            return Task.FromResult(incident);
        }

        public Task<IReadOnlyList<OperationalIncidentRecord>> ListAsync(OperationalIncidentQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OperationalIncidentRecord>>(
                _records.Where(r => r.TenantId == query.TenantId).OrderByDescending(r => r.OccurredAtUtc).Take(query.Limit).ToList());
    }

    private sealed class StubConfigurationActivationGuard(IClock clock) : IConfigurationActivationGuard
    {
        public bool ShouldSucceed { get; set; } = true;
        public string? LastSubmittedBy { get; private set; }

        public Task<ConfigurationActivationResult> ActivateAsync(
            TenantId tenantId,
            ConfigurationRevisionCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            LastSubmittedBy = candidate.SubmittedBy;
            _ = clock.UtcNow;
            return Task.FromResult(new ConfigurationActivationResult(
                Succeeded: ShouldSucceed,
                Status: ShouldSucceed ? ConfigurationActivationStatus.Activated : ConfigurationActivationStatus.RejectedCompatibility,
                ActiveRevisionId: ShouldSucceed ? candidate.RevisionId : "cfg-prior",
                CandidateRevisionId: candidate.RevisionId,
                Reason: ShouldSucceed ? "Activated." : "Unsupported schema version.",
                FailedBindings: [],
                AuditRecordId: Guid.NewGuid()));
        }

        public Task<ConfigurationRevisionRecord?> GetActiveRevisionAsync(
            TenantId tenantId,
            string environmentName,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ConfigurationRevisionRecord?>(null);

        public Task<IReadOnlyList<ConfigurationRevisionRecord>> ListHistoryAsync(
            TenantId tenantId,
            string environmentName,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConfigurationRevisionRecord>>([]);
    }

    private sealed class StubReleasePromotionLedger(IClock clock) : IReleasePromotionLedger
    {
        public bool ShouldSucceed { get; set; } = true;
        public string? LastPromotedBy { get; private set; }

        public Task<ReleasePromotionResult> PromoteAsync(
            TenantId tenantId,
            ReleasePromotionRequest request,
            CancellationToken cancellationToken = default)
        {
            LastPromotedBy = request.PromotedBy;
            var record = new ReleasePromotionRecord(
                PromotionId: Guid.NewGuid(),
                TenantId: tenantId,
                ReleaseTag: request.ReleaseTag,
                ImageDigestSha256: request.ImageDigestSha256,
                ConfigRevisionId: request.ConfigRevisionId,
                ConfigRevisionSha256: request.ConfigRevisionSha256,
                TargetEnvironment: request.TargetEnvironment,
                MinCompatibleReaderVersion: request.Envelope.MinCompatibleReaderVersion,
                MaxWriterVersion: request.Envelope.MaxWriterVersion,
                AcceptedStateFormat: request.Envelope.AcceptedStateFormat,
                QualificationId: request.Qualification.QualificationId,
                Status: ShouldSucceed ? "Promoted" : "RejectedDrift",
                ActorId: request.PromotedBy,
                Reason: ShouldSucceed ? "Promoted." : "Post-qualification drift detected.",
                RecordedAtUtc: clock.UtcNow);
            return Task.FromResult(new ReleasePromotionResult(
                ShouldSucceed,
                ShouldSucceed ? "K.Release.Promoted" : "K.Release.PostQualificationDrift",
                record.Reason,
                record));
        }

        public Task<ReleasePromotionRecord?> GetActiveReleaseAsync(
            TenantId tenantId,
            string targetEnvironment,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ReleasePromotionRecord?>(null);

        public Task<IReadOnlyList<ReleasePromotionRecord>> ListHistoryAsync(
            TenantId tenantId,
            string targetEnvironment,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReleasePromotionRecord>>([]);
    }

    private sealed class InMemoryAttestationVerifier : IAttestationVerifier
    {
        private readonly ConcurrentDictionary<(TenantId Tenant, AttestationId Id), Attestation> _store = new();

        public AttestationId Sign(TenantId tenantId, Actor signer, Guid authorizationId, string manifestHash)
        {
            AttestationId id = AttestationId.New();
            CommandResult<Attestation> result = Attestation.Sign(
                id,
                tenantId,
                signer,
                AttestationMeaning.Approved,
                new AttestationTarget(KernelDestructiveDispositionGuard.DispositionAttestationTargetKind, authorizationId, manifestHash),
                FixedNow,
                "mfa.totp",
                FixedNow,
                "Post-retention archival disposition.");
            result.IsSuccess.Should().BeTrue();
            _store[(tenantId, id)] = result.Value!;
            return id;
        }

        public ValueTask<AttestationVerification> VerifyAsync(AttestationRequirement requirement, CancellationToken cancellationToken)
        {
            if (!_store.TryGetValue((requirement.Tenant, requirement.AttestationId), out Attestation? attestation))
            {
                return ValueTask.FromResult(AttestationVerification.Unmet("The attestation does not exist."));
            }

            return ValueTask.FromResult(
                attestation.Mismatch(requirement.Meaning, requirement.Target, requirement.Signer) is { } reason
                    ? AttestationVerification.Unmet(reason)
                    : AttestationVerification.Met);
        }
    }

    private sealed class RecordingLegalHoldGuard : ILegalHoldGuard
    {
        private readonly ConcurrentQueue<DispositionDecisionRecord> _decisions = new();

        public IReadOnlyList<DispositionDecisionRecord> Decisions => [.. _decisions];

        public Task<LegalHoldEvaluation> EvaluateAsync(LegalHoldCheckRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(LegalHoldEvaluation.Clear("No active legal holds."));

        public Task<DispositionDecisionRecord> RecordDispositionDecisionAsync(DispositionDecisionRecord record, CancellationToken cancellationToken = default)
        {
            // Mirrors the primary key on kernel.disposition_decisions, which refuses a repeated decision ID.
            lock (_decisions)
            {
                if (_decisions.Any(d => d.DecisionId == record.DecisionId))
                {
                    throw new DispositionDecisionAlreadyRecordedException(record.DecisionId);
                }

                _decisions.Enqueue(record);
                return Task.FromResult(record);
            }
        }
    }

    private sealed class StubDestructiveDispositionGuard : IDestructiveDispositionGuard
    {
        public bool ShouldPermit { get; set; }
        public string? LastRequestedBy { get; private set; }

        public Task<DestructiveDispositionDecision> EvaluateAsync(
            DestructiveDispositionRequest request,
            CancellationToken cancellationToken = default)
        {
            LastRequestedBy = request.RequestedBy;
            return Task.FromResult(new DestructiveDispositionDecision(
                ShouldPermit,
                ShouldPermit ? "K.Disposition.Permitted" : "K.Disposition.RoutineResetBlocked",
                ShouldPermit ? "Authorized." : "Routine reset blocked.",
                Guid.NewGuid()));
        }
    }
}
