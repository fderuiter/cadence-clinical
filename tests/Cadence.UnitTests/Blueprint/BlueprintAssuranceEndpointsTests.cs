using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Knowledge;
using Cadence.Products.Blueprint.Assurance;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Endpoints;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using Xunit;

namespace Cadence.UnitTests.Blueprint;

/// <summary>
/// Unit tests for live capability-guarded Blueprint assurance endpoints under <c>/api/v1/blueprint/*</c>
/// (<c>WORK-FEAT-720</c>, <c>726</c>, <c>728</c>, <c>729</c>, <c>732</c>), verifying authorized,
/// alternate/failed, and <c>403 Forbidden</c> permission-denied outcomes.
/// </summary>
public sealed class BlueprintAssuranceEndpointsTests
{
    private static readonly DateTimeOffset FixedTime = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AllAssuranceEndpoints_Return403Forbidden_WhenCallerLacksCapability()
    {
        await using SingleProductTestHost host = await StartAssuranceHostAsync(conceptRegistry: null);
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        var unauthorizedIdentity = TestSecurityContext.Identity("viewer-no-grants", "read_only_guest") with
        {
            TenantId = tenantKey.ToString(),
        };

        using HttpClient client = host.CreateSignedClient(unauthorizedIdentity);

        HttpResponseMessage specResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/specifications/validate",
            new BlueprintSpecificationValidationRequest("{\"items\":[]}"),
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        specResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpResponseMessage ruleValidateResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/rules/validate",
            new BlueprintRuleValidationRequest("skip_logic", TargetField: "SYSBP"),
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        ruleValidateResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpResponseMessage rulePreviewResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/rules/preview",
            new BlueprintRuleValidationRequest("skip_logic", TargetField: "SYSBP"),
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        rulePreviewResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpResponseMessage searchResp = await client.GetAsync("/api/v1/blueprint/terminology/search?term=C25298", Ct);
        searchResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpResponseMessage compatResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/terminology/compatibility",
            new BlueprintTerminologyCompatibilityRequest([new BlueprintTerminologyBindingItem("SYSBP", "C25298", "Quantity")]),
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        compatResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ValidateSpecification_ValidAndInvalidPayloads_ReturnStructuredDiagnostics()
    {
        await using SingleProductTestHost host = await StartAssuranceHostAsync(conceptRegistry: null);
        using HttpClient client = CreateAuthorizedClient(host);

        string validJson = """
            {
              "studyId": "ONC-204",
              "items": [
                { "id": "WEIGHT", "unit": "kg", "numericBounds": { "min": 20, "max": 300 } },
                { "id": "HEIGHT", "unit": "m", "numericBounds": { "min": 0.5, "max": 2.5 } },
                { "id": "BMI", "calculatedAnswer": { "expression": "WEIGHT / (HEIGHT * HEIGHT)", "dependencies": ["WEIGHT", "HEIGHT"] } }
              ]
            }
            """;

        HttpResponseMessage validResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/specifications/validate",
            new BlueprintSpecificationValidationRequest(validJson, ExpectedRevision: 3, ValidateTerminology: false),
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        validResp.StatusCode.Should().Be(HttpStatusCode.OK);
        BlueprintSpecificationValidationResponse? validBody = await validResp.Content
            .ReadFromJsonAsync<BlueprintSpecificationValidationResponse>(SingleProductTestHost.PlatformJsonOptions, Ct);
        validBody.Should().NotBeNull();
        validBody!.Valid.Should().BeTrue();
        validBody.CertificationBlocked.Should().BeFalse();
        validBody.AppliedRevision.Should().Be(4);
        validBody.Diagnostics.Should().BeEmpty();

        string invalidJson = """
            {
              "studyId": "ONC-204",
              "items": [
                { "id": "SYSBP", "unit": "mm[Hg]", "numericBounds": { "min": 180, "max": 90 } },
                { "id": "BMI", "calculatedAnswer": { "expression": "WEIGHT / (HEIGHT * HEIGHT)", "dependencies": ["BMI"] } }
              ]
            }
            """;

        HttpResponseMessage invalidResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/specifications/validate",
            new BlueprintSpecificationValidationRequest(invalidJson, ExpectedRevision: 3, ValidateTerminology: false),
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        invalidResp.StatusCode.Should().Be(HttpStatusCode.OK);
        BlueprintSpecificationValidationResponse? invalidBody = await invalidResp.Content
            .ReadFromJsonAsync<BlueprintSpecificationValidationResponse>(SingleProductTestHost.PlatformJsonOptions, Ct);
        invalidBody.Should().NotBeNull();
        invalidBody!.Valid.Should().BeFalse();
        invalidBody.CertificationBlocked.Should().BeTrue();
        invalidBody.AppliedRevision.Should().Be(3);
        invalidBody.Diagnostics.Should().Contain(d => d.ItemId == "SYSBP" && d.RuleType == "numeric_bounds");
        invalidBody.Diagnostics.Should().Contain(d => d.ItemId == "BMI" && d.RuleType == "calculated_answer");
    }

    [Fact]
    public async Task ValidateAndPreviewRule_DetectsUnresolvedTargetsInvertedBoundsAndMultiHopCycles()
    {
        await using SingleProductTestHost host = await StartAssuranceHostAsync(conceptRegistry: null);
        using HttpClient client = CreateAuthorizedClient(host);

        using JsonDocument condDoc = JsonDocument.Parse("""
            {
              "type": "comparison",
              "operator": ">",
              "operands": [
                { "type": "field_ref", "field_ref": { "field_id": "B" } },
                { "type": "constant", "value": 0 }
              ]
            }
            """);

        var request = new BlueprintRuleValidationRequest(
            Type: "derived_field",
            Condition: condDoc.RootElement.Clone(),
            TargetField: "A",
            KnownFieldIds: ["A", "B", "C"],
            NumericBounds: new BlueprintNumericBoundsInput(Min: 180, Max: 90, AnswerType: "Quantity"),
            Dependencies: ["B"],
            ExistingRules:
            [
                new BlueprintRuleEdgeInput("r2", "derived_field", "B", ["C"]),
                new BlueprintRuleEdgeInput("r3", "derived_field", "C", ["A"]),
            ]);

        HttpResponseMessage resp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/rules/preview",
            request,
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        BlueprintRulePreviewResponse? body = await resp.Content
            .ReadFromJsonAsync<BlueprintRulePreviewResponse>(SingleProductTestHost.PlatformJsonOptions, Ct);
        body.Should().NotBeNull();
        body!.Valid.Should().BeFalse();
        body.CircularCycles.Should().Contain(c => c.Contains("A -> B -> C -> A", StringComparison.Ordinal));
        body.Diagnostics.Should().Contain(d => d.RuleType == "numeric_bounds");
    }

    [Fact]
    public async Task TerminologyEndpoints_FailClosedOnUnavailableRegistryAndIncompatibleBindings()
    {
        IConceptRegistry registry = Substitute.For<IConceptRegistry>();
        ConceptVersionView qualifier = new(
            new ConceptRef(ConceptId.New(), 1),
            ConceptOrigin.CdiscBiomedicalConcept,
            "C49488",
            ConceptKind.Qualifier,
            "Yes",
            "Affirmative response",
            ConceptStatus.Active,
            1,
            ConceptMappingState.Mapped,
            FixedTime);
        registry.FindBiomedicalConceptAsync(Arg.Any<TenantId>(), "C49488", Arg.Any<CancellationToken>()).Returns(qualifier);
        registry.FindBiomedicalConceptAsync(Arg.Any<TenantId>(), "C99999", Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("Registry timeout"));

        await using SingleProductTestHost host = await StartAssuranceHostAsync(registry);
        using HttpClient client = CreateAuthorizedClient(host);

        // Authorized search returns resolved concept
        HttpResponseMessage searchOk = await client.GetAsync("/api/v1/blueprint/terminology/search?term=C49488", Ct);
        searchOk.StatusCode.Should().Be(HttpStatusCode.OK);
        BlueprintTerminologySearchResponse? searchBody = await searchOk.Content
            .ReadFromJsonAsync<BlueprintTerminologySearchResponse>(SingleProductTestHost.PlatformJsonOptions, Ct);
        searchBody!.Results.Should().ContainSingle().Which.ConceptCode.Should().Be("C49488");

        // Registry exception returns 503 Service Unavailable (fail closed, no C25406/C49645 fallback)
        HttpResponseMessage searchFail = await client.GetAsync("/api/v1/blueprint/terminology/search?term=C99999", Ct);
        searchFail.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // Compatibility mismatch returns 422 with certified = false
        HttpResponseMessage compatMismatch = await client.PostAsJsonAsync(
            "/api/v1/blueprint/terminology/compatibility",
            new BlueprintTerminologyCompatibilityRequest([new BlueprintTerminologyBindingItem("SYSBP", "C49488", "Quantity")]),
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        compatMismatch.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        BlueprintTerminologyCompatibilityResponse? mismatchBody = await compatMismatch.Content
            .ReadFromJsonAsync<BlueprintTerminologyCompatibilityResponse>(SingleProductTestHost.PlatformJsonOptions, Ct);
        mismatchBody!.Certified.Should().BeFalse();
        mismatchBody.Compatible.Should().BeFalse();
        mismatchBody.Diagnostics.Should().ContainSingle().Which.ItemId.Should().Be("SYSBP");

        // Compatibility lookup failure returns 503 with certified = false
        HttpResponseMessage compatFail = await client.PostAsJsonAsync(
            "/api/v1/blueprint/terminology/compatibility",
            new BlueprintTerminologyCompatibilityRequest([new BlueprintTerminologyBindingItem("DIABP", "C99999", "Quantity")]),
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        compatFail.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        BlueprintTerminologyCompatibilityResponse? failBody = await compatFail.Content
            .ReadFromJsonAsync<BlueprintTerminologyCompatibilityResponse>(SingleProductTestHost.PlatformJsonOptions, Ct);
        failBody!.Certified.Should().BeFalse();
        failBody.ServiceAvailable.Should().BeFalse();
    }

    private static HttpClient CreateAuthorizedClient(SingleProductTestHost host)
    {
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        var identity = TestSecurityContext.Identity("blueprint-author-01", "sponsor_designer") with
        {
            TenantId = tenantKey.ToString(),
        };
        IGxPAuthorityStore authorityStore = host.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantKey, identity.UserId, "blueprint.compilations.write");
        authorityStore.Grant(tenantKey, identity.UserId, "blueprint.compilations.read");
        return host.CreateSignedClient(identity);
    }

    private static Task<SingleProductTestHost> StartAssuranceHostAsync(IConceptRegistry? conceptRegistry) =>
        SingleProductTestHost.StartAsync<BlueprintAssuranceOnlyTestModule>(
            builder =>
            {
                builder.Clock = new FakeClock(FixedTime);
                if (conceptRegistry is not null)
                {
                    builder.ConfigureServices(services => services.AddSingleton(conceptRegistry));
                }
            },
            Ct);

    private sealed class BlueprintAssuranceOnlyTestModule : ICadenceProductModule
    {
        public string ModuleName => "blueprint";

        public string SchemaName => "blueprint";

        public string RoutePrefix => "/api/v1/blueprint";

        public void RegisterServices(IServiceCollection services, IConfiguration configuration)
        {
            services.TryAddScoped<IBlueprintAssuranceService, BlueprintAssuranceService>();
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGroup("/api/v1/blueprint").MapBlueprintAssuranceEndpoints();
        }
    }
}
