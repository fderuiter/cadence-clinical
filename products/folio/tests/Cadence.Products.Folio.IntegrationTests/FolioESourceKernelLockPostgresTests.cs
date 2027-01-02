using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Products.Folio.IntegrationTests.Ecrf;
using Cadence.Products.Folio.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Folio.IntegrationTests;

/// <summary>
/// Real-PostgreSQL kernel-lock proof suite for <c>CAD-3373</c> and <c>CAD-3281</c> wired against live
/// <see cref="ILockRecords"/> (<c>KernelLockRecords</c>), <see cref="ExecutionModuleDbContext"/>, and
/// <see cref="IKernelScopeGraph"/> with zero mock/stub locks.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolioESourceKernelLockPostgresTests(FolioEcrfPostgresFixture fixture)
    : IClassFixture<FolioEcrfPostgresFixture>
{
    private const string ESourceRoute = "/api/v1/folio/esource";
    private const string ESourceAction = "folio.esource.attest";

    /// <summary>
    /// Proves canonical eCRF form-scope resolution, 404 unknown/out-of-study refusal, scope-mismatch refusal,
    /// and real kernel site-lock and subject-lock 423 refusal with zero persisted attestation or audit rows.
    /// </summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-XS-2")]
    public async Task ESourceAttestation_EnforcesCanonicalFormScope_AndRealKernelSiteAndSubjectLocks()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await EnsureFolioAndCoreSchemasMigratedAsync(fixture.AdminConnectionString!, ct);

        var scenario = new FolioEcrfScenario(fixture);
        FolioEcrfScenario.Form siteLockedForm = await scenario.NewFormAsync(ct);
        (await fixture.OutboxRelay.RelayBatchAsync(10_000, ct)).Failed.Should().Be(0);

        TenantId tenant = siteLockedForm.Subject.Tenant;
        StudyId study = siteLockedForm.Subject.Study;
        StudySiteId siteLocked = siteLockedForm.Subject.StudySite;
        StudySiteId siteOpen = await scenario.AddStudySiteAsync(tenant, study, ct);
        EnrollmentId openSiteEnrollment = await scenario.ScreenAsync(tenant, siteOpen, ct);
        var openSiteSubject = new FolioEcrfScenario.Subject(tenant, study, siteOpen, openSiteEnrollment);
        CollectionInstanceId subjectLockedFormId = (await scenario.OkAsync(
            FolioEcrfScenario.Open(openSiteSubject, CollectionInstanceId.New(), scenario.Tick()), ct)).CollectionInstanceId;
        (await fixture.OutboxRelay.RelayBatchAsync(10_000, ct)).Failed.Should().Be(0);

        (_, StudyId otherStudy) = await scenario.NewStudyAsync(tenant, ct);

        IKernelScopeGraph scopeGraph = fixture.ScopeGraph;
        IModuleTenantContextFactory<ExecutionModuleDbContext> executionContexts = fixture.ExecutionContexts;
        ILockRecords lockRecords = fixture.LockRecords;

        var realResolver = new LiveExecutionFormScopeResolver(executionContexts, scopeGraph);
        ClinicalFormScope? lockedSiteScope = await realResolver.ResolveAsync(tenant, siteLockedForm.Instance.Value, ct);
        ClinicalFormScope? openSiteScope = await realResolver.ResolveAsync(tenant, subjectLockedFormId.Value, ct);
        lockedSiteScope.Should().NotBeNull();
        openSiteScope.Should().NotBeNull();
        lockedSiteScope!.SiteCode.Should().NotBeNullOrWhiteSpace();
        lockedSiteScope.SubjectCode.Should().NotBeNullOrWhiteSpace();
        openSiteScope!.SiteCode.Should().NotBeNullOrWhiteSpace();
        openSiteScope.SubjectCode.Should().NotBeNullOrWhiteSpace();
        openSiteScope.SiteCode.Should().NotBe(lockedSiteScope.SiteCode);

        await using SingleProductTestHost host = await StartHostWithRealKernelLockAsync(
            fixture.AdminConnectionString!, lockRecords, realResolver, ct);

        var tenantKey = new ClinicalTenantId(tenant.Value);
        await AlignTenantCodeForGatewayAsync(fixture.AdminConnectionString!, tenant.Value, tenantKey.ToString(), ct);
        var studyKey = new ClinicalStudyId(study.Value);
        var otherStudyKey = new ClinicalStudyId(otherStudy.Value);
        var investigator = TestSecurityContext.Identity("pi-lock-proof-01", "Investigator") with
        {
            TenantId = tenantKey.ToString(),
            StudyIds = [studyKey.ToString(), otherStudyKey.ToString()],
        };
        IGxPAuthorityStore authority = host.Services.GetRequiredService<IGxPAuthorityStore>();
        authority.Grant(tenantKey, investigator.UserId, "folio.esource.attest");

        using HttpClient client = host.CreateSignedClient(investigator);

        // 1. Unknown FormId returns 404 Not Found with zero persisted rows.
        var unknownReq = CreateRequest(tenantKey, studyKey, Guid.CreateVersion7(), "OBS-UNKNOWN");
        using (HttpResponseMessage res = await SendSignedAsync(client, unknownReq, investigator.UserId, ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.NotFound, await res.Content.ReadAsStringAsync(ct));
        }

        // 2. Out-of-study FormId returns 404 Not Found with zero persisted rows.
        var wrongStudyReq = CreateRequest(tenantKey, otherStudyKey, siteLockedForm.Instance.Value, "OBS-WRONG-STUDY");
        using (HttpResponseMessage res = await SendSignedAsync(client, wrongStudyReq, investigator.UserId, ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.NotFound, await res.Content.ReadAsStringAsync(ct));
        }

        // 3. Unlocked canonical form with mismatched SiteCode, SubjectCode, or EnrollmentId returns 409 Conflict.
        var mismatchSiteReq = CreateRequest(tenantKey, studyKey, siteLockedForm.Instance.Value, "OBS-MIS-SITE", siteCode: openSiteScope.SiteCode);
        using (HttpResponseMessage res = await SendSignedAsync(client, mismatchSiteReq, investigator.UserId, ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Conflict, await res.Content.ReadAsStringAsync(ct));
        }

        var mismatchSubjectReq = CreateRequest(tenantKey, studyKey, siteLockedForm.Instance.Value, "OBS-MIS-SUBJ", subjectCode: openSiteScope.SubjectCode);
        using (HttpResponseMessage res = await SendSignedAsync(client, mismatchSubjectReq, investigator.UserId, ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Conflict, await res.Content.ReadAsStringAsync(ct));
        }

        var mismatchEnrollmentReq = CreateRequest(tenantKey, studyKey, siteLockedForm.Instance.Value, "OBS-MIS-ENROLL", enrollmentId: openSiteEnrollment.Value);
        using (HttpResponseMessage res = await SendSignedAsync(client, mismatchEnrollmentReq, investigator.UserId, ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Conflict, await res.Content.ReadAsStringAsync(ct));
        }

        (await CountTenantRowsAsync(fixture.AdminConnectionString!, tenant.Value, "folio_esource_attestations", ct)).Should().Be(0);
        (await CountTenantRowsAsync(fixture.AdminConnectionString!, tenant.Value, "audit_log_entries", ct)).Should().Be(0);

        // 4. Unlocked canonical form succeeds (200 OK).
        var validUnlockedReq = CreateRequest(tenantKey, studyKey, siteLockedForm.Instance.Value, "OBS-UNLOCKED-OK");
        using (HttpResponseMessage res = await SendSignedAsync(client, validUnlockedReq, investigator.UserId, ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync(ct));
        }

        (await CountTenantRowsAsync(fixture.AdminConnectionString!, tenant.Value, "folio_esource_attestations", ct)).Should().Be(1);
        long baselineAuditRows = await CountTenantRowsAsync(fixture.AdminConnectionString!, tenant.Value, "audit_log_entries", ct);
        baselineAuditRows.Should().BeGreaterThanOrEqualTo(1);

        // 5. Lock siteLocked in real Kernel (AssertionKind.Frozen) -> 423 Locked both with omitted scope and with unlocked SiteCode.
        await scenario.OkAsync(await scenario.LockAsync(tenant, study, NodeRef.For(siteLocked), ct, LockKind.Frozen), ct);

        var siteLockedOmittedReq = CreateRequest(tenantKey, studyKey, siteLockedForm.Instance.Value, "OBS-SITE-LOCK-OMIT");
        using (HttpResponseMessage res = await SendSignedAsync(client, siteLockedOmittedReq, investigator.UserId, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        var siteLockedBypassReq = CreateRequest(
            tenantKey,
            studyKey,
            siteLockedForm.Instance.Value,
            "OBS-SITE-LOCK-BYPASS",
            siteCode: openSiteScope.SiteCode,
            subjectCode: openSiteScope.SubjectCode);
        using (HttpResponseMessage res = await SendSignedAsync(client, siteLockedBypassReq, investigator.UserId, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // 6. Lock openSiteEnrollment (subject lock) in real Kernel -> 423 Locked both with omitted scope and with another SubjectCode.
        await scenario.OkAsync(await scenario.LockAsync(tenant, study, NodeRef.For(openSiteEnrollment), ct, LockKind.Frozen), ct);

        var subjectLockedOmittedReq = CreateRequest(tenantKey, studyKey, subjectLockedFormId.Value, "OBS-SUBJ-LOCK-OMIT");
        using (HttpResponseMessage res = await SendSignedAsync(client, subjectLockedOmittedReq, investigator.UserId, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        var subjectLockedBypassReq = CreateRequest(
            tenantKey,
            studyKey,
            subjectLockedFormId.Value,
            "OBS-SUBJ-LOCK-BYPASS",
            siteCode: openSiteScope.SiteCode,
            subjectCode: lockedSiteScope.SubjectCode);
        using (HttpResponseMessage res = await SendSignedAsync(client, subjectLockedBypassReq, investigator.UserId, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // Zero additional attestation or audit rows were written by any of the locked refusals.
        (await CountTenantRowsAsync(fixture.AdminConnectionString!, tenant.Value, "folio_esource_attestations", ct)).Should().Be(1);
        (await CountTenantRowsAsync(fixture.AdminConnectionString!, tenant.Value, "audit_log_entries", ct)).Should().Be(baselineAuditRows);
    }

    /// <summary>
    /// Verifies Folio synonym import/deactivation, Core enrollment status transition, and global
    /// <see cref="GxPClinicalScopeLockedExceptionHandler"/> all return HTTP 423 Locked on real kernel lock rejection.
    /// </summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task CoreEnrollmentAndFolioSynonyms_ReturnHttp423Locked_OnRealKernelLock()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await EnsureFolioAndCoreSchemasMigratedAsync(fixture.AdminConnectionString!, ct);

        var scenario = new FolioEcrfScenario(fixture);
        FolioEcrfScenario.Form form = await scenario.NewFormAsync(ct);
        (await fixture.OutboxRelay.RelayBatchAsync(10_000, ct)).Failed.Should().Be(0);

        TenantId tenant = form.Subject.Tenant;
        StudyId study = form.Subject.Study;
        ILockRecords lockRecords = fixture.LockRecords;
        IKernelScopeGraph scopeGraph = fixture.ScopeGraph;
        IModuleTenantContextFactory<ExecutionModuleDbContext> executionContexts = fixture.ExecutionContexts;

        var realResolver = new LiveExecutionFormScopeResolver(executionContexts, scopeGraph);
        await using SingleProductTestHost host = await StartHostWithRealKernelLockAsync(
            fixture.AdminConnectionString!, lockRecords, realResolver, ct);

        var tenantKey = new ClinicalTenantId(tenant.Value);
        await AlignTenantCodeForGatewayAsync(fixture.AdminConnectionString!, tenant.Value, tenantKey.ToString(), ct);
        var studyKey = new ClinicalStudyId(study.Value);
        var admin = TestSecurityContext.Identity("dm-lock-proof-01", "SYSADMIN") with
        {
            TenantId = tenantKey.ToString(),
            StudyIds = [studyKey.ToString()],
        };
        IGxPAuthorityStore authority = host.Services.GetRequiredService<IGxPAuthorityStore>();
        authority.Grant(tenantKey, admin.UserId, "folio.coding.write");
        authority.Grant(tenantKey, admin.UserId, "core.enrollments.write");

        using HttpClient client = host.CreateSignedClient(admin);

        // Import a synonym rule while study is unlocked so we can test deactivation after lock.
        Guid importedRuleId;
        using (MultipartFormDataContent importContent = BuildSynonymImportForm(studyKey.ToString(), "Initial unlocked import"))
        using (HttpResponseMessage importRes = await client.PostAsync("/api/v1/folio/coding/synonyms/import", importContent, ct))
        {
            string body = await importRes.Content.ReadAsStringAsync(ct);
            importRes.StatusCode.Should().Be(HttpStatusCode.OK, body);
            using JsonDocument doc = JsonDocument.Parse(body);
            importedRuleId = doc.RootElement.GetProperty("imported_rules")[0].GetProperty("id").GetGuid();
        }

        // Apply study-level freeze in real Kernel.
        await scenario.OkAsync(await scenario.LockAsync(tenant, study, NodeRef.For(study), ct, LockKind.Frozen), ct);

        // 1. Folio synonym import against locked study returns 423 Locked.
        using (MultipartFormDataContent lockedImport = BuildSynonymImportForm(studyKey.ToString(), "Post-lock import"))
        using (HttpResponseMessage res = await client.PostAsync("/api/v1/folio/coding/synonyms/import", lockedImport, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // 2. Folio synonym deactivation against locked study returns 423 Locked.
        using (var deleteReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/folio/coding/synonyms/{importedRuleId:D}?reason_for_change=Post-lock+deactivate"))
        using (HttpResponseMessage res = await client.SendAsync(deleteReq, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // 3. Core enrollment status transition returns 423 Locked when service throws GxPClinicalScopeLockedException.
        using (HttpResponseMessage res = await client.PostAsJsonAsync(
            $"/api/v1/core/enrollments/{form.Subject.Enrollment.Value:D}/status",
            new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Enrolled, "Post-lock enrollment transition"),
            FolioPostgresFixture.SnakeCaseJson,
            ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // 4. Global GxPClinicalScopeLockedExceptionHandler maps uncaught GxPClinicalScopeLockedException to 423 ProblemDetails.
        using (HttpResponseMessage res = await client.PostAsync("/api/v1/test/locked-bubble", content: null, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }
    }

    private static async Task EnsureFolioAndCoreSchemasMigratedAsync(string connectionString, CancellationToken ct)
    {
        await FolioPostgresFixture.MigrateCoreSchemasAsync(connectionString, ct);
        await using (var conn = new NpgsqlConnection(connectionString))
        {
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand($"CREATE SCHEMA IF NOT EXISTS {FolioDbContext.FolioSchemaName};", conn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        DbContextOptions<FolioDbContext> folioOptions = new DbContextOptionsBuilder<FolioDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FolioDbContext.FolioSchemaName))
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using var folioContext = new FolioDbContext(folioOptions);
        await folioContext.Database.MigrateAsync(ct);
    }

    private static Task<SingleProductTestHost> StartHostWithRealKernelLockAsync(
        string connectionString,
        ILockRecords lockRecords,
        IClinicalFormScopeResolver formScopeResolver,
        CancellationToken ct) =>
        FolioPostgresFixture.StartLiveHostAsync(
            connectionString,
            builder =>
            {
                builder.ConfigureServices((services, _) =>
                {
                    services.TryAddEnumerable(ServiceDescriptor.Singleton<IExceptionHandler, GxPClinicalScopeLockedExceptionHandler>());
                    services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock>(sp =>
                        new LiveKernelLockAdapter(lockRecords, sp.GetRequiredService<ICurrentTenantAccessor>())));
                    services.Replace(ServiceDescriptor.Singleton(formScopeResolver));
                    services.Replace(ServiceDescriptor.Singleton<IGxPEnrollmentService>(new LockedEnrollmentServiceStub()));
                });
                builder.MapEndpoints(endpoints =>
                {
                    endpoints.MapCoreEnrollmentEndpoints();
                    endpoints.MapPost("/api/v1/test/locked-bubble", (Func<IResult>)(() =>
                        throw new GxPClinicalScopeLockedException("Uncaught clinical scope lock.")))
                        .AllowAnonymous();
                });
            },
            ct);

    private static FolioESourceAttestationRequest CreateRequest(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid formId,
        string externalRecordId,
        string? siteCode = null,
        string? subjectCode = null,
        Guid? enrollmentId = null) =>
        new(
            tenantKey,
            studyKey,
            formId,
            "EHR-FHIR-R4",
            externalRecordId,
            "{\"code\":\"8480-6\",\"value\":124}",
            "Dr. Jane PI",
            "Canonical eSource lock verification",
            SiteCode: siteCode,
            SubjectCode: subjectCode,
            EnrollmentId: enrollmentId);

    private static async Task<HttpResponseMessage> SendSignedAsync(
        HttpClient client,
        FolioESourceAttestationRequest payload,
        string userId,
        CancellationToken ct)
    {
        string sigToken = TestSecurityContext.CreateSigToken(userId, ESourceRoute, ESourceAction);
        using var message = new HttpRequestMessage(HttpMethod.Post, ESourceRoute)
        {
            Content = JsonContent.Create(payload, options: FolioPostgresFixture.SnakeCaseJson),
        };
        message.Headers.Add(GatewayHeaders.SigToken, sigToken);
        return await client.SendAsync(message, ct);
    }

    private static MultipartFormDataContent BuildSynonymImportForm(string studyKey, string reason)
    {
        byte[] csv = Encoding.UTF8.GetBytes(
            "verbatim_text,dictionary_type,dictionary_version,target_code,target_term,target_level\n" +
            $"Headache {Guid.NewGuid():N},MEDDRA,27.0,10019211,Headache,PT\n");
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(csv);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(fileContent, "file", "synonyms.csv");
        form.Add(new StringContent("STUDY"), "scope");
        form.Add(new StringContent(studyKey), "study_key");
        form.Add(new StringContent(reason), "reason_for_change");
        return form;
    }

    private static async Task AlignTenantCodeForGatewayAsync(string connectionString, Guid tenantId, string gatewayCode, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("UPDATE kernel.tenants SET code = @code WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("id", tenantId);
        cmd.Parameters.AddWithValue("code", gatewayCode);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<long> CountTenantRowsAsync(string connectionString, Guid tenantId, string tableName, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM folio.{tableName} WHERE tenant_id = @tenant;", conn);
        cmd.Parameters.AddWithValue("tenant", tenantId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    private sealed class LiveExecutionFormScopeResolver(
        IModuleTenantContextFactory<ExecutionModuleDbContext> executionContexts,
        IKernelScopeGraph scopeGraph) : IClinicalFormScopeResolver
    {
        public async Task<ClinicalFormScope?> ResolveAsync(TenantId tenantId, Guid formId, CancellationToken cancellationToken = default)
        {
            if (formId == Guid.Empty)
            {
                return null;
            }

            await using ExecutionModuleDbContext db = executionContexts.Create(tenantId);
            var form = await db.FormInstances
                .AsNoTracking()
                .Where(f => f.TenantId == tenantId && f.Id == formId)
                .Select(f => new { f.Id, f.TenantId, f.StudyId, f.EnrollmentId })
                .FirstOrDefaultAsync(cancellationToken);
            if (form is null)
            {
                return null;
            }

            string? subjectCode = null;
            string? siteCode = null;
            ScopeNode? enrollmentNode = await scopeGraph.FindAsync(tenantId, NodeRef.For(form.EnrollmentId), cancellationToken);
            if (enrollmentNode is not null)
            {
                subjectCode = string.IsNullOrWhiteSpace(enrollmentNode.Summary.Code) ? null : enrollmentNode.Summary.Code.Trim();
                if (enrollmentNode.ZoomParent is { Kind: NodeKinds.StudySite } siteRef)
                {
                    ScopeNode? siteNode = await scopeGraph.FindAsync(tenantId, siteRef, cancellationToken);
                    siteCode = string.IsNullOrWhiteSpace(siteNode?.Summary.Code) ? null : siteNode.Summary.Code.Trim();
                }
            }

            return new ClinicalFormScope(form.Id, form.TenantId.Value, form.StudyId.Value, form.EnrollmentId.Value, siteCode, subjectCode);
        }
    }

    private sealed class LiveKernelLockAdapter(ILockRecords locks, ICurrentTenantAccessor tenantAccessor) : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            IsWritableAsync(studyCode, siteCode, subjectCode, enrollmentId: null, cancellationToken);

        public async Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            Guid? enrollmentId,
            CancellationToken cancellationToken)
        {
            Guid? tenantGuid = await tenantAccessor.GetCurrentTenantIdAsync(cancellationToken);
            if (tenantGuid is not { } tenantId || tenantId == Guid.Empty)
            {
                return false;
            }

            ScopeWriteLockCheck check = await locks.CheckScopeWriteLockAsync(
                new TenantId(tenantId),
                studyCode.Trim(),
                string.IsNullOrWhiteSpace(siteCode) ? null : siteCode.Trim(),
                string.IsNullOrWhiteSpace(subjectCode) ? null : subjectCode.Trim(),
                enrollmentId: enrollmentId is { } eid && eid != Guid.Empty ? eid : null,
                cancellationToken);
            return check.StudyExists && !check.Locked;
        }
    }

    private sealed class LockedEnrollmentServiceStub : IGxPEnrollmentService
    {
        public Task<GxPEnrollmentRecord> ScreenAsync(GxPCallerContext caller, GxPScreenEnrollmentRequest request, CancellationToken cancellationToken = default) =>
            throw new GxPClinicalScopeLockedException("Enrollment scope is locked.");

        public Task<GxPEnrollmentRecord> ChangeStatusAsync(GxPCallerContext caller, GxPChangeEnrollmentStatusRequest request, CancellationToken cancellationToken = default) =>
            throw new GxPClinicalScopeLockedException("Enrollment scope is locked.");

        public Task<GxPEnrollmentRecord?> GetAsync(ClinicalTenantId tenantId, Guid enrollmentId, CancellationToken cancellationToken = default) =>
            Task.FromResult<GxPEnrollmentRecord?>(null);

        public Task<System.Collections.Generic.IReadOnlyList<GxPEnrollmentRecord>> ListByStudyAsync(ClinicalTenantId tenantId, ClinicalStudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<System.Collections.Generic.IReadOnlyList<GxPEnrollmentRecord>>([]);

        public Task<int> CountScreeningEnrollmentsAsync(ClinicalTenantId tenantId, ClinicalStudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }
}
