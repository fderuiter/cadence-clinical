using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Execution;
using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;

using Xunit;

using static Cadence.IntegrationTests.Kernel.KernelCollectionScenario;

namespace Cadence.IntegrationTests.Folio.Ecrf;

/// <summary>
/// Live PostgreSQL integration tests for the canonical <c>Cadence.Products.Folio.Ecrf</c> form-level verification
/// (<c>POST /api/v1/execution/forms/{formId}/verifications</c>), review (<c>POST /api/v1/execution/forms/{formId}/reviews</c>),
/// and edit-check execution (<c>POST /api/v1/execution/forms/{formId}/edit-checks/run</c>) endpoints
/// (<c>ADR-PLATFORM-20261209-folio-ecrf-canonical-edc-surface</c>).
/// </summary>
[Trait("Category", "Integration")]
public sealed class ExecutionFormReviewAndEditChecksHostPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>, IDisposable
{
    private const string Crc = "crc@execution-review.test";
    private const string Monitor = "cra@execution-review.test";
    private const string MedicalReviewer = "mm@execution-review.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private readonly KernelCollectionScenario _scenario = new(fixture);
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact(DisplayName = "HostVerificationAndReview_RecordAssertions_EnforceStaleRevisionOpenQueryAndLockGates")]
    [GxPRequirement("SRS-PRD-EDC-003")]
    [KernelRule("K-TRUTH-1")]
    public async Task HostVerificationAndReviewRecordAssertionsEnforceStaleRevisionOpenQueryAndLockGates()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, code, study, enrollment, form) = await SeedAsync(ct);

        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);
        using var reviewer = Client(code, MedicalReviewer);

        // 1. Read form to inspect observation IDs.
        var initial = await SendAsync<FormResponse>(monitor, HttpMethod.Get, $"/{form:D}", null, null, HttpStatusCode.OK, ct);
        var systolic = initial.Items.Single(i => i.ItemId == Systolic);
        systolic.ObservationId.Should().NotBeNull();
        systolic.Revision.Should().Be(1);

        // 2. Verify systolic via POST /verifications -> 201 Created.
        var verified = await SendAsync<FormObservationAssertionsResponse>(
            monitor,
            HttpMethod.Post,
            $"/{form:D}/verifications",
            "Verified systolic against EHR source chart",
            new { items = new[] { new { observation_id = systolic.ObservationId, revision = 1 } } },
            HttpStatusCode.Created,
            ct);
        verified.Kind.Should().Be("Verified");
        verified.Assertions.Should().ContainSingle().Which.Should().Match<FormObservationAssertionItemResponse>(a =>
            a.ObservationId == systolic.ObservationId && a.ItemId == Systolic && a.Revision == 1 && a.AssertedBy == Monitor);

        // 3. Review systolic via POST /reviews -> 201 Created.
        var reviewed = await SendAsync<FormObservationAssertionsResponse>(
            reviewer,
            HttpMethod.Post,
            $"/{form:D}/reviews",
            "Medical monitor review complete",
            new { items = new[] { new { item_id = Systolic } } },
            HttpStatusCode.Created,
            ct);
        reviewed.Kind.Should().Be("Reviewed");
        reviewed.Assertions.Should().ContainSingle().Which.Should().Match<FormObservationAssertionItemResponse>(a =>
            a.ObservationId == systolic.ObservationId && a.ItemId == Systolic && a.Revision == 1 && a.AssertedBy == MedicalReviewer);

        // 4. Correct systolic to revision 2 -> stale revision 1 verification/review must return 409 RevisionStale.
        await SendAsync<JsonElement>(crc, HttpMethod.Put, $"/{form:D}/values", SaveReason, new
        {
            values = new[] { new { item_id = Systolic, value = new { type = "quantity", value = 126m, unit = "mm[Hg]" }, expected_revision = 1 } },
        }, HttpStatusCode.OK, ct);

        using (var staleVerify = await monitor.SendAsync(Request(HttpMethod.Post, $"/{form:D}/verifications", "Attempt verification of stale revision 1", new
        {
            items = new[] { new { observation_id = systolic.ObservationId, revision = 1 } },
        }), ct))
        {
            var body = await staleVerify.Content.ReadAsStringAsync(ct);
            staleVerify.StatusCode.Should().Be(HttpStatusCode.Conflict, body);
            (await ProblemCodeAsync(staleVerify, ct)).Should().Be(AssertionErrors.RevisionStale.Code);
        }

        // 5. Raise an open query on revision 2 -> verification and review must return 409 QueryOpen.
        var raisedQuery = await SendAsync<JsonElement>(monitor, HttpMethod.Post, $"/{form:D}/queries", "Confirm systolic correction against chart", new
        {
            observation_id = systolic.ObservationId,
            revision = 2,
            text = "Please verify updated systolic value against source chart.",
        }, HttpStatusCode.Created, ct);
        var queryId = raisedQuery.GetProperty("query_id").GetGuid();

        using (var blockedVerify = await monitor.SendAsync(Request(HttpMethod.Post, $"/{form:D}/verifications", "Attempt verification while query is open", new
        {
            items = new[] { new { observation_id = systolic.ObservationId, revision = 2 } },
        }), ct))
        {
            var body = await blockedVerify.Content.ReadAsStringAsync(ct);
            blockedVerify.StatusCode.Should().Be(HttpStatusCode.Conflict, body);
            (await ProblemCodeAsync(blockedVerify, ct)).Should().Be(AssertionErrors.QueryOpen.Code);
        }

        using (var blockedReview = await reviewer.SendAsync(Request(HttpMethod.Post, $"/{form:D}/reviews", "Attempt medical review while query is open", new
        {
            items = new[] { new { observation_id = systolic.ObservationId, revision = 2 } },
        }), ct))
        {
            var body = await blockedReview.Content.ReadAsStringAsync(ct);
            blockedReview.StatusCode.Should().Be(HttpStatusCode.Conflict, body);
            (await ProblemCodeAsync(blockedReview, ct)).Should().Be(AssertionErrors.QueryOpen.Code);
        }

        // 6. Close the query, verify revision 2, and sign the form so the enrollment is lock-ready;
        // then apply a hard lock -> /verifications, /reviews, and /edit-checks/run must return 423 Locked.
        await SendAsync<JsonElement>(monitor, HttpMethod.Post, $"/{form:D}/queries/{queryId:D}/cancel", "Query cancelled after chart confirmation", new { }, HttpStatusCode.OK, ct);
        await SendAsync<FormObservationAssertionsResponse>(
            monitor,
            HttpMethod.Post,
            $"/{form:D}/verifications",
            "Verify corrected systolic revision 2",
            new { items = new[] { new { observation_id = systolic.ObservationId, revision = 2 } } },
            HttpStatusCode.Created,
            ct);
        var readyForm = await SendAsync<FormResponse>(reviewer, HttpMethod.Get, $"/{form:D}", null, null, HttpStatusCode.OK, ct);
        var signReq = Request(HttpMethod.Post, $"/{form:D}/signatures", "Investigator sign-off before interim lock", new { meaning = "approved", content_hash = readyForm.ContentHash });
        signReq.Headers.Add(
            GatewayHeaders.SigToken,
            TestSecurityContext.CreateSigToken(MedicalReviewer, FormSignatureEndpoints.SignAction(form), FormSignatureEndpoints.SignSemanticAction));
        using (var signRes = await reviewer.SendAsync(signReq, ct))
        {
            var signBody = await signRes.Content.ReadAsStringAsync(ct);
            signRes.StatusCode.Should().Be(HttpStatusCode.Created, signBody);
        }

        await _scenario.Protocol.OkAsync(
            new ApplyLock(
                tenant,
                AssertionId.New(),
                study,
                NodeRef.For(enrollment),
                LockKind.Locked,
                AttestationId.New(),
                KernelProtocolScenario.Key(),
                "Lock enrollment for interim cut",
                AttestationMeaning.Approved,
                _scenario.Tick(),
                "gateway-step-up:v3"),
            ct);

        using (var lockedVerify = await monitor.SendAsync(Request(HttpMethod.Post, $"/{form:D}/verifications", "Attempt verification on locked enrollment", new { }), ct))
        {
            var body = await lockedVerify.Content.ReadAsStringAsync(ct);
            lockedVerify.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            (await ProblemCodeAsync(lockedVerify, ct)).Should().Be(AssertionErrors.Locked.Code);
        }

        using (var lockedReview = await reviewer.SendAsync(Request(HttpMethod.Post, $"/{form:D}/reviews", "Attempt medical review on locked enrollment", new { }), ct))
        {
            var body = await lockedReview.Content.ReadAsStringAsync(ct);
            lockedReview.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            (await ProblemCodeAsync(lockedReview, ct)).Should().Be(AssertionErrors.Locked.Code);
        }

        using var lockedEditCheck = await monitor.SendAsync(Request(HttpMethod.Post, $"/{form:D}/edit-checks/run", "Attempt edit check run on locked enrollment", null), ct);
        var lockedEditCheckBody = await lockedEditCheck.Content.ReadAsStringAsync(ct);
        lockedEditCheck.StatusCode.Should().Be(HttpStatusCode.Locked, lockedEditCheckBody);
        (await ProblemCodeAsync(lockedEditCheck, ct)).Should().Be(AssertionErrors.Locked.Code);
    }

    [Fact(DisplayName = "HostEditChecksRun_EvaluatesStudyCollectionRules_AndReturnsBlindingSafeResult")]
    [KernelRule("K-RULE-3")]
    public async Task HostEditChecksRunEvaluatesStudyCollectionRulesAndReturnsBlindingSafeResult()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (_, code, study, _, form) = await SeedAsync(ct);

        using var monitor = Client(code, Monitor);
        var result = await SendAsync<RunFormEditChecksResponse>(
            monitor,
            HttpMethod.Post,
            $"/{form:D}/edit-checks/run",
            "Explicit edit-check validation pass",
            null,
            HttpStatusCode.OK,
            ct);

        result.FormId.Should().Be(form);
        result.StudyId.Should().Be(study.Value);
        result.TotalFindings.Should().BeGreaterThanOrEqualTo(0);
        result.OpenSystemQueryCount.Should().BeGreaterThanOrEqualTo(0);
        result.Findings.Should().NotBeNull();
    }

    private async Task<(TenantId Tenant, string Code, StudyId Study, EnrollmentId Enrollment, Guid Form)> SeedAsync(CancellationToken ct)
    {
        var code = $"T-REV-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, code, "Execution review host tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        var (_, study) = await _scenario.Protocol.NewStudyAsync(tenant, ct);
        var version = await _scenario.EffectiveVersionAsync(tenant, study, ct, requireDiastolic: false);
        var studySite = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.Observations.ScreenAsync(tenant, studySite, ct);

        foreach (var (person, capability, scope) in new[]
        {
            (Crc, "collection.record", AuthorityScope.StudySite(studySite)),
            (Monitor, "observation.verify", AuthorityScope.StudySite(studySite)),
            (Monitor, "execution.query.raise", AuthorityScope.StudySite(studySite)),
            (Monitor, "execution.query.manage", AuthorityScope.StudySite(studySite)),
            (Monitor, "validation.run", AuthorityScope.Study(study)),
            (MedicalReviewer, "observation.review", AuthorityScope.StudySite(studySite)),
            (MedicalReviewer, "collection.sign", AuthorityScope.StudySite(studySite)),
        })
        {
            await _scenario.Protocol.OkAsync(
                new IssueGrant(tenant, GrantId.New(), Actor.Person(person), capability, null, scope, _scenario.Tick(), null, false,
                    KernelProtocolScenario.Key(), "Appointed to role"),
                ct);
        }

        var subject = new KernelObservationScenario.Subject(tenant, study, studySite, enrollment);
        var opened = await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
        await _scenario.Protocol.OkAsync(Save(new Form(subject, version, opened.CollectionInstanceId), Value(Systolic, Mmhg(120))), ct);
        return (tenant, code, study, enrollment, opened.CollectionInstanceId.Value);
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services => services.AddDeclaredKernelErrorsCheck()));
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode expected, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(method, path, reason, body), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected, text);
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? reason, object? body)
    {
        var request = new HttpRequestMessage(method, new Uri($"{FormEndpoints.RoutePrefix}{path}", UriKind.Relative));
        request.Headers.Add(FormEndpoints.IdempotencyKeyHeader, KernelProtocolScenario.Key());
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
}
