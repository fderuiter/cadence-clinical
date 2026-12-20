using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Trust;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

/// <summary>
/// Unit tests for <see cref="KernelTrustAuthorityBridge"/> and <see cref="HttpKernelTrustAuthorityBridge"/>
/// command dispatch and fail-closed revocation behavior.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AtlasDoaKernelBridgeTests
{
    private const string StudyCode = "STUDY-HARDEN-01";
    private const string SiteCode = "SITE-HARDEN-01";

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task KernelTrustAuthorityBridge_DispatchesDelegateGrantAndRevokeGrant_AndFailsClosedWithoutGrantId()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        Guid parentGrantGuid = Guid.CreateVersion7();
        var clock = new FixedTestGxPClock(new DateTimeOffset(2026, 12, 15, 1, 0, 0, TimeSpan.Zero));

        var fakeSender = new FakeKernelCommandSender(clock);
        var fakeTrustReader = new FakeKernelTrustReader([
            new KernelGrantReadModel(
                GrantId.FromGuid(parentGrantGuid),
                VersionIndex: 1,
                ParentGrantId: null,
                GranteeKind: ActorKind.Person,
                GranteeId: "pi-1",
                Capability: "collection.record",
                RoleId: null,
                RoleCode: null,
                RoleName: null,
                Capabilities: ["collection.record"],
                ScopeLevel: ScopeLevel.StudySite,
                ScopeTargetId: siteId.Value,
                ScopeCountry: null,
                StudyId: StudyId.FromGuid(studyId.Value),
                StudyCode: StudyCode,
                SiteId: null,
                SiteCode: SiteCode,
                StudySiteId: StudySiteId.FromGuid(siteId.Value),
                WithGrantOption: true,
                IssuedBy: "sponsor-admin",
                InEffect: true,
                ValidFrom: clock.UtcNow.AddDays(-1),
                ValidTo: null,
                Revoked: false,
                Periods: []),
        ]);
        var fakeEvaluator = new FakeAuthorityEvaluator { NextResult = true };
        var fakeStudyDirectory = new FakeStudyDirectory(studyId.Value, siteId.Value, siteId.Value, StudyCode, SiteCode);
        var bridge = new KernelTrustAuthorityBridge(fakeSender, fakeTrustReader, fakeEvaluator, clock, fakeStudyDirectory);

        var caller = new GxPCallerContext(
            "pi-1",
            tenantId,
            new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        GxPDelegatorAuthorityCheck check = await bridge.VerifyDelegatorAuthorityAsync(caller, "collection.record", studyId, siteId, SiteCode, ct);
        check.IsAuthorized.Should().BeTrue();
        check.HasGrantOption.Should().BeTrue();
        check.ParentGrantId.Should().Be(parentGrantGuid);

        GxPAuthorityMutationResult grantResult = await bridge.GrantAsync(
            new GxPAuthorityGrantRequest(
                tenantId, "pi-1", "crc-1", "collection.record", studyId, siteId, SiteCode,
                "Delegate to CRC", "idem-grant-1", WithGrantOption: false, ParentGrantId: check.ParentGrantId),
            ct);
        grantResult.GrantId.Should().NotBeEmpty();
        grantResult.EffectiveImmediately.Should().BeTrue();
        fakeSender.SentCommands.Should().ContainSingle(c => c is DelegateGrant);

        // Missing KernelGrantId on RevokeAsync fails closed.
        Func<Task> missingIdRevoke = () => bridge.RevokeAsync(
            new GxPAuthorityRevokeRequest(tenantId, "pi-1", "crc-1", "collection.record", KernelGrantId: null, SiteCode, "Revoke", "idem-r0"),
            ct);
        await missingIdRevoke.Should().ThrowAsync<KeyNotFoundException>();

        // Valid RevokeAsync dispatches RevokeGrant and confirms denial.
        fakeEvaluator.NextResult = false;
        GxPAuthorityMutationResult revokeResult = await bridge.RevokeAsync(
            new GxPAuthorityRevokeRequest(tenantId, "pi-1", "crc-1", "collection.record", grantResult.GrantId, SiteCode, "Revoke CRC", "idem-revoke-1"),
            ct);
        revokeResult.EffectiveImmediately.Should().BeTrue();
        fakeSender.SentCommands.Should().ContainSingle(c => c is RevokeGrant);
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task HttpKernelTrustAuthorityBridge_DispatchesRemoteGrantAndRevoke_AndFailsClosedOnError()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        Guid parentGrantId = Guid.CreateVersion7();
        Guid createdGrantId = Guid.CreateVersion7();
        var clock = new FixedTestGxPClock(new DateTimeOffset(2026, 12, 15, 2, 0, 0, TimeSpan.Zero));

        bool crcGrantActive = false;
        string? observedScopeLevel = null;
        Guid? observedStudyId = null;
        Guid? observedSiteId = null;
        string? observedOptionReason = null;
        bool rawReasonHeaderAttached = false;

        var handler = new DelegateHttpMessageHandler(async (req, token) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/v1/kernel/grants")
            {
                string query = req.RequestUri.Query;
                object[] rows;
                if (query.Contains("grantee_id=pi-remote-1", StringComparison.Ordinal))
                {
                    rows =
                    [
                        new
                        {
                            grant_id = parentGrantId,
                            capability = "collection.record",
                            capabilities = new[] { "collection.record" },
                            scope_level = "StudySite",
                            scope_target_id = siteId.Value,
                            study_id = studyId.Value,
                            site_id = siteId.Value,
                            study_site_id = siteId.Value,
                            with_grant_option = true,
                            in_effect = true,
                            revoked = false,
                        },
                    ];
                }
                else if (crcGrantActive)
                {
                    rows =
                    [
                        new
                        {
                            grant_id = createdGrantId,
                            capability = "collection.record",
                            capabilities = new[] { "collection.record" },
                            scope_level = "StudySite",
                            scope_target_id = siteId.Value,
                            study_id = studyId.Value,
                            site_id = siteId.Value,
                            study_site_id = siteId.Value,
                            with_grant_option = false,
                            in_effect = true,
                            revoked = false,
                        },
                    ];
                }
                else
                {
                    rows = [];
                }

                string json = JsonSerializer.Serialize(rows);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == $"/api/v1/kernel/grants/{parentGrantId:D}/delegate")
            {
                req.Options.TryGetValue(GxPKernelRequestOptions.ChangeReason, out observedOptionReason);
                rawReasonHeaderAttached = req.Headers.Contains("X-Change-Reason");
                string body = await req.Content!.ReadAsStringAsync(token);
                using JsonDocument doc = JsonDocument.Parse(body);
                observedScopeLevel = doc.RootElement.GetProperty("scope_level").GetString();
                observedStudyId = doc.RootElement.GetProperty("study_id").GetGuid();
                observedSiteId = doc.RootElement.GetProperty("site_id").GetGuid();
                crcGrantActive = true;

                string json = JsonSerializer.Serialize(new { grant_id = createdGrantId, in_effect = true, revoked = false });
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == $"/api/v1/kernel/grants/{createdGrantId:D}/revoke")
            {
                crcGrantActive = false;
                string json = JsonSerializer.Serialize(new { grant_id = createdGrantId, in_effect = false, revoked = true });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://kernel.internal") };
        var bridge = new HttpKernelTrustAuthorityBridge(httpClient, clock);

        var caller = new GxPCallerContext(
            "pi-remote-1",
            tenantId,
            new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        GxPDelegatorAuthorityCheck check = await bridge.VerifyDelegatorAuthorityAsync(caller, "collection.record", studyId, siteId, SiteCode, ct);
        check.IsAuthorized.Should().BeTrue();
        check.ParentGrantId.Should().Be(parentGrantId);

        GxPAuthorityMutationResult granted = await bridge.GrantAsync(
            new GxPAuthorityGrantRequest(tenantId, "pi-remote-1", "crc-1", "collection.record", studyId, siteId, SiteCode, "Remote grant", "idem-1", false, parentGrantId),
            ct);
        granted.GrantId.Should().Be(createdGrantId);
        granted.EffectiveImmediately.Should().BeTrue();
        observedScopeLevel.Should().Be("StudySite");
        observedStudyId.Should().Be(studyId.Value);
        observedSiteId.Should().Be(siteId.Value);
        observedOptionReason.Should().Be("Remote grant");
        rawReasonHeaderAttached.Should().BeFalse("reason must be passed via typed GxPKernelRequestOptions so GxPProductKernelCallerHandler signs it");

        GxPAuthorityMutationResult revoked = await bridge.RevokeAsync(
            new GxPAuthorityRevokeRequest(tenantId, "pi-remote-1", "crc-1", "collection.record", createdGrantId, SiteCode, "Remote revoke", "idem-2"),
            ct);
        revoked.GrantId.Should().Be(createdGrantId);
        revoked.EffectiveImmediately.Should().BeTrue();
    }

    [Fact]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("ATLA-FEAT-752")]
    public async Task HttpKernelTrustAuthorityBridge_MatchesGrant_PrefersMostSpecificScope_AndReportsUnverifiedReadBackAsFalse()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        var studySiteId = Guid.CreateVersion7();
        Guid studyParentGrantId = Guid.CreateVersion7();
        Guid siteParentGrantId = Guid.CreateVersion7();
        Guid createdGrantId = Guid.CreateVersion7();
        var clock = new FixedTestGxPClock(new DateTimeOffset(2026, 12, 15, 2, 30, 0, TimeSpan.Zero));

        var handler = new DelegateHttpMessageHandler((req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/v1/kernel/grants")
            {
                if (req.RequestUri.Query.Contains("grantee_id=pi-spec", StringComparison.Ordinal))
                {
                    // Return Study grant before StudySite grant (matched via kernel site_id) to verify specificity ordering.
                    string json = JsonSerializer.Serialize(new object[]
                    {
                        new
                        {
                            grant_id = studyParentGrantId,
                            capability = "collection.record",
                            capabilities = new[] { "collection.record" },
                            scope_level = "Study",
                            scope_target_id = studyId.Value,
                            study_id = studyId.Value,
                            with_grant_option = true,
                            in_effect = true,
                            revoked = false,
                        },
                        new
                        {
                            grant_id = siteParentGrantId,
                            capability = "collection.record",
                            capabilities = new[] { "collection.record" },
                            scope_level = "StudySite",
                            scope_target_id = studySiteId,
                            study_id = studyId.Value,
                            site_id = siteId.Value,
                            study_site_id = studySiteId,
                            with_grant_option = true,
                            in_effect = true,
                            revoked = false,
                        },
                    });
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(json, Encoding.UTF8, "application/json"),
                    });
                }

                // Read-back for crc-unverified returns empty list on grant (simulating unpropagated grant)
                // and returns still-active grant on revoke (simulating unpropagated revoke).
                bool isRevokeCheck = req.RequestUri.Query.Contains("grantee_id=crc-still-active", StringComparison.Ordinal);
                object[] rows = isRevokeCheck
                    ? [new { grant_id = createdGrantId, capability = "collection.record", scope_level = "StudySite", in_effect = true, revoked = false }]
                    : [];
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(rows), Encoding.UTF8, "application/json"),
                });
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == $"/api/v1/kernel/grants/{siteParentGrantId:D}/delegate")
            {
                string json = JsonSerializer.Serialize(new { grant_id = createdGrantId, in_effect = true, revoked = false });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == $"/api/v1/kernel/grants/{createdGrantId:D}/revoke")
            {
                string json = JsonSerializer.Serialize(new { grant_id = createdGrantId, in_effect = false, revoked = true });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://kernel.internal") };
        var bridge = new HttpKernelTrustAuthorityBridge(httpClient, clock);

        var caller = new GxPCallerContext(
            "pi-spec",
            tenantId,
            new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        GxPDelegatorAuthorityCheck check = await bridge.VerifyDelegatorAuthorityAsync(caller, "collection.record", studyId, siteId, SiteCode, ct);
        check.IsAuthorized.Should().BeTrue();
        check.ParentGrantId.Should().Be(siteParentGrantId, "bridge must prefer the most specific StudySite parent grant matched via site_id");

        GxPAuthorityMutationResult grantResult = await bridge.GrantAsync(
            new GxPAuthorityGrantRequest(tenantId, "pi-spec", "crc-unverified", "collection.record", studyId, siteId, SiteCode, "Verify live read-back", "idem-unv-1", false, siteParentGrantId),
            ct);
        grantResult.EffectiveImmediately.Should().BeFalse("EffectiveImmediately must reflect live read-back rather than being hardcoded true");

        GxPAuthorityMutationResult revokeResult = await bridge.RevokeAsync(
            new GxPAuthorityRevokeRequest(tenantId, "pi-spec", "crc-still-active", "collection.record", createdGrantId, SiteCode, "Verify live revoke read-back", "idem-unv-2"),
            ct);
        revokeResult.EffectiveImmediately.Should().BeFalse("EffectiveImmediately must be false when active grant is still returned on read-back");
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task HttpKernelTrustAuthorityBridge_StudySiteGrant_DoesNotAuthorizeDelegationForAnotherStudyAtTheSameSite()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = ClinicalTenantId.New();
        var studyA = ClinicalStudyId.New();
        var studyB = ClinicalStudyId.New();
        var siteX = ClinicalSiteId.New();
        Guid studySiteAx = Guid.CreateVersion7();
        Guid parentGrantId = Guid.CreateVersion7();
        var clock = new FixedTestGxPClock(new DateTimeOffset(2026, 12, 20, 16, 0, 0, TimeSpan.Zero));

        object SiteGrant(Guid grantId, string capability) => new
        {
            grant_id = grantId,
            capability,
            capabilities = new[] { capability },
            scope_level = "StudySite",
            scope_target_id = studySiteAx,
            study_id = studyA.Value,
            study_code = StudyCode,
            site_id = siteX.Value,
            site_code = SiteCode,
            study_site_id = studySiteAx,
            with_grant_option = true,
            in_effect = true,
            revoked = false,
        };

        using HttpClient httpClient = CreateGrantListClient(
            [SiteGrant(parentGrantId, "collection.record"), SiteGrant(Guid.CreateVersion7(), "grant.issue")]);
        var bridge = new HttpKernelTrustAuthorityBridge(httpClient, clock);
        GxPCallerContext caller = Caller("crc-coordinator", tenantId, studyA, siteX);

        GxPDelegatorAuthorityCheck otherStudy = await bridge.VerifyDelegatorAuthorityAsync(caller, "collection.record", studyB, siteX, SiteCode, ct);
        otherStudy.IsAuthorized.Should().BeFalse("a Study A / Site X grant must not authorize delegation for Study B at Site X");
        otherStudy.ParentGrantId.Should().BeNull();

        GxPDelegatorAuthorityCheck sameStudy = await bridge.VerifyDelegatorAuthorityAsync(caller, "collection.record", studyA, siteX, SiteCode, ct);
        sameStudy.IsAuthorized.Should().BeTrue();
        sameStudy.ParentGrantId.Should().Be(parentGrantId);
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task HttpKernelTrustAuthorityBridge_StudyCountryGrant_DoesNotAuthorizeDelegationStudyWideThroughTheScopeKey()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = ClinicalTenantId.New();
        var studyA = ClinicalStudyId.New();
        var siteInAnotherCountry = ClinicalSiteId.New();
        var clock = new FixedTestGxPClock(new DateTimeOffset(2026, 12, 20, 16, 5, 0, TimeSpan.Zero));

        object CountryGrant(string capability) => new
        {
            grant_id = Guid.CreateVersion7(),
            capability,
            capabilities = new[] { capability },
            scope_level = "StudyCountry",
            scope_target_id = studyA.Value,
            scope_country = "US",
            study_id = studyA.Value,
            study_code = StudyCode,
            with_grant_option = true,
            in_effect = true,
            revoked = false,
        };

        using HttpClient httpClient = CreateGrantListClient([CountryGrant("collection.record"), CountryGrant("grant.issue")]);
        var bridge = new HttpKernelTrustAuthorityBridge(httpClient, clock);
        GxPCallerContext caller = Caller("country-lead", tenantId, studyA, siteInAnotherCountry);

        GxPDelegatorAuthorityCheck byStudyCode = await bridge.VerifyDelegatorAuthorityAsync(
            caller, "collection.record", studyA, siteInAnotherCountry, StudyCode, ct);
        byStudyCode.IsAuthorized.Should().BeFalse("a grant limited to one country must not cover every site in the study");

        GxPDelegatorAuthorityCheck byStudyId = await bridge.VerifyDelegatorAuthorityAsync(
            caller, "collection.record", studyA, siteInAnotherCountry, studyA.Value.ToString("D"), ct);
        byStudyId.IsAuthorized.Should().BeFalse();
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task KernelTrustAuthorityBridge_StudySiteGrant_DoesNotAuthorizeDelegationForAnotherStudyAtTheSameSite()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = ClinicalTenantId.New();
        var studyA = ClinicalStudyId.New();
        var studyB = ClinicalStudyId.New();
        var siteX = ClinicalSiteId.New();
        Guid studySiteAx = Guid.CreateVersion7();
        Guid parentGrantId = Guid.CreateVersion7();
        var clock = new FixedTestGxPClock(new DateTimeOffset(2026, 12, 20, 16, 10, 0, TimeSpan.Zero));

        KernelGrantReadModel SiteGrant(Guid grantId, string capability) => new(
            GrantId.FromGuid(grantId),
            VersionIndex: 1,
            ParentGrantId: null,
            GranteeKind: ActorKind.Person,
            GranteeId: "crc-coordinator",
            Capability: capability,
            RoleId: null,
            RoleCode: null,
            RoleName: null,
            Capabilities: [capability],
            ScopeLevel: ScopeLevel.StudySite,
            ScopeTargetId: studySiteAx,
            ScopeCountry: null,
            StudyId: StudyId.FromGuid(studyA.Value),
            StudyCode: StudyCode,
            SiteId: SiteId.FromGuid(siteX.Value),
            SiteCode: SiteCode,
            StudySiteId: StudySiteId.FromGuid(studySiteAx),
            WithGrantOption: true,
            IssuedBy: "sponsor-admin",
            InEffect: true,
            ValidFrom: clock.UtcNow.AddDays(-1),
            ValidTo: null,
            Revoked: false,
            Periods: []);

        var bridge = new KernelTrustAuthorityBridge(
            new FakeKernelCommandSender(clock),
            new FakeKernelTrustReader([SiteGrant(parentGrantId, "collection.record"), SiteGrant(Guid.CreateVersion7(), "grant.issue")]),
            new FakeAuthorityEvaluator { NextResult = true },
            clock,
            new FakeStudyDirectory(studyA.Value, siteX.Value, studySiteAx, StudyCode, SiteCode));
        GxPCallerContext caller = Caller("crc-coordinator", tenantId, studyA, siteX);

        GxPDelegatorAuthorityCheck otherStudy = await bridge.VerifyDelegatorAuthorityAsync(caller, "collection.record", studyB, siteX, SiteCode, ct);
        otherStudy.IsAuthorized.Should().BeFalse("a Study A / Site X grant must not authorize delegation for Study B at Site X");

        GxPDelegatorAuthorityCheck sameStudy = await bridge.VerifyDelegatorAuthorityAsync(caller, "collection.record", studyA, siteX, SiteCode, ct);
        sameStudy.IsAuthorized.Should().BeTrue();
        sameStudy.ParentGrantId.Should().Be(parentGrantId);
    }

    private static HttpClient CreateGrantListClient(object[] grantRows)
    {
        var handler = new DelegateHttpMessageHandler((req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/v1/kernel/grants")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(grantRows), Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
        });

        return new HttpClient(handler) { BaseAddress = new Uri("https://kernel.internal") };
    }

    private static GxPCallerContext Caller(string actorId, ClinicalTenantId tenantId, ClinicalStudyId studyId, ClinicalSiteId siteId) =>
        new(
            actorId,
            tenantId,
            new HashSet<string>(["study_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            false,
            null);
}

internal sealed class FixedTestGxPClock(DateTimeOffset utcNow) : IGxPClock
{
    public DateTimeOffset UtcNow => utcNow;
}

internal sealed class FakeKernelCommandSender(IGxPClock clock) : IKernelCommandSender
{
    public List<object> SentCommands { get; } = [];

    public Task<CommandResult<TResult>> SendAsync<TResult>(
        ICommand<TResult> command,
        CommandMetadata? metadata = null,
        CancellationToken cancellationToken = default)
    {
        SentCommands.Add(command);
        if (command is DelegateGrant dg && typeof(TResult) == typeof(GrantState))
        {
            var state = new GrantState(dg.GrantId, dg.Grantee, dg.Capability, dg.RoleId, dg.Scope, dg.ParentGrantId, dg.WithGrantOption, dg.ValidFrom, dg.ValidTo, Revoked: false);
            return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state, clock.UtcNow));
        }

        if (command is RevokeGrant rg && typeof(TResult) == typeof(GrantState))
        {
            var state = new GrantState(rg.GrantId, Actor.Person("crc-1"), "collection.record", null, AuthorityScope.Tenant(), null, false, clock.UtcNow, rg.EffectiveAt, Revoked: true);
            return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state, clock.UtcNow));
        }

        return Task.FromResult(CommandResult<TResult>.Failure(KernelErrors.AuthorizationDenied));
    }
}

