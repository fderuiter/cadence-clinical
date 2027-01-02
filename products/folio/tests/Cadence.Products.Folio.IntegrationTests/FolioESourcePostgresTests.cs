using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Execution;
using Cadence.Products.Folio.Contracts;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Folio.IntegrationTests;

/// <summary>
/// Real-PostgreSQL integration proofs for durable eSource attestation (<c>POST /api/v1/folio/esource</c>):
/// persistence across DbContext scopes, decoupled form references to canonical <c>Folio.Ecrf</c> collection instances,
/// forced tenant RLS isolation, single-use <c>X-Sig-Token</c> step-up replay protection, duplicate external-record
/// <c>409 Conflict</c>, and <see cref="IGxPClinicalWriteLock"/> <c>423 Locked</c> enforcement.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolioESourcePostgresTests(FolioPostgresFixture fixture)
    : IClassFixture<FolioPostgresFixture>
{
    private const string ESourceRoute = "/api/v1/folio/esource";
    private const string ESourceAction = "folio.esource.attest";

    /// <summary>Verifies eSource attestation durability, RLS isolation, signature token replay protection, duplicate rejection, and write lock enforcement.</summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task ESourceAttestation_PersistsAcrossScopes_EnforcesRlsReplayDuplicateAndWriteLock()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        ClinicalTenantId tenantAlpha = ClinicalTenantId.New();
        ClinicalTenantId tenantBeta = ClinicalTenantId.New();
        await FolioPostgresFixture.RegisterCanonicalTenantAsync(fixture.AdminDatabaseConnectionString!, tenantAlpha, ct);

        ClinicalStudyId studyKey = ClinicalStudyId.New();
        Guid canonicalEcrfFormId = Guid.CreateVersion7(); // Canonical Folio.Ecrf form resolved via IClinicalFormScopeResolver
        Guid canonicalEnrollmentId = Guid.CreateVersion7();
        var formScopeResolver = new StaticFormScopeResolver(
            new ClinicalFormScope(canonicalEcrfFormId, tenantAlpha.Value, studyKey.Value, canonicalEnrollmentId, "SITE-01", "SUBJ-001"));

        var lockGuard = new ControllableWriteLock();
        await using SingleProductTestHost host = await FolioPostgresFixture.StartLiveHostAsync(
            fixture.AdminDatabaseConnectionString!,
            builder => builder.ConfigureServices((services, _) =>
            {
                services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock>(lockGuard));
                services.Replace(ServiceDescriptor.Singleton<IClinicalFormScopeResolver>(formScopeResolver));
            }),
            ct);

        var investigator = TestSecurityContext.Identity("pi-esource-01", "Investigator") with
        {
            TenantId = tenantAlpha.ToString(),
            StudyIds = [studyKey.ToString()],
        };
        IGxPAuthorityStore authorityStore = host.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantAlpha, investigator.UserId, "folio.esource.attest");

        using HttpClient client = host.CreateSignedClient(investigator);

        var request = new FolioESourceAttestationRequest(
            tenantAlpha,
            studyKey,
            canonicalEcrfFormId,
            "EHR-FHIR-R4",
            "OBS-DURABLE-001",
            "{\"code\":\"8480-6\",\"value\":124}",
            "Dr. Jane PI",
            "Direct eSource attestation from EHR");

        // 1. Missing X-Sig-Token must fail closed with 401 Unauthorized.
        using (HttpResponseMessage unsigned = await client.PostAsJsonAsync(ESourceRoute, request, FolioPostgresFixture.SnakeCaseJson, ct))
        {
            string unsignedBody = await unsigned.Content.ReadAsStringAsync(ct);
            unsigned.StatusCode.Should().Be(HttpStatusCode.Unauthorized, unsignedBody);
        }

        // 2. Locked clinical scope must fail closed with 423 Locked.
        lockGuard.IsWritable = false;
        string lockedToken = TestSecurityContext.CreateSigToken(investigator.UserId, ESourceRoute, ESourceAction);
        using (HttpResponseMessage lockedRes = await SendSignedAsync(client, request, lockedToken, ct))
        {
            string lockedBody = await lockedRes.Content.ReadAsStringAsync(ct);
            lockedRes.StatusCode.Should().Be(HttpStatusCode.Locked, lockedBody);
        }

        lockGuard.IsWritable = true;

        // 3. Valid X-Sig-Token persists attestation to PostgreSQL and returns 200 OK.
        string validToken = TestSecurityContext.CreateSigToken(investigator.UserId, ESourceRoute, ESourceAction);
        FolioESourceSummary? attested;
        using (HttpResponseMessage okRes = await SendSignedAsync(client, request, validToken, ct))
        {
            string body = await okRes.Content.ReadAsStringAsync(ct);
            okRes.StatusCode.Should().Be(HttpStatusCode.OK, body);
            attested = JsonSerializer.Deserialize<FolioESourceSummary>(body, FolioPostgresFixture.SnakeCaseJson);
        }

        attested.Should().NotBeNull();
        attested!.FormId.Should().Be(canonicalEcrfFormId);
        attested.PayloadSha256.Should().HaveLength(64);
        attested.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        attested.AuditBlockHash.Should().NotBeNullOrWhiteSpace();

        // 4. Replaying the exact same X-Sig-Token must fail closed with 401 Unauthorized (durable consumed_signature_tokens).
        var secondExternalRequest = request with { ExternalRecordId = "OBS-DURABLE-002" };
        using (HttpResponseMessage replayRes = await SendSignedAsync(client, secondExternalRequest, validToken, ct))
        {
            replayRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 5. Duplicate (TenantId, StudyKey, SourceSystem, ExternalRecordId) with a fresh token returns 409 Conflict.
        string duplicateToken = TestSecurityContext.CreateSigToken(investigator.UserId, ESourceRoute, ESourceAction);
        using (HttpResponseMessage dupRes = await SendSignedAsync(client, request, duplicateToken, ct))
        {
            dupRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        // 6. Verify durability in a fresh PostgreSQL connection and forced tenant RLS isolation under the NOBYPASSRLS role.
        await using var appConn = new NpgsqlConnection(fixture.RlsConnectionString!);
        await appConn.OpenAsync(ct);

        // Tenant Alpha sees its persisted attestation and audit row.
        (await CountRowsForTenantAsync(appConn, tenantAlpha.Value, "folio_esource_attestations", ct)).Should().Be(1);
        (await CountRowsForTenantAsync(appConn, tenantAlpha.Value, "audit_log_entries", ct)).Should().BeGreaterThanOrEqualTo(1);

        // Tenant Beta sees zero rows due to forced PostgreSQL RLS.
        (await CountRowsForTenantAsync(appConn, tenantBeta.Value, "folio_esource_attestations", ct)).Should().Be(0);
    }

    private static async Task<long> CountRowsForTenantAsync(
        NpgsqlConnection conn,
        Guid tenantId,
        string tableName,
        CancellationToken ct)
    {
        await using (var setCmd = conn.CreateCommand())
        {
            setCmd.CommandText = "SELECT pg_catalog.set_config('cadence.tenant_id', @tenantText, false);";
            setCmd.Parameters.AddWithValue("tenantText", tenantId.ToString("D"));
            await setCmd.ExecuteNonQueryAsync(ct);
        }

        await using var countCmd = conn.CreateCommand();
        countCmd.CommandText = $"SELECT COUNT(*) FROM folio.{tableName};";
        object? scalar = await countCmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(scalar);
    }

    private static async Task<HttpResponseMessage> SendSignedAsync(
        HttpClient client,
        FolioESourceAttestationRequest payload,
        string sigToken,
        CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, ESourceRoute)
        {
            Content = JsonContent.Create(payload, options: FolioPostgresFixture.SnakeCaseJson),
        };
        message.Headers.Add(GatewayHeaders.SigToken, sigToken);
        return await client.SendAsync(message, ct);
    }

    private sealed class ControllableWriteLock : IGxPClinicalWriteLock
    {
        public bool IsWritable { get; set; } = true;

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(IsWritable);
    }

    private sealed class StaticFormScopeResolver(ClinicalFormScope scope) : IClinicalFormScopeResolver
    {
        public Task<ClinicalFormScope?> ResolveAsync(TenantId tenantId, Guid formId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ClinicalFormScope?>(
                tenantId.Value == scope.TenantId && formId == scope.FormId ? scope : null);
    }
}
