using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Folio.Ecrf;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// PostgreSQL 18 HTTP integration tests for <c>POST /api/v1/kernel/rule-packs</c> (<c>CAD-3362</c>, <c>CAD-3260</c>):
/// valid draft including ARC-01 edit checks with single-transaction audit provenance (SHA-256, actor, reason),
/// invalid rule-pack refusal with listed problems and zero writes, missing/mismatched SHA-256 refusal with zero writes,
/// idempotent replay, new draft versioning without altering approved versions, <c>library_item.draft</c> authorization,
/// cross-tenant RLS isolation, and pinning/lifecycle invariants.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelRulePackDraftPostgresTests(ExecutionFormModulePostgresFixture fixture) : IClassFixture<ExecutionFormModulePostgresFixture>, IDisposable
{
    private const string DataManagerActor = "dm@rulepacks.test";
    private const string UnprivilegedActor = "viewer@rulepacks.test";
    private const string Arc01Key = "arc01-edit-checks";
    private const string Arc01ExpectedSha256 = "ee7f5b28d8ac70d70fb4bd8ae5f4a456d4b115776166a685af2f2801dc48fdca"; // pragma: allowlist secret

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    /// <summary>
    /// Drafting the ARC-01 edit-check rule pack succeeds with 201 Created and records the verified SHA-256,
    /// actor, and reason in the audit trail inside the same atomic transaction as the LibraryItem write.
    /// @req:PRD-CRF-004
    /// </summary>
    [Fact(DisplayName = "DraftRulePack_ValidArc01Pack_SucceedsAndAuditsSha256ActorAndReason")]
    [GxPRequirement("PRD-CRF-004")]
    [KernelRule("K-RULE-1")]
    public async Task DraftRulePackValidArc01PackSucceedsAndAuditsSha256ActorAndReason()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(DataManagerActor, ["library_item.draft"], ct);
        var packContent = await LoadArc01RulePackAsync(ct);
        ComputeSha256(packContent).Should().Be(Arc01ExpectedSha256);

        const string reason = "Load ARC-01 EC01-EC07 collection edit checks for pilot";
        using var client = Client(tenantCode, DataManagerActor, reason);
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, packContent, Arc01ExpectedSha256),
            Json,
            ct);
        var bodyText = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.Created, bodyText);

        var drafted = JsonSerializer.Deserialize<KernelDraftRulePackResponse>(bodyText, Json)!;
        drafted.Key.Should().Be(Arc01Key);
        drafted.Version.Should().Be(1);
        drafted.Status.Should().Be("Draft");
        drafted.Title.Should().Be("ARC-01 collection edit checks EC01-EC07");
        drafted.SourceSha256.Should().Be(Arc01ExpectedSha256);
        drafted.Replayed.Should().BeFalse();
        drafted.RuleCount.Should().Be(7);
        drafted.Rules.Select(r => r.Id).Should().Equal("EC01", "EC02", "EC03", "EC04", "EC05", "EC06", "EC07");

        await using var db = fixture.CreateAdminContext();
        var audits = await db.AuditEntries.AsNoTracking()
            .Where(a => a.TenantId == tenant && a.AggregateType == "LibraryItem")
            .ToListAsync(ct);
        audits.Should().ContainSingle();
        var audit = audits[0];
        audit.Action.Should().Be("Created");
        audit.ActorId.Should().Be(DataManagerActor);
        audit.ReasonForChange.Should().Contain(reason);
        audit.ReasonForChange.Should().Contain(Arc01ExpectedSha256);
        audit.Changes.Should().Contain(Arc01ExpectedSha256);
        audit.Changes.Should().Contain(drafted.ContentHash);
    }

    /// <summary>An invalid rule pack is refused with 422 listing its problems and writes nothing to the database.</summary>
    [Fact(DisplayName = "DraftRulePack_InvalidPack_RefusedWithProblemsAndZeroWrites")]
    public async Task DraftRulePackInvalidPackRefusedWithProblemsAndZeroWrites()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(DataManagerActor, ["library_item.draft"], ct);

        const string invalidPack = """{"authority":"Study","title":"Empty rules pack","unexpected":true,"rules":[]}""";
        var sha = ComputeSha256(invalidPack);

        using var client = Client(tenantCode, DataManagerActor, "Attempt to draft an invalid rule pack");
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest("invalid-pack", invalidPack, sha),
            Json,
            ct);
        var bodyText = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, bodyText);
        bodyText.Should().Contain(StandardsErrors.LibraryItemInvalid.Code);
        bodyText.Should().Contain("unexpected");
        bodyText.Should().Contain("a pack has between 1 and");

        await AssertZeroLibraryItemWritesAsync(tenant, ct);
    }

    /// <summary>Omitting or blanking <c>expected_sha256</c> is refused with 400 Bad Request and writes nothing.</summary>
    [Theory(DisplayName = "DraftRulePack_MissingOrBlankSha256_RefusedWithZeroWrites")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DraftRulePackMissingOrBlankSha256RefusedWithZeroWrites(string blankSha256)
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(DataManagerActor, ["library_item.draft"], ct);
        var packContent = await LoadArc01RulePackAsync(ct);

        using var client = Client(tenantCode, DataManagerActor, "Attempt rule pack draft without SHA-256");
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, packContent, blankSha256),
            Json,
            ct);
        var bodyText = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, bodyText);
        bodyText.Should().Contain("expected_sha256");

        await AssertZeroLibraryItemWritesAsync(tenant, ct);
    }

    /// <summary>Supplying a mismatched <c>expected_sha256</c> is refused with 422 and writes nothing.</summary>
    [Fact(DisplayName = "DraftRulePack_MismatchedSha256_RefusedWithZeroWrites")]
    public async Task DraftRulePackMismatchedSha256RefusedWithZeroWrites()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(DataManagerActor, ["library_item.draft"], ct);
        var packContent = await LoadArc01RulePackAsync(ct);

        using var client = Client(tenantCode, DataManagerActor, "Attempt rule pack draft with wrong SHA-256");
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, packContent, new string('0', 64)),
            Json,
            ct);
        var bodyText = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, bodyText);
        bodyText.Should().Contain(StandardsErrors.ContentHashMismatch.Code);

        await AssertZeroLibraryItemWritesAsync(tenant, ct);
    }

    /// <summary>Repeating the same request returns the same version idempotently with no duplicate draft or audit row.</summary>
    [Fact(DisplayName = "DraftRulePack_RepeatRequest_ReturnsSameVersionWithoutDuplicates")]
    public async Task DraftRulePackRepeatRequestReturnsSameVersionWithoutDuplicates()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(DataManagerActor, ["library_item.draft"], ct);
        var packContent = await LoadArc01RulePackAsync(ct);

        using var client = Client(tenantCode, DataManagerActor, "Idempotent ARC-01 rule pack draft");
        var payload = new KernelDraftRulePackRequest(Arc01Key, packContent, Arc01ExpectedSha256);

        using var first = await client.PostAsJsonAsync(new Uri("/api/v1/kernel/rule-packs", UriKind.Relative), payload, Json, ct);
        first.StatusCode.Should().Be(HttpStatusCode.Created, await first.Content.ReadAsStringAsync(ct));
        var firstBody = (await first.Content.ReadFromJsonAsync<KernelDraftRulePackResponse>(Json, ct))!;

        using var second = await client.PostAsJsonAsync(new Uri("/api/v1/kernel/rule-packs", UriKind.Relative), payload, Json, ct);
        second.StatusCode.Should().Be(HttpStatusCode.OK, await second.Content.ReadAsStringAsync(ct));
        var secondBody = (await second.Content.ReadFromJsonAsync<KernelDraftRulePackResponse>(Json, ct))!;

        secondBody.Replayed.Should().BeTrue();
        secondBody.Ref.Should().Be(firstBody.Ref);
        secondBody.Version.Should().Be(1);
        secondBody.ContentHash.Should().Be(firstBody.ContentHash);

        var versions = await fixture.Standards.ListLibraryItemVersionsAsync(tenant, LibraryItemKind.RulePack, Arc01Key, ct);
        versions.Should().ContainSingle();

        await using var db = fixture.CreateAdminContext();
        (await db.AuditEntries.AsNoTracking()
            .CountAsync(a => a.TenantId == tenant && a.AggregateType == "LibraryItem", ct))
            .Should().Be(1);
    }

    /// <summary>
    /// Changing pack content creates a new Draft version (v2) and never alters an already-approved version (v1).
    /// </summary>
    [Fact(DisplayName = "DraftRulePack_ChangedContent_CreatesNewDraftVersionWithoutAlteringApprovedVersion")]
    public async Task DraftRulePackChangedContentCreatesNewDraftVersionWithoutAlteringApprovedVersion()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(
            DataManagerActor,
            ["library_item.draft", "library_item.approve", "attestation.sign", "standard.register", "standard.approve"],
            ct);
        var v1Content = await LoadArc01RulePackAsync(ct);

        using var client = Client(tenantCode, DataManagerActor, "Draft ARC-01 rule pack v1");
        using var draftV1 = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, v1Content, Arc01ExpectedSha256),
            Json,
            ct);
        draftV1.StatusCode.Should().Be(HttpStatusCode.Created, await draftV1.Content.ReadAsStringAsync(ct));
        var v1 = (await draftV1.Content.ReadFromJsonAsync<KernelDraftRulePackResponse>(Json, ct))!;

        await ApproveRulePackViaHttpAsync(tenantCode, DataManagerActor, v1.Ref, "Approve ARC-01 v1 rule pack", ct);

        var v2Content = v1Content.Replace("ARC-01 collection edit checks EC01-EC07", "ARC-01 collection edit checks EC01-EC07 rev2", StringComparison.Ordinal);
        var v2Sha = ComputeSha256(v2Content);

        using var draftV2 = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, v2Content, v2Sha),
            Json,
            ct);
        var v2Text = await draftV2.Content.ReadAsStringAsync(ct);
        draftV2.StatusCode.Should().Be(HttpStatusCode.Created, v2Text);
        var v2 = JsonSerializer.Deserialize<KernelDraftRulePackResponse>(v2Text, Json)!;

        v2.Version.Should().Be(2);
        v2.Status.Should().Be("Draft");
        v2.Ref.Should().NotBe(v1.Ref);
        v2.ContentHash.Should().NotBe(v1.ContentHash);
        v2.Replayed.Should().BeFalse();

        var versions = await fixture.Standards.ListLibraryItemVersionsAsync(tenant, LibraryItemKind.RulePack, Arc01Key, ct);
        versions.Should().HaveCount(2);
        var persistedV1 = versions.Single(x => x.Version == 1);
        persistedV1.Status.Should().Be(GovernanceStatus.Approved);
        persistedV1.ContentHash.Should().Be(v1.ContentHash);
        var persistedV2 = versions.Single(x => x.Version == 2);
        persistedV2.Status.Should().Be(GovernanceStatus.Draft);
        persistedV2.ContentHash.Should().Be(v2.ContentHash);
    }

    /// <summary>
    /// Sending an earlier version's rules again after a later version replaced them drafts a new version with that
    /// content (CAD-3365), and leaves both earlier versions as they were.
    /// </summary>
    [Fact(DisplayName = "DraftRulePack_ReturnToEarlierContent_DraftsNextVersionAndLeavesEarlierVersionsUnchanged")]
    [KernelRule("K-RULE-1")]
    public async Task DraftRulePackReturnToEarlierContentDraftsNextVersionAndLeavesEarlierVersionsUnchanged()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(
            DataManagerActor,
            ["library_item.draft", "library_item.approve", "attestation.sign"],
            ct);
        var contentA = await LoadArc01RulePackAsync(ct);
        var contentB = contentA.Replace("ARC-01 collection edit checks EC01-EC07", "ARC-01 collection edit checks EC01-EC07 rev2", StringComparison.Ordinal);

        using var client = Client(tenantCode, DataManagerActor, "Draft ARC-01 rule pack versions A, B, then A");
        var (_, v1) = await PostRulePackAsync(client, contentA, ct);
        await ApproveRulePackViaHttpAsync(tenantCode, DataManagerActor, v1.Ref, "Approve ARC-01 v1 rule pack", ct);
        var (_, v2) = await PostRulePackAsync(client, contentB, ct);
        var before = await fixture.Standards.ListLibraryItemVersionsAsync(tenant, LibraryItemKind.RulePack, Arc01Key, ct);

        var (status, v3) = await PostRulePackAsync(client, contentA, ct);

        status.Should().Be(HttpStatusCode.Created);
        v3.Replayed.Should().BeFalse();
        v3.Version.Should().Be(3);
        v3.Status.Should().Be("Draft");
        v3.ContentHash.Should().Be(v1.ContentHash);
        v3.SourceSha256.Should().Be(Arc01ExpectedSha256);
        v3.Ref.Should().NotBe(v1.Ref).And.NotBe(v2.Ref);

        var (repeatStatus, repeat) = await PostRulePackAsync(client, contentA, ct);
        repeatStatus.Should().Be(HttpStatusCode.OK);
        repeat.Replayed.Should().BeTrue();
        repeat.Ref.Should().Be(v3.Ref);

        var after = await fixture.Standards.ListLibraryItemVersionsAsync(tenant, LibraryItemKind.RulePack, Arc01Key, ct);
        after.Select(v => v.Version).Should().Equal(3, 2, 1);
        foreach (var earlier in before)
        {
            var now = after.Single(v => v.Id == earlier.Id);
            now.Version.Should().Be(earlier.Version);
            now.Status.Should().Be(earlier.Status);
            now.ContentHash.Should().Be(earlier.ContentHash);
            now.VersionIndex.Should().Be(earlier.VersionIndex);
        }

        (await CountDraftAuditsAsync(tenant, ct)).Should().Be(3);
    }

    /// <summary>
    /// Two identical requests that arrive together write one version and one audit entry, both for a first draft and
    /// for a return to earlier content (CAD-3365).
    /// </summary>
    [Fact(DisplayName = "DraftRulePack_ConcurrentIdenticalRequests_WriteOneVersion")]
    [KernelRule("K-TX-3")]
    public async Task DraftRulePackConcurrentIdenticalRequestsWriteOneVersion()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(DataManagerActor, ["library_item.draft"], ct);
        var contentA = await LoadArc01RulePackAsync(ct);
        var contentB = contentA.Replace("ARC-01 collection edit checks EC01-EC07", "ARC-01 collection edit checks EC01-EC07 rev2", StringComparison.Ordinal);

        using var client = Client(tenantCode, DataManagerActor, "Draft the same ARC-01 rule pack twice at once");
        var expectedVersion = 0;
        foreach (var content in new[] { contentA, contentB, contentA })
        {
            expectedVersion++;
            var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PostRulePackAsync(client, content, ct)));

            results.Select(r => r.Body.Ref).Distinct(StringComparer.Ordinal).Should().ContainSingle();
            results.Should().OnlyContain(r => r.Body.Version == expectedVersion);
            results.Should().ContainSingle(r => r.Status == HttpStatusCode.Created);
            (await CountDraftAuditsAsync(tenant, ct)).Should().Be(expectedVersion);
        }

        (await fixture.Standards.ListLibraryItemVersionsAsync(tenant, LibraryItemKind.RulePack, Arc01Key, ct)).Should().HaveCount(3);
    }

    /// <summary>
    /// The same rules with other formatting replay the newest version, and the response names the digest the audit
    /// trail recorded for it, not the digest of the new request (CAD-3365).
    /// </summary>
    [Fact(DisplayName = "DraftRulePack_SameRulesOtherFormatting_ReturnsTheAuditedDigest")]
    [KernelRule("K-TX-3")]
    public async Task DraftRulePackSameRulesOtherFormattingReturnsTheAuditedDigest()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(DataManagerActor, ["library_item.draft"], ct);
        var content = await LoadArc01RulePackAsync(ct);
        var reformatted = JsonSerializer.Serialize(JsonDocument.Parse(content).RootElement);
        ComputeSha256(reformatted).Should().NotBe(Arc01ExpectedSha256);

        // The caller's reason already names the digest, and another one: the recorded digest must still be found.
        using var client = Client(tenantCode, DataManagerActor, $"Load {Arc01ExpectedSha256}, replacing {new string('a', 64)}");
        var (_, first) = await PostRulePackAsync(client, content, ct);
        var (status, replay) = await PostRulePackAsync(client, reformatted, ct);

        status.Should().Be(HttpStatusCode.OK);
        replay.Replayed.Should().BeTrue();
        replay.Ref.Should().Be(first.Ref);
        replay.SourceSha256.Should().Be(Arc01ExpectedSha256);

        await using var db = fixture.CreateAdminContext();
        var audit = await db.AuditEntries.AsNoTracking().SingleAsync(a => a.TenantId == tenant && a.AggregateType == "LibraryItem", ct);
        audit.ReasonForChange.Should().EndWith($"[sha256:{replay.SourceSha256}]");
    }

    /// <summary>A newest version that was not drafted from a file has no digest on record, so a replay names none.</summary>
    [Fact(DisplayName = "DraftRulePack_ReplayOfVersionWithoutRecordedDigest_ReturnsNoDigest")]
    public async Task DraftRulePackReplayOfVersionWithoutRecordedDigestReturnsNoDigest()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithGrantsAsync(DataManagerActor, ["library_item.draft"], ct);
        var content = await LoadArc01RulePackAsync(ct);
        var direct = await fixture.Sender.SendAsync(
            new DraftLibraryItem(
                tenant,
                LibraryItemId.New(),
                LibraryItemKind.RulePack,
                Arc01Key,
                "ARC-01 collection edit checks EC01-EC07",
                JsonDocument.Parse(content).RootElement,
                [],
                $"direct-{tenant.Value:N}",
                "Draft a rule pack without a source file"),
            cancellationToken: ct);
        direct.IsSuccess.Should().BeTrue(direct.Error?.Message);

        using var client = Client(tenantCode, DataManagerActor, "Load ARC-01 rule pack already in the library");
        var (status, replay) = await PostRulePackAsync(client, content, ct);

        status.Should().Be(HttpStatusCode.OK);
        replay.Replayed.Should().BeTrue();
        replay.Ref.Should().Be(NodeRef.For(direct.Value!.Id).ToString());
        replay.SourceSha256.Should().BeNull();
    }

    /// <summary>A caller without <c>library_item.draft</c> capability is refused with 403 Forbidden and zero writes.</summary>
    [Fact(DisplayName = "DraftRulePack_CallerWithoutCapability_IsForbiddenWithZeroWrites")]
    [KernelRule("K-AUTH-1")]
    public async Task DraftRulePackCallerWithoutCapabilityIsForbiddenWithZeroWrites()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantOnlyAsync(ct);
        var packContent = await LoadArc01RulePackAsync(ct);

        using var client = Client(tenantCode, UnprivilegedActor, "Attempt unauthorized rule pack draft");
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, packContent, Arc01ExpectedSha256),
            Json,
            ct);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, await response.Content.ReadAsStringAsync(ct));

        await AssertZeroLibraryItemWritesAsync(tenant, ct);
    }

    /// <summary>A rule pack drafted in Tenant A is invisible to Tenant B under PostgreSQL RLS.</summary>
    [Fact(DisplayName = "DraftRulePack_TenantIsolation_AnotherTenantSeesNothing")]
    [KernelRule("K-ID-2")]
    public async Task DraftRulePackTenantIsolationAnotherTenantSeesNothing()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenantA, codeA) = await ProvisionTenantWithGrantsAsync(DataManagerActor, ["library_item.draft"], ct);
        var (tenantB, codeB, studyB) = await ProvisionTenantAndStudyAsync(DataManagerActor, ["library_item.draft", "study.read"], ct);
        var packContent = await LoadArc01RulePackAsync(ct);

        using var clientA = Client(codeA, DataManagerActor, "Draft ARC-01 rule pack in Tenant A");
        using var draftResp = await clientA.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, packContent, Arc01ExpectedSha256),
            Json,
            ct);
        draftResp.StatusCode.Should().Be(HttpStatusCode.Created, await draftResp.Content.ReadAsStringAsync(ct));

        (await fixture.Standards.ListLibraryItemsAsync(tenantA, LibraryItemKind.RulePack, ct)).Should().ContainSingle();
        (await fixture.Standards.ListLibraryItemsAsync(tenantB, LibraryItemKind.RulePack, ct)).Should().BeEmpty();

        using var clientB = Client(codeB, DataManagerActor);
        using var listB = await clientB.GetAsync(
            new Uri($"/api/v1/kernel/studies/{NodeRef.For(studyB)}/rule-packs", UriKind.Relative),
            ct);
        var listBText = await listB.Content.ReadAsStringAsync(ct);
        listB.StatusCode.Should().Be(HttpStatusCode.OK, listBText);
        var packsB = JsonSerializer.Deserialize<KernelStudyRulePacksResponse>(listBText, Json)!;
        packsB.RulePacks.Should().BeEmpty();
        packsB.PinnedRulePackRefs.Should().BeEmpty();
    }

    /// <summary>
    /// An unapproved draft pack cannot be pinned, and once v1 is approved and pinned on a study,
    /// drafting v2 leaves the study pinned to v1.
    /// </summary>
    [Fact(DisplayName = "DraftRulePack_PinningAndLifecycle_UnapprovedRefusedAndPinnedStudyKeepsV1WhenV2Drafted")]
    public async Task DraftRulePackPinningAndLifecycleUnapprovedRefusedAndPinnedStudyKeepsV1WhenV2Drafted()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (_, tenantCode, studyId) = await ProvisionTenantAndStudyAsync(
            DataManagerActor,
            [
                "library_item.draft",
                "library_item.approve",
                "attestation.sign",
                "standard.register",
                "standard.approve",
                "study.declare_standards",
                "study.read",
            ],
            ct);
        var studyRef = NodeRef.For(studyId).ToString();
        var v1Content = await LoadArc01RulePackAsync(ct);

        using var client = Client(tenantCode, DataManagerActor, "Draft ARC-01 rule pack v1 for pinning test");
        using var draftV1 = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, v1Content, Arc01ExpectedSha256),
            Json,
            ct);
        draftV1.StatusCode.Should().Be(HttpStatusCode.Created, await draftV1.Content.ReadAsStringAsync(ct));
        var v1 = (await draftV1.Content.ReadFromJsonAsync<KernelDraftRulePackResponse>(Json, ct))!;

        // 1. Attempting to pin the unapproved draft must fail closed (422).
        using var pinDraftReq = new HttpRequestMessage(HttpMethod.Put, new Uri($"/api/v1/kernel/studies/{studyRef}/standards", UriKind.Relative))
        {
            Content = JsonContent.Create(new KernelDeclareStudyRulePacksRequest([v1.Ref]), options: Json),
        };
        pinDraftReq.Headers.Add(KernelObservationEndpoints.IdempotencyKeyHeader, $"pin-draft-{Guid.NewGuid():N}");
        using var pinDraftRes = await client.SendAsync(pinDraftReq, ct);
        var pinDraftBody = await pinDraftRes.Content.ReadAsStringAsync(ct);
        pinDraftRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, pinDraftBody);

        // 2. Approve v1 with step-up signature, then pin v1 to the study.
        await ApproveRulePackViaHttpAsync(tenantCode, DataManagerActor, v1.Ref, "Approve ARC-01 v1 before pinning", ct);

        using var pinApprovedReq = new HttpRequestMessage(HttpMethod.Put, new Uri($"/api/v1/kernel/studies/{studyRef}/standards", UriKind.Relative))
        {
            Content = JsonContent.Create(new KernelDeclareStudyRulePacksRequest([v1.Ref]), options: Json),
        };
        pinApprovedReq.Headers.Add(KernelObservationEndpoints.IdempotencyKeyHeader, $"pin-v1-{Guid.NewGuid():N}");
        using var pinApprovedRes = await client.SendAsync(pinApprovedReq, ct);
        var pinApprovedBody = await pinApprovedRes.Content.ReadAsStringAsync(ct);
        pinApprovedRes.StatusCode.Should().Be(HttpStatusCode.OK, pinApprovedBody);
        var pinnedState = JsonSerializer.Deserialize<KernelStudyRulePacksResponse>(pinApprovedBody, Json)!;
        pinnedState.PinnedRulePackRefs.Should().Equal(v1.Ref);

        // 3. Draft v2 with changed content; the study must remain pinned to v1.
        var v2Content = v1Content.Replace("ARC-01 collection edit checks EC01-EC07", "ARC-01 collection edit checks EC01-EC07 v2", StringComparison.Ordinal);
        using var draftV2 = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, v2Content, ComputeSha256(v2Content)),
            Json,
            ct);
        draftV2.StatusCode.Should().Be(HttpStatusCode.Created, await draftV2.Content.ReadAsStringAsync(ct));
        var v2 = (await draftV2.Content.ReadFromJsonAsync<KernelDraftRulePackResponse>(Json, ct))!;
        v2.Version.Should().Be(2);
        v2.Status.Should().Be("Draft");

        using var afterV2 = await client.GetAsync(new Uri($"/api/v1/kernel/studies/{studyRef}/rule-packs", UriKind.Relative), ct);
        afterV2.StatusCode.Should().Be(HttpStatusCode.OK, await afterV2.Content.ReadAsStringAsync(ct));
        var afterState = (await afterV2.Content.ReadFromJsonAsync<KernelStudyRulePacksResponse>(Json, ct))!;
        afterState.PinnedRulePackRefs.Should().Equal(v1.Ref);
        afterState.RulePacks.Single(p => p.Ref == v1.Ref).Pinned.Should().BeTrue();
        afterState.RulePacks.Single(p => p.Ref == v2.Ref).Pinned.Should().BeFalse();
    }

    private static async Task<(HttpStatusCode Status, KernelDraftRulePackResponse Body)> PostRulePackAsync(HttpClient client, string content, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/v1/kernel/rule-packs", UriKind.Relative),
            new KernelDraftRulePackRequest(Arc01Key, content, ComputeSha256(content)),
            Json,
            ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return (response.StatusCode, JsonSerializer.Deserialize<KernelDraftRulePackResponse>(text, Json)!);
    }

    private async Task<int> CountDraftAuditsAsync(TenantId tenant, CancellationToken ct)
    {
        await using var db = fixture.CreateAdminContext();
        return await db.AuditEntries.AsNoTracking()
            .CountAsync(a => a.TenantId == tenant && a.AggregateType == "LibraryItem" && a.Action == "Created", ct);
    }

    private async Task ApproveRulePackViaHttpAsync(
        string tenantCode,
        string actorId,
        string itemRef,
        string reason,
        CancellationToken ct)
    {
        using var approveClient = Client(tenantCode, actorId, reason);
        var sigToken = TestSecurityContext.CreateSigToken(
            actorId,
            KernelValidationEndpoints.ApproveLibraryItemAction(itemRef),
            KernelValidationEndpoints.ApproveLibraryItemSemanticAction);
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/kernel/library-items/{itemRef}/approve", UriKind.Relative))
        {
            Content = JsonContent.Create(new KernelApproveLibraryItemRequest(), options: Json),
        };
        req.Headers.Add(KernelObservationEndpoints.IdempotencyKeyHeader, $"approve-{Guid.NewGuid():N}");
        req.Headers.Add(GatewayHeaders.SigToken, sigToken);

        using var res = await approveClient.SendAsync(req, ct);
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync(ct));
    }

    private async Task AssertZeroLibraryItemWritesAsync(TenantId tenant, CancellationToken ct)
    {
        (await fixture.Standards.ListLibraryItemsAsync(tenant, LibraryItemKind.RulePack, ct)).Should().BeEmpty();
        await using var db = fixture.CreateAdminContext();
        (await db.AuditEntries.AsNoTracking()
            .CountAsync(a => a.TenantId == tenant && a.AggregateType == "LibraryItem", ct))
            .Should().Be(0);
    }

    private async Task<(TenantId TenantId, string TenantCode)> ProvisionTenantOnlyAsync(CancellationToken ct)
    {
        var tenant = TenantId.New();
        var code = $"T-RP-{Guid.NewGuid():N}"[..16];
        var res = await fixture.Sender.SendAsync(
            new ProvisionTenant(tenant, code, "RulePack Test Tenant", $"prov-{tenant.Value:N}", "Provision rule-pack test tenant"),
            cancellationToken: ct);
        res.IsSuccess.Should().BeTrue(res.Error?.Message);
        return (tenant, code);
    }

    private async Task<(TenantId TenantId, string TenantCode)> ProvisionTenantWithGrantsAsync(
        string actorId,
        string[] capabilities,
        CancellationToken ct)
    {
        var (tenant, code) = await ProvisionTenantOnlyAsync(ct);
        foreach (var capability in capabilities)
        {
            var grant = await fixture.Sender.SendAsync(
                new IssueGrant(
                    tenant,
                    GrantId.New(),
                    Actor.Person(actorId),
                    capability,
                    null,
                    AuthorityScope.Tenant(),
                    fixture.Clock.Advance(TimeSpan.FromSeconds(1)),
                    null,
                    false,
                    $"grant-{tenant.Value:N}-{actorId}-{capability}",
                    $"Grant {capability} for rule-pack test"),
                cancellationToken: ct);
            grant.IsSuccess.Should().BeTrue(grant.Error?.Message);
        }

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        return (tenant, code);
    }

    private async Task<(TenantId TenantId, string TenantCode, StudyId StudyId)> ProvisionTenantAndStudyAsync(
        string actorId,
        string[] capabilities,
        CancellationToken ct)
    {
        var (tenant, code) = await ProvisionTenantWithGrantsAsync(actorId, capabilities, ct);
        var sponsorId = OrganizationId.New();
        var sponsorRes = await fixture.Sender.SendAsync(
            new RegisterOrganization(tenant, sponsorId, $"SP-{Guid.NewGuid():N}"[..12], "RulePack Test Sponsor", OrganizationKind.Sponsor, $"org-{sponsorId.Value:N}", "Register test sponsor"),
            cancellationToken: ct);
        sponsorRes.IsSuccess.Should().BeTrue(sponsorRes.Error?.Message);

        var studyId = StudyId.New();
        var studyRes = await fixture.Sender.SendAsync(
            new RegisterStudy(tenant, studyId, sponsorId, $"ARC-{Guid.NewGuid():N}"[..12], "ARC-01 RulePack Test Study", "Phase I", $"study-{studyId.Value:N}", "Register test study"),
            cancellationToken: ct);
        studyRes.IsSuccess.Should().BeTrue(studyRes.Error?.Message);
        return (tenant, code, studyId);
    }

    private HttpClient Client(string tenantCode, string userId, string? changeReason = null)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseTestAuditCheckpointKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString));
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode, ChangeReason: changeReason));
    }

    private static async Task<string> LoadArc01RulePackAsync(CancellationToken ct)
    {
        var path = Path.Combine(FindRepoRoot(), "tests", "fixtures", "usdm", "arc01", "arc01-edit-checks.rulepack.json");
        return await File.ReadAllTextAsync(path, Encoding.UTF8, ct);
    }

    private static string ComputeSha256(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Cadence.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Unable to locate Cadence repository root.");
    }
}