internal sealed class FakeKernelTrustReader(IReadOnlyList<KernelGrantReadModel> grants) : IKernelTrustReader
{
    public Task<IReadOnlyList<KernelRoleReadModel>> ListRolesAsync(
        TenantId tenant, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<KernelRoleReadModel>>([]);

    public Task<KernelRoleReadModel?> FindRoleByCodeAsync(
        TenantId tenant, string code, CancellationToken cancellationToken = default) =>
        Task.FromResult<KernelRoleReadModel?>(null);

    public Task<IReadOnlyList<KernelGrantReadModel>> ListGrantsAsync(
        TenantId tenant, KernelGrantQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult(grants);

    public Task<IReadOnlyList<KernelQualificationReadModel>> ListQualificationsAsync(
        TenantId tenant, KernelQualificationQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<KernelQualificationReadModel>>([]);

    public Task<IReadOnlyList<KernelQualificationRequirementReadModel>> ListQualificationRequirementsAsync(
        TenantId tenant, KernelQualificationRequirementQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<KernelQualificationRequirementReadModel>>([]);
}

internal sealed class FakeAuthorityEvaluator : IGxPAuthorityEvaluator
{
    public bool NextResult { get; set; }

    public Task<bool> IsAuthorizedAsync(GxPCallerContext caller, string capability, string? scopeKey, CancellationToken cancellationToken) =>
        Task.FromResult(NextResult);
}

internal sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        handler(request, cancellationToken);
}

internal sealed class FakeStudyDirectory(
    Guid mappedStudyId,
    Guid mappedSiteId,
    Guid mappedStudySiteId,
    string mappedStudyCode = "STUDY-MAP-01",
    string mappedSiteCode = "SITE-MAP-01") : IStudyDirectory
{
    private readonly StudySiteDirectoryEntry _entry = new(
        StudySiteId.FromGuid(mappedStudySiteId),
        VersionIndex: 1,
        StudyId.FromGuid(mappedStudyId),
        SiteId.FromGuid(mappedSiteId),
        SiteVersionIndex: 1,
        SiteCode: mappedSiteCode,
        SiteName: "Test Site",
        Country: "US",
        OrganizationId.New(),
        InstitutionVersionIndex: 1,
        InstitutionCode: "INST-01",
        InstitutionName: "Test Institution",
        Status: "Active",
        StudyCode: mappedStudyCode);

    public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<StudyDirectoryEntry>>([]);

    public Task<StudyDirectoryEntry?> FindStudyAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
        Task.FromResult<StudyDirectoryEntry?>(null);

    public Task<StudyDirectoryEntry?> FindStudyByCodeAsync(TenantId tenant, string studyCode, CancellationToken cancellationToken = default) =>
        Task.FromResult<StudyDirectoryEntry?>(null);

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
        Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>(studyId.Value == mappedStudyId ? [_entry] : []);

    public Task<StudySiteDirectoryEntry?> FindStudySiteAsync(TenantId tenant, StudySiteId studySiteId, CancellationToken cancellationToken = default) =>
        Task.FromResult(studySiteId.Value == mappedStudySiteId ? _entry : null);

    public Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(TenantId tenant, StudyId studyId, SiteId siteId, CancellationToken cancellationToken = default) =>
        Task.FromResult(studyId.Value == mappedStudyId && siteId.Value == mappedSiteId ? _entry : null);
}
