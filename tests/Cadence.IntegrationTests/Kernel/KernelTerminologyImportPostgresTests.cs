using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.References;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Knowledge;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// PostgreSQL 18 acceptance tests for the audited CDISC CT package import API (<c>CAD-3356</c>, <c>CORE-FEAT-719</c>):
/// single-transaction audited load with provenance, idempotent replay, conflict refusal, malformed input boundary
/// preservation, cross-tenant RLS invisibility, and <c>code_system.import_version</c> authorization enforcement.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelTerminologyImportPostgresTests(KernelPostgresFixture fixture) : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string AdminActor = "term-admin@terminology.test";
    private const string UnprivilegedActor = "viewer@terminology.test";
    private const string SourceWorkbookSha256 = "358580eb99b33bba6910046ccd33a46a650ec134b92e29515f9821b65d93230a"; // pragma: allowlist secret

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    /// <summary>
    /// Loading a CDISC CT package succeeds in one audited kernel transaction and records source file name,
    /// converted-file SHA-256, source-workbook SHA-256 digest, package identifier, version, actor, and reason.
    /// @req:PRD-SYS-001
    /// </summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_Succeeds_AndAuditsFullProvenanceInSingleTransaction")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task ImportCdiscCtPackageSucceedsAndAuditsFullProvenanceInSingleTransaction()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);
        const string reason = "Load CDISC SDTM CT 2024-09-27 for pilot";
        const string fileName = "SDTM_CT_2024-09-27.tsv";
        var expectedTsvSha = TerminologyFixtures.Sha256(TerminologyFixtures.CdiscCt);

        using var client = Client(tenantCode, AdminActor, reason);
        using var form = BuildMultipart(
            TerminologyFixtures.CdiscCt,
            fileName,
            package: "sdtmct",
            version: "2024-09-27",
            sourceWorkbookSha256: SourceWorkbookSha256,
            sourceUri: "docs/CDISC/Library/Terminology/SDTM_CT_2024-09-27.xlsx");

        using var response = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), form, ct);
        var bodyText = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.Created, bodyText);

        var loaded = JsonSerializer.Deserialize<KernelCdiscCtPackageImportResponse>(bodyText, Json)!;
        loaded.Package.Should().Be("sdtmct");
        loaded.Version.Should().Be("2024-09-27");
        loaded.FileName.Should().Be(fileName);
        loaded.Format.Should().Be("nci-evs-tsv");
        loaded.PackageSha256.Should().Be(expectedTsvSha);
        loaded.SourceWorkbookSha256.Should().Be(SourceWorkbookSha256);
        loaded.EntryCount.Should().Be(8);
        loaded.Replayed.Should().BeFalse();

        await using var db = fixture.CreateAdminContext();
        var audit = await db.AuditEntries.AsNoTracking()
            .SingleAsync(a => a.TenantId == tenant && a.AggregateType == "CodeSystemVersion", ct);
        audit.Action.Should().Be("Created");
        audit.ActorId.Should().Be(AdminActor);
        audit.ReasonForChange.Should().Be(reason);
        audit.Changes.Should().Contain(fileName);
        audit.Changes.Should().Contain(expectedTsvSha);
        audit.Changes.Should().Contain(SourceWorkbookSha256);
        audit.Changes.Should().Contain("sdtmct");
        audit.Changes.Should().Contain("2024-09-27");

        // Verify CodeSystem and CodeSystemVersion were committed in the exact same kernel command activity.
        var codeSystemAudit = await db.AuditEntries.AsNoTracking()
            .SingleAsync(a => a.TenantId == tenant && a.AggregateType == "CodeSystem", ct);
        codeSystemAudit.ActivityId.Should().Be(audit.ActivityId);
    }

    /// <summary>Loading the same file twice for the same package and version is idempotent and yields one version.</summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_SameFileTwice_IsIdempotentAndYieldsOneVersion")]
    public async Task ImportCdiscCtPackageSameFileTwiceIsIdempotentAndYieldsOneVersion()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);
        const string reason = "Idempotent CDISC SDTM CT load";

        using var client = Client(tenantCode, AdminActor, reason);
        using var firstForm = BuildMultipart(TerminologyFixtures.CdiscCt, "SDTM_CT_2024-09-27.tsv", "sdtmct", "2024-09-27", SourceWorkbookSha256);
        using var first = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), firstForm, ct);
        first.StatusCode.Should().Be(HttpStatusCode.Created, await first.Content.ReadAsStringAsync(ct));
        var firstPayload = (await first.Content.ReadFromJsonAsync<KernelCdiscCtPackageImportResponse>(Json, ct))!;

        using var secondForm = BuildMultipart(TerminologyFixtures.CdiscCt, "SDTM_CT_2024-09-27.tsv", "sdtmct", "2024-09-27", SourceWorkbookSha256);
        using var second = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), secondForm, ct);
        second.StatusCode.Should().Be(HttpStatusCode.OK, await second.Content.ReadAsStringAsync(ct));
        var secondPayload = (await second.Content.ReadFromJsonAsync<KernelCdiscCtPackageImportResponse>(Json, ct))!;

        secondPayload.Replayed.Should().BeTrue();
        secondPayload.CodeSystemVersionId.Should().Be(firstPayload.CodeSystemVersionId);

        await using var db = fixture.CreateContext(tenant);
        (await db.CodeSystemVersions.AsNoTracking().CountAsync(ct)).Should().Be(1);
    }

    /// <summary>Submitting different content under an existing package and version is refused with nothing changed.</summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_DifferentContentSameVersion_IsRefusedAndUnchanged")]
    public async Task ImportCdiscCtPackageDifferentContentSameVersionIsRefusedAndUnchanged()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);
        var originalSha = TerminologyFixtures.Sha256(TerminologyFixtures.CdiscCt);

        using var client = Client(tenantCode, AdminActor, "Load authoritative SDTM CT 2024-09-27");
        using var firstForm = BuildMultipart(TerminologyFixtures.CdiscCt, "SDTM_CT_2024-09-27.tsv", "sdtmct", "2024-09-27");
        using var first = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), firstForm, ct);
        first.StatusCode.Should().Be(HttpStatusCode.Created, await first.Content.ReadAsStringAsync(ct));

        var alteredTsv = Encoding.UTF8.GetBytes(
            "Code\tCodelist Code\tCodelist Extensible (Yes/No)\tCodelist Name\tCDISC Submission Value\tCDISC Synonym(s)\tCDISC Definition\tNCI Preferred Term\n"
            + "C99999\t\tNo\tAltered Codelist\tALT\tAltered\tAltered definition\tAltered\n");

        using var conflictForm = BuildMultipart(alteredTsv, "SDTM_CT_2024-09-27-altered.tsv", "sdtmct", "2024-09-27");
        using var conflict = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), conflictForm, ct);
        conflict.StatusCode.Should().Be(HttpStatusCode.Conflict, await conflict.Content.ReadAsStringAsync(ct));

        var effective = await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenant, KnownCodeSystems.SdtmCt, "2024-09-27", ct);
        effective.Should().NotBeNull();
        effective!.PackageSha256.Should().Be(originalSha);
        effective.EntryCount.Should().Be(8);
    }

    /// <summary>
    /// Submitting a malformed file is refused and leaves the existing effective release completely unchanged
    /// (<c>CORE-FEAT-719</c> boundary case).
    /// </summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_MalformedFile_IsRefusedAndLeavesEffectiveReleaseUnchanged")]
    public async Task ImportCdiscCtPackageMalformedFileIsRefusedAndLeavesEffectiveReleaseUnchanged()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);
        var originalSha = TerminologyFixtures.Sha256(TerminologyFixtures.CdiscCt);

        using var client = Client(tenantCode, AdminActor, "Load valid SDTM CT 2024-09-27");
        using var validForm = BuildMultipart(TerminologyFixtures.CdiscCt, "SDTM_CT_2024-09-27.tsv", "sdtmct", "2024-09-27");
        using var valid = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), validForm, ct);
        valid.StatusCode.Should().Be(HttpStatusCode.Created, await valid.Content.ReadAsStringAsync(ct));

        var malformedBytes = "Code\tNotTheRightColumn\nC12345\tBroken\n"u8.ToArray();
        using var malformedForm = BuildMultipart(malformedBytes, "broken.tsv", "sdtmct", "2025-03-28");
        using var malformed = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), malformedForm, ct);
        malformed.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, await malformed.Content.ReadAsStringAsync(ct));

        var effective = await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenant, KnownCodeSystems.SdtmCt, "2024-09-27", ct);
        effective.Should().NotBeNull();
        effective!.PackageSha256.Should().Be(originalSha);
        effective.EntryCount.Should().Be(8);
        (await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenant, KnownCodeSystems.SdtmCt, "2025-03-28", ct)).Should().BeNull();
    }

    /// <summary>A package loaded into Tenant A is completely invisible to Tenant B under PostgreSQL RLS.</summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_CrossTenantInvisibility_EnforcedUnderPostgresRls")]
    [KernelRule("K-ID-2")]
    public async Task ImportCdiscCtPackageCrossTenantInvisibilityEnforcedUnderPostgresRls()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenantA, codeA) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);
        var (tenantB, codeB) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);

        using var clientA = Client(codeA, AdminActor, "Load SDTM CT for Tenant A");
        using var form = BuildMultipart(TerminologyFixtures.CdiscCt, "SDTM_CT_2024-09-27.tsv", "sdtmct", "2024-09-27");
        using var loadResp = await clientA.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), form, ct);
        loadResp.StatusCode.Should().Be(HttpStatusCode.Created, await loadResp.Content.ReadAsStringAsync(ct));

        using var getA = await clientA.GetAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages/sdtmct/versions/2024-09-27", UriKind.Relative), ct);
        getA.StatusCode.Should().Be(HttpStatusCode.OK);

        using var clientB = Client(codeB, AdminActor);
        using var getB = await clientB.GetAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages/sdtmct/versions/2024-09-27", UriKind.Relative), ct);
        getB.StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenantA, KnownCodeSystems.SdtmCt, "2024-09-27", ct)).Should().NotBeNull();
        (await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenantB, KnownCodeSystems.SdtmCt, "2024-09-27", ct)).Should().BeNull();
    }

    /// <summary>A caller without <c>code_system.import_version</c> permission is refused with zero side effects.</summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_CallerWithoutPermission_IsRefusedWithZeroSideEffects")]
    [KernelRule("K-AUTH-1")]
    public async Task ImportCdiscCtPackageCallerWithoutPermissionIsRefusedWithZeroSideEffects()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantOnlyAsync(ct);

        using var client = Client(tenantCode, UnprivilegedActor, "Attempt unauthorized terminology load");
        using var form = BuildMultipart(TerminologyFixtures.CdiscCt, "SDTM_CT_2024-09-27.tsv", "sdtmct", "2024-09-27");
        using var response = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), form, ct);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, await response.Content.ReadAsStringAsync(ct));

        (await fixture.ConceptRegistry.FindCodeSystemAsync(tenant, KnownCodeSystems.SdtmCt, ct)).Should().BeNull();
        (await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenant, KnownCodeSystems.SdtmCt, "2024-09-27", ct)).Should().BeNull();

        await using var db = fixture.CreateAdminContext();
        (await db.AuditEntries.AsNoTracking().CountAsync(a => a.TenantId == tenant && a.AggregateType == "CodeSystemVersion", ct)).Should().Be(0);
    }

    /// <summary>Omitting or leaving <c>expected_sha256</c> blank returns <c>400 Bad Request</c> with zero side effects.</summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_MissingOrBlankExpectedSha256_ReturnsBadRequestWithZeroSideEffects")]
    public async Task ImportCdiscCtPackageMissingOrBlankExpectedSha256ReturnsBadRequestWithZeroSideEffects()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);

        using var client = Client(tenantCode, AdminActor, "Attempt terminology load without expected_sha256");
        using var missingForm = BuildMultipart(
            TerminologyFixtures.CdiscCt,
            "SDTM_CT_2024-09-27.tsv",
            "sdtmct",
            "2024-09-27",
            includeExpectedSha256: false);
        using var missingResponse = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), missingForm, ct);
        missingResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest, await missingResponse.Content.ReadAsStringAsync(ct));

        using var blankForm = BuildMultipart(
            TerminologyFixtures.CdiscCt,
            "SDTM_CT_2024-09-27.tsv",
            "sdtmct",
            "2024-09-27",
            expectedSha256: "   ");
        using var blankResponse = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), blankForm, ct);
        blankResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest, await blankResponse.Content.ReadAsStringAsync(ct));

        (await fixture.ConceptRegistry.FindCodeSystemAsync(tenant, KnownCodeSystems.SdtmCt, ct)).Should().BeNull();
        (await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenant, KnownCodeSystems.SdtmCt, "2024-09-27", ct)).Should().BeNull();

        await using var db = fixture.CreateAdminContext();
        (await db.AuditEntries.AsNoTracking().CountAsync(a => a.TenantId == tenant && a.AggregateType == "CodeSystemVersion", ct)).Should().Be(0);
    }

    /// <summary>Supplying a mismatched <c>expected_sha256</c> digest over HTTP is refused with zero side effects.</summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_MismatchedExpectedSha256_IsRefusedWithZeroSideEffects")]
    public async Task ImportCdiscCtPackageMismatchedExpectedSha256IsRefusedWithZeroSideEffects()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);

        using var client = Client(tenantCode, AdminActor, "Attempt terminology load with wrong expected_sha256");
        using var form = BuildMultipart(
            TerminologyFixtures.CdiscCt,
            "SDTM_CT_2024-09-27.tsv",
            "sdtmct",
            "2024-09-27",
            expectedSha256: new string('0', 64));
        using var response = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), form, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, body);
        body.Should().Contain(KnowledgeErrors.PackageChecksumMismatch.Code);

        (await fixture.ConceptRegistry.FindCodeSystemAsync(tenant, KnownCodeSystems.SdtmCt, ct)).Should().BeNull();
        (await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenant, KnownCodeSystems.SdtmCt, "2024-09-27", ct)).Should().BeNull();

        await using var db = fixture.CreateAdminContext();
        (await db.AuditEntries.AsNoTracking().CountAsync(a => a.TenantId == tenant && a.AggregateType == "CodeSystemVersion", ct)).Should().Be(0);
    }

    /// <summary>Uploading a file under a multipart field name other than <c>file</c> returns <c>400 Bad Request</c> with zero side effects.</summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_WrongMultipartFileFieldName_ReturnsBadRequestWithZeroSideEffects")]
    public async Task ImportCdiscCtPackageWrongMultipartFileFieldNameReturnsBadRequestWithZeroSideEffects()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, tenantCode) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);

        using var client = Client(tenantCode, AdminActor, "Attempt terminology load with wrongly named file field");
        using var form = BuildMultipart(
            TerminologyFixtures.CdiscCt,
            "SDTM_CT_2024-09-27.tsv",
            "sdtmct",
            "2024-09-27",
            fileFieldName: "payload");
        using var response = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), form, ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(ct));

        (await fixture.ConceptRegistry.FindCodeSystemAsync(tenant, KnownCodeSystems.SdtmCt, ct)).Should().BeNull();
        (await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenant, KnownCodeSystems.SdtmCt, "2024-09-27", ct)).Should().BeNull();

        await using var db = fixture.CreateAdminContext();
        (await db.AuditEntries.AsNoTracking().CountAsync(a => a.TenantId == tenant && a.AggregateType == "CodeSystemVersion", ct)).Should().Be(0);
    }

    /// <summary>
    /// Full <c>SDTM_CT_2024-09-27.xlsx</c> converted via the reproducible script (12,713,740 bytes, 43,976 entries)
    /// passes the Kernel API multipart payload size limit and persists all entries in one audited transaction.
    /// </summary>
    [Fact(DisplayName = "ImportCdiscCtPackage_FullSdtmCt20240927_LoadsAll43976EntriesAndPassesPayloadSizeGate")]
    public async Task ImportCdiscCtPackageFullSdtmCt20240927LoadsAll43976EntriesAndPassesPayloadSizeGate()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var repoRoot = FindRepoRoot();
        var scriptPath = Path.Combine(repoRoot, "scripts", "convert-cdisc-ct-xlsx-to-tsv.mjs");
        var workbookPath = Path.Combine(repoRoot, "docs", "CDISC", "Library", "Terminology", "SDTM_CT_2024-09-27.xlsx");
        var tempTsv = Path.Combine(Path.GetTempPath(), $"cadence-sdtm-ct-pg-{Guid.NewGuid():N}.tsv");

        try
        {
            var psi = new ProcessStartInfo("node")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(scriptPath);
            psi.ArgumentList.Add(workbookPath);
            psi.ArgumentList.Add(tempTsv);

            using (var proc = Process.Start(psi))
            {
                proc.Should().NotBeNull();
                var stderr = await proc!.StandardError.ReadToEndAsync(ct);
                await proc.WaitForExitAsync(ct);
                proc.ExitCode.Should().Be(0, stderr);
            }

            var tsvBytes = await File.ReadAllBytesAsync(tempTsv, ct);
            tsvBytes.Length.Should().Be(12_713_740);

            var (tenant, tenantCode) = await ProvisionTenantWithImportGrantAsync(AdminActor, ct);
            using var client = Client(tenantCode, AdminActor, "Load full SDTM_CT_2024-09-27 release");
            using var form = BuildMultipart(
                tsvBytes,
                "SDTM_CT_2024-09-27.tsv",
                "sdtmct",
                "2024-09-27",
                sourceWorkbookSha256: SourceWorkbookSha256);

            using var response = await client.PostAsync(new Uri("/api/v1/kernel/terminology/cdisc-ct/packages", UriKind.Relative), form, ct);
            response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(ct));

            var payload = await response.Content.ReadFromJsonAsync<KernelCdiscCtPackageImportResponse>(Json, ct);
            payload.Should().NotBeNull();
            payload!.EntryCount.Should().Be(43_976);
            payload.PackageSha256.Should().Be("4d8953d90674dc5ca72580c46ab179871a30c152312ce3329ce75cd23938c1b5"); // pragma: allowlist secret
            payload.SourceWorkbookSha256.Should().Be(SourceWorkbookSha256);

            var stored = await fixture.ConceptRegistry.FindCodeSystemVersionAsync(tenant, KnownCodeSystems.SdtmCt, "2024-09-27", ct);
            stored.Should().NotBeNull();
            stored!.EntryCount.Should().Be(43_976);
        }
        finally
        {
            if (File.Exists(tempTsv))
            {
                File.Delete(tempTsv);
            }
        }
    }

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

    private async Task<(TenantId TenantId, string TenantCode)> ProvisionTenantOnlyAsync(CancellationToken ct)
    {
        var tenant = TenantId.New();
        var code = $"T-CT-{Guid.NewGuid():N}"[..16];
        var res = await fixture.Sender.SendAsync(
            new ProvisionTenant(tenant, code, "Terminology Test Tenant", $"prov-{tenant.Value:N}", "Provision terminology test tenant"),
            cancellationToken: ct);
        res.IsSuccess.Should().BeTrue(res.Error?.Message);
        return (tenant, code);
    }

    private async Task<(TenantId TenantId, string TenantCode)> ProvisionTenantWithImportGrantAsync(string actorId, CancellationToken ct)
    {
        var (tenant, code) = await ProvisionTenantOnlyAsync(ct);
        var grant = await fixture.Sender.SendAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                Actor.Person(actorId),
                "code_system.import_version",
                null,
                AuthorityScope.Tenant(),
                fixture.Clock.Advance(TimeSpan.FromSeconds(1)),
                null,
                false,
                $"grant-{tenant.Value:N}-{actorId}",
                "Grant terminology import capability"),
            cancellationToken: ct);
        grant.IsSuccess.Should().BeTrue(grant.Error?.Message);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        return (tenant, code);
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

    private static MultipartFormDataContent BuildMultipart(
        byte[] content,
        string fileName,
        string package,
        string version,
        string? sourceWorkbookSha256 = null,
        string? sourceUri = null,
        string? expectedSha256 = null,
        bool includeExpectedSha256 = true,
        string fileFieldName = "file")
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(content);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/tab-separated-values");
        form.Add(fileContent, fileFieldName, fileName);
        form.Add(new StringContent(package), "package");
        form.Add(new StringContent(version), "version");
        if (includeExpectedSha256)
        {
            form.Add(new StringContent(expectedSha256 ?? TerminologyFixtures.Sha256(content)), "expected_sha256");
        }

        if (!string.IsNullOrWhiteSpace(sourceWorkbookSha256))
        {
            form.Add(new StringContent(sourceWorkbookSha256), "source_workbook_sha256");
        }

        if (!string.IsNullOrWhiteSpace(sourceUri))
        {
            form.Add(new StringContent(sourceUri), "source_uri");
        }

        return form;
    }
}
