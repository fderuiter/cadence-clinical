using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Kernel.Api;

/// <summary>
/// HTTP endpoint unit tests for <c>CORE-FEAT-706</c>: signed study withdrawal with single-use <c>X-Sig-Token</c>,
/// ordinary discovery exclusion on <c>GET /api/v1/kernel/studies</c>, authorized custodian retrieval via
/// <c>?include_withdrawn=true</c> and <c>GET /api/v1/kernel/studies/{studyRef}/retention</c>, and zero disclosure to
/// unauthorized callers.
/// </summary>
public sealed class KernelStudyWithdrawalEndpointsTests
{
    private static readonly TenantId Tenant = TenantId.FromGuid(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly OrganizationId SponsorId = OrganizationId.FromGuid(Guid.Parse("33333333-3333-3333-3333-333333333333"));
    private static readonly StudyId ActiveStudyId = StudyId.FromGuid(Guid.Parse("44444444-4444-4444-4444-444444444444"));
    private static readonly StudyId TargetStudyId = StudyId.FromGuid(Guid.Parse("55555555-5555-5555-5555-555555555555"));
    private static readonly ProtocolVersionId RetainedVersionId = ProtocolVersionId.FromGuid(Guid.Parse("66666666-6666-6666-6666-666666666666"));

    [Fact(DisplayName = "WithdrawStudy_RequiresSigToken_EnforcesAuthority_ExcludesDiscovery_AndPreservesCustodianRetention")]
    public async Task WithdrawStudyEnforcesSigTokenAuthorityDiscoveryExclusionAndCustodianRetention()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 10, 16, 0, 0, TimeSpan.Zero));
        var store = new InMemoryStudyWithdrawalStore(clock);

        await using var app = await BuildHostAsync(store, clock, ct);
        using var client = app.GetTestClient();

        var targetRef = NodeRef.For(TargetStudyId).ToString();
        var withdrawPath = KernelStudyWithdrawalEndpoints.WithdrawStudyAction(targetRef);

        // 1. Missing X-Sig-Token -> 401 Unauthorized.
        using (var noSig = await client.SendAsync(BuildPost(withdrawPath, "custodian-user", "k-no-sig", "Missing sig", sigToken: null), ct))
        {
            noSig.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 2. Unauthorized caller (valid sig token, lacks protocol.withdraw) -> 403 Forbidden, zero mutation, zero attestation.
        var unauthSig = TestSecurityContext.CreateSigToken(
            "viewer-user",
            withdrawPath,
            KernelStudyWithdrawalEndpoints.WithdrawStudySemanticAction,
            issuedAt: clock.UtcNow);
        using (var unauthRes = await client.SendAsync(BuildPost(withdrawPath, "viewer-user", "k-unauth", "Unauthorized attempt", unauthSig), ct))
        {
            unauthRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await unauthRes.Content.ReadAsStringAsync(ct)).Should().Contain(KernelErrors.AuthorizationDenied.Code);
        }

        store.GetStudy(TargetStudyId).IsActive.Should().BeTrue("unauthorized caller must not retire the study");
        store.Attestations.Should().BeEmpty("unauthorized caller must not create orphan attestations");

        // 3. Authorized custodian with fresh single-use X-Sig-Token -> 200 OK with legal-hold retention metadata.
        var custodianSig = TestSecurityContext.CreateSigToken(
            "custodian-user",
            withdrawPath,
            KernelStudyWithdrawalEndpoints.WithdrawStudySemanticAction,
            issuedAt: clock.UtcNow);
        var retentionUntil = clock.UtcNow.AddYears(25);
        using (var okRes = await client.SendAsync(
            BuildPost(withdrawPath, "custodian-user", "k-withdraw-1", "Regulatory termination", custodianSig, new
            {
                legal_hold_active = true,
                retention_policy = "ICH-E6-25Y",
                retention_until = retentionUntil,
            }),
            ct))
        {
            okRes.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(await okRes.Content.ReadAsStringAsync(ct));
            doc.RootElement.GetProperty("code").GetString().Should().Be("STUDY-RETIRE");
            doc.RootElement.GetProperty("status").GetString().Should().Be("Withdrawn");
            doc.RootElement.GetProperty("is_active").GetBoolean().Should().BeFalse();
            doc.RootElement.GetProperty("legal_hold_active").GetBoolean().Should().BeTrue();
            doc.RootElement.GetProperty("retention_policy").GetString().Should().Be("ICH-E6-25Y");
            doc.RootElement.GetProperty("withdrawal_reason").GetString().Should().Be("Regulatory termination");
            doc.RootElement.GetProperty("withdrawal_attestation_ref").GetString().Should().StartWith("attestation:");
        }

        // 4. Duplicate withdrawal -> 409 Conflict.
        var secondSig = TestSecurityContext.CreateSigToken(
            "custodian-user",
            withdrawPath,
            KernelStudyWithdrawalEndpoints.WithdrawStudySemanticAction,
            issuedAt: clock.UtcNow);
        using (var dupRes = await client.SendAsync(BuildPost(withdrawPath, "custodian-user", "k-withdraw-2", "Duplicate", secondSig), ct))
        {
            dupRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await dupRes.Content.ReadAsStringAsync(ct)).Should().Contain(StudyErrors.AlreadyWithdrawn.Code);
        }

        // 5. Ordinary discovery (GET /api/v1/kernel/studies) excludes withdrawn study even for custodian.
        using (var listOrdinary = await client.SendAsync(BuildGet("/api/v1/kernel/studies", "custodian-user"), ct))
        {
            listOrdinary.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await listOrdinary.Content.ReadAsStringAsync(ct);
            body.Should().Contain("STUDY-ACTIVE");
            body.Should().NotContain("STUDY-RETIRE");
        }

        // 6. ?include_withdrawn=true returns withdrawn study to authorized custodian, zero withdrawn studies to unauthorized caller.
        using (var listCustodian = await client.SendAsync(BuildGet("/api/v1/kernel/studies?include_withdrawn=true", "custodian-user"), ct))
        {
            listCustodian.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await listCustodian.Content.ReadAsStringAsync(ct);
            body.Should().Contain("STUDY-ACTIVE");
            body.Should().Contain("STUDY-RETIRE");
        }

        using (var listUnauth = await client.SendAsync(BuildGet("/api/v1/kernel/studies?include_withdrawn=true", "viewer-user"), ct))
        {
            listUnauth.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await listUnauth.Content.ReadAsStringAsync(ct);
            body.Should().Contain("STUDY-ACTIVE");
            body.Should().NotContain("STUDY-RETIRE");
            body.Should().NotContain(TargetStudyId.Value.ToString());
        }

        // 7. GET /api/v1/kernel/studies/{studyRef}/retention returns retained history to custodian, 404 zero-disclosure to unauthorized caller.
        using (var retentionOk = await client.SendAsync(BuildGet($"/api/v1/kernel/studies/{targetRef}/retention", "custodian-user"), ct))
        {
            retentionOk.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(await retentionOk.Content.ReadAsStringAsync(ct));
            doc.RootElement.GetProperty("code").GetString().Should().Be("STUDY-RETIRE");
            doc.RootElement.GetProperty("status").GetString().Should().Be("Withdrawn");
            doc.RootElement.GetProperty("legal_hold_active").GetBoolean().Should().BeTrue();
            doc.RootElement.GetProperty("retention_policy").GetString().Should().Be("ICH-E6-25Y");
            var versions = doc.RootElement.GetProperty("protocol_versions");
            versions.GetArrayLength().Should().Be(1);
            versions[0].GetProperty("status").GetString().Should().Be("Withdrawn");
            versions[0].GetProperty("withdrawal_reason").GetString().Should().Be("Superseded by study termination");
        }

        using (var retentionUnauth = await client.SendAsync(BuildGet($"/api/v1/kernel/studies/{targetRef}/retention", "viewer-user"), ct))
        {
            retentionUnauth.StatusCode.Should().Be(HttpStatusCode.NotFound);
            var body = await retentionUnauth.Content.ReadAsStringAsync(ct);
            body.Should().NotContain("STUDY-RETIRE");
            body.Should().NotContain("Regulatory termination");
            body.Should().NotContain("ICH-E6-25Y");
            body.Should().NotContain(TargetStudyId.Value.ToString());
            body.Should().NotContain(RetainedVersionId.Value.ToString());
        }
    }

    private static HttpRequestMessage BuildGet(string path, string userId)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Add("X-Test-User", userId);
        return req;
    }

    private static HttpRequestMessage BuildPost(string path, string userId, string idempotencyKey, string reason, string? sigToken, object? body = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body ?? new { }),
        };
        req.Headers.Add("X-Test-User", userId);
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        req.Headers.Add("X-Change-Reason", reason);
        if (sigToken is not null)
        {
            req.Headers.Add(GatewayHeaders.SigToken, sigToken);
        }

        return req;
    }

    private static async Task<WebApplication> BuildHostAsync(InMemoryStudyWithdrawalStore store, FakeClock clock, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        });
        builder.Services.AddSingleton<IClock>(clock);
        builder.Services.Configure<GatewayAuthenticationOptions>(
            GatewayAuthenticationHandler.SchemeName,
            o => o.GatewaySecret = TestSecurityContext.GatewaySecret);
        builder.Services.AddSingleton(new SigTokenVerifier(clock));
        builder.Services.AddSingleton<IStudyDirectory>(store);
        builder.Services.AddSingleton<IProtocolVersionReader>(store);
        builder.Services.AddSingleton<IKernelCommandSender>(store);
        builder.Services.AddSingleton<IAuthorizationProbe>(store);
        builder.Services.AddSingleton<INodeVisibility>(store);
        builder.Services.AddSingleton<ICurrentActor>(store);
        builder.Services.AddSingleton<IKernelChangeReason>(new HeaderChangeReason());
        builder.Services.AddSingleton(KernelCommandCatalog.Kernel);
        builder.Services.AddSingleton<IKernelTenantResolver>(new FixedTenantResolver(Tenant));

        var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            var userId = ctx.Request.Headers["X-Test-User"].FirstOrDefault() ?? "viewer-user";
            store.CurrentUserId = userId;
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(CadenceClaimTypes.Subject, userId),
                    new Claim(ClaimTypes.NameIdentifier, userId),
                    new Claim(ClaimTypes.Name, userId),
                    new Claim(ClaimTypes.Role, "STUDY_DESIGNER"),
                ],
                "Test"));
            await next();
        });

        var kernel = app.MapGroup(KernelApiEndpointRouteBuilderExtensions.RoutePrefix)
            .AddEndpointFilter<KernelTenantFilter>();
        kernel.MapGet(
            "/studies",
            (HttpContext context, INodeVisibility visibility, ICurrentActor actor, CancellationToken cancellationToken, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "include_withdrawn")] bool includeWithdrawn = false) =>
                KernelStudyImportEndpoints.ListStudiesAsync(context, visibility, actor, cancellationToken, includeWithdrawn));
        KernelStudyWithdrawalEndpoints.MapRoutes(kernel);
        await app.StartAsync(ct);
        return app;
    }

    private sealed class FixedTenantResolver(TenantId tenant) : IKernelTenantResolver
    {
        public ValueTask<KernelTenantResolution> ResolveAsync(ClaimsPrincipal caller, CancellationToken cancellationToken) =>
            ValueTask.FromResult(KernelTenantResolution.Resolved(tenant));
    }

    private sealed class HeaderChangeReason : IKernelChangeReason
    {
        public string? Read(HttpContext context) => context.Request.Headers["X-Change-Reason"].FirstOrDefault();
    }

    private sealed class InMemoryStudyWithdrawalStore :
        IStudyDirectory,
        IProtocolVersionReader,
        IKernelCommandSender,
        IAuthorizationProbe,
        INodeVisibility,
        ICurrentActor
    {
        private readonly FakeClock _clock;
        private readonly Dictionary<StudyId, Study> _studies = [];

        public InMemoryStudyWithdrawalStore(FakeClock clock)
        {
            _clock = clock;
            _studies[ActiveStudyId] = new Study(ActiveStudyId, Tenant, SponsorId, "STUDY-ACTIVE", "Active Trial", "Phase 3", "seed", "seed");
            _studies[TargetStudyId] = new Study(TargetStudyId, Tenant, SponsorId, "STUDY-RETIRE", "Retiring Trial", "Phase 2", "seed", "seed");
        }

        public string CurrentUserId { get; set; } = "viewer-user";

        public List<Attest> Attestations { get; } = [];

        public Actor? Actor => Cadence.Kernel.Commands.Actor.Person(CurrentUserId);

        public Study GetStudy(StudyId id) => _studies[id];

        public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            ListStudiesAsync(tenant, includeWithdrawn: false, cancellationToken);

        public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, bool includeWithdrawn, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudyDirectoryEntry>>(
                [.. _studies.Values.Where(s => includeWithdrawn || s.IsActive).OrderBy(s => s.StudyCode).Select(ToEntry)]);

        public Task<StudyDirectoryEntry?> FindStudyAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_studies.TryGetValue(studyId, out var study) ? ToEntry(study) : null);

        public Task<StudyDirectoryEntry?> FindStudyByCodeAsync(TenantId tenant, string studyCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(_studies.Values.FirstOrDefault(s => string.Equals(s.StudyCode, studyCode, StringComparison.OrdinalIgnoreCase)) is { } study
                ? ToEntry(study)
                : null);

        public Task<IReadOnlyList<OrganizationDirectoryEntry>> ListOrganizationsAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationDirectoryEntry>>([]);

        public Task<OrganizationDirectoryEntry?> FindOrganizationAsync(TenantId tenant, OrganizationId organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<OrganizationDirectoryEntry?> FindOrganizationByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<IReadOnlyList<SiteDirectoryEntry>> ListSitesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SiteDirectoryEntry>>([]);

        public Task<SiteDirectoryEntry?> FindSiteAsync(TenantId tenant, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<SiteDirectoryEntry?> FindSiteByCodeAsync(TenantId tenant, string siteCode, OrganizationId? institutionId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<StudySiteDirectoryEntry>> ListStudySitesAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>([]);

        public Task<StudySiteDirectoryEntry?> FindStudySiteAsync(TenantId tenant, StudySiteId studySiteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);

        public Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(TenantId tenant, StudyId studyId, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProtocolVersionSummary>>(
                study == TargetStudyId
                    ? [new ProtocolVersionSummary(RetainedVersionId, TargetStudyId, 1, null, ProtocolVersionStatus.Withdrawn, new string('a', 64), null, null, "Superseded by study termination")]
                    : []);

        public Task<ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<ProtocolVersionSummary?>(null);

        public Task<Cadence.Kernel.Protocol.Design.SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<Cadence.Kernel.Protocol.Design.SoaMatrix?>(null);

        public ValueTask<AuthorizationDecision> CanIAsync(TenantId tenant, Capability capability, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult(
                string.Equals(CurrentUserId, "custodian-user", StringComparison.Ordinal)
                    ? AuthorizationDecision.Permit("Custodian holds protocol.withdraw")
                    : AuthorizationDecision.Deny("Caller lacks protocol.withdraw"));

        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);

        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(TenantId tenant, Actor reader, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());

        public Task<CommandResult<TResult>> SendAsync<TResult>(ICommand<TResult> command, CommandMetadata? metadata = null, CancellationToken cancellationToken = default)
        {
            if (command is Attest attest)
            {
                Attestations.Add(attest);
                return Task.FromResult((CommandResult<TResult>)(object)CommandResult<AttestationId>.Success(attest.AttestationId));
            }

            if (command is WithdrawStudy withdraw)
            {
                var study = _studies[withdraw.StudyId];
                var error = study.Withdraw(
                    withdraw.AttestationId,
                    _clock.UtcNow,
                    withdraw.ReasonForChange,
                    withdraw.LegalHoldActive,
                    withdraw.RetentionPolicy,
                    withdraw.RetentionUntil);
                if (error is not null)
                {
                    return Task.FromResult(CommandResult<TResult>.Failure(error));
                }

                var state = new StudyWithdrawalState(
                    study.Id,
                    study.Status,
                    study.IsActive,
                    study.WithdrawnAt!.Value,
                    study.WithdrawalReason!,
                    study.WithdrawalAttestationId!.Value,
                    study.LegalHoldActive,
                    study.RetentionPolicy!,
                    study.RetentionUntil);
                return Task.FromResult((CommandResult<TResult>)(object)CommandResult<StudyWithdrawalState>.Success(state));
            }

            throw new NotSupportedException(command.GetType().Name);
        }

        private static StudyDirectoryEntry ToEntry(Study s) => new(
            s.Id,
            1,
            s.StudyCode,
            s.Title,
            s.Phase,
            s.SponsorId,
            1,
            "SPON-1",
            "Demo Sponsor",
            0,
            s.IsActive,
            s.Status,
            s.WithdrawnAt,
            s.WithdrawalReason,
            s.WithdrawalAttestationId,
            s.LegalHoldActive,
            s.RetentionPolicy,
            s.RetentionUntil);
    }
}
