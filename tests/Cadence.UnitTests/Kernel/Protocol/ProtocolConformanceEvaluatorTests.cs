using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Protocol;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Kernel.Protocol;

/// <summary>
/// Unit verification for <c>CORE-FEAT-712</c> (<see cref="ProtocolConformanceEvaluator"/> and standalone
/// <c>POST /api/v1/kernel/validation/studies/validate</c>).
/// </summary>
[Trait("Category", "Unit")]
public sealed class ProtocolConformanceEvaluatorTests
{
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly StudyId Study = StudyId.New();

    [Fact(DisplayName = "Evaluator_AcceptsValidCadenceProtocolDesign_AndValidUsdm4Document")]
    public async Task AcceptsValidCadenceAndUsdmDocuments()
    {
        var clock = new FakeClock();
        var evaluator = new ProtocolConformanceEvaluator(clock);

        var cadenceDesign = new ProtocolDesign
        {
            Title = "Phase 3 Oncology",
            Epochs = [new Epoch("EP-1", "Screening", 1), new Epoch("EP-2", "Treatment", 2)],
            PlannedActivities =
            [
                new PlannedActivity("ACT-1", "Screening Visit", "EP-1", [ActivityLocation.Site], [], new ActivityTiming(-14, 7, 0)),
                new PlannedActivity("ACT-2", "Day 1 Dosing", "EP-2", [ActivityLocation.Site], [], new ActivityTiming(1, 0, 2)),
            ],
        };
        var cadenceJson = ProtocolDesignDocument.Write(cadenceDesign);
        var cadenceVerdict = await evaluator.EvaluateAsync(
            Tenant, Study, cadenceJson, ContentHash.Compute(cadenceJson), ConformanceContext.Default, TestContext.Current.CancellationToken);

        cadenceVerdict.Status.Should().Be(ConformanceVerdictStatus.Acceptable);
        cadenceVerdict.Findings.Should().BeEmpty();

        const string usdmJson = """
            {
              "usdmVersion": "4.0.0",
              "study": {
                "id": "Study_1",
                "name": "ONC-001",
                "versions": [
                  {
                    "id": "StudyVersion_1",
                    "studyDesigns": [
                      {
                        "id": "StudyDesign_1",
                        "epochs": [{ "id": "Epoch_1", "name": "Screening" }],
                        "encounters": [{ "id": "Encounter_1", "name": "Visit 1" }],
                        "activities": [{ "id": "Activity_1", "name": "Vitals" }],
                        "scheduleTimelines": [
                          {
                            "id": "Timeline_1",
                            "mainTimeline": true,
                            "instances": [
                              {
                                "id": "SAI_1",
                                "name": "Day 1",
                                "epochId": "Epoch_1",
                                "encounterId": "Encounter_1",
                                "activityIds": ["Activity_1"]
                              }
                            ],
                            "timings": []
                          }
                        ]
                      }
                    ]
                  }
                ]
              }
            }
            """;
        var usdmVerdict = await evaluator.EvaluateAsync(
            Tenant, Study, usdmJson, ContentHash.Compute(usdmJson), ConformanceContext.Default, TestContext.Current.CancellationToken);

        usdmVerdict.Status.Should().Be(ConformanceVerdictStatus.Acceptable);
        usdmVerdict.Findings.Should().BeEmpty();
    }

    [Fact(DisplayName = "Evaluator_RejectsUnsupportedModelRelease_AndBrokenUsdmReferences")]
    public async Task RejectsUnsupportedModelReleaseAndBrokenUsdmReferences()
    {
        var clock = new FakeClock();
        var evaluator = new ProtocolConformanceEvaluator(clock);

        var unsupportedCtx = ConformanceContext.Default with { ModelRelease = "USDM-99.0" };
        var unsupportedVerdict = await evaluator.EvaluateAsync(
            Tenant, Study, """{"title":"Test"}""", ContentHash.Compute("""{"title":"Test"}"""), unsupportedCtx, TestContext.Current.CancellationToken);

        unsupportedVerdict.Status.Should().Be(ConformanceVerdictStatus.Rejected);
        unsupportedVerdict.Findings.Should().Contain(f => f.RuleId == "CORE-CONF-MODEL");

        const string brokenUsdm = """
            {
              "usdmVersion": "4.0.0",
              "study": {
                "id": "Study_1",
                "versions": [
                  {
                    "id": "StudyVersion_1",
                    "studyDesigns": [
                      {
                        "id": "StudyDesign_1",
                        "epochs": [{ "id": "Epoch_1", "name": "Screening" }],
                        "encounters": [{ "id": "Encounter_1", "name": "Visit 1" }],
                        "activities": [{ "id": "Activity_1", "name": "Vitals" }],
                        "scheduleTimelines": [
                          {
                            "id": "Timeline_1",
                            "instances": [
                              {
                                "id": "SAI_1",
                                "instanceType": "ScheduledActivityInstance",
                                "name": "Broken Visit",
                                "epochId": "Epoch_MISSING",
                                "encounterId": "Encounter_MISSING",
                                "activityIds": ["Activity_MISSING"]
                              }
                            ],
                            "timings": [
                              {
                                "id": "Timing_1",
                                "relativeFromScheduledInstanceId": "SAI_1",
                                "relativeToScheduledInstanceId": "SAI_MISSING",
                                "value": "P7D"
                              }
                            ]
                          }
                        ]
                      }
                    ]
                  }
                ]
              }
            }
            """;

        var brokenVerdict = await evaluator.EvaluateAsync(
            Tenant, Study, brokenUsdm, ContentHash.Compute(brokenUsdm), ConformanceContext.Default, TestContext.Current.CancellationToken);

        brokenVerdict.Status.Should().Be(ConformanceVerdictStatus.Rejected);
        brokenVerdict.Findings.Should().Contain(f => f.RuleId == "CORE-CONF-REF-EPOCH");
        brokenVerdict.Findings.Should().Contain(f => f.RuleId == "CORE-CONF-REF-ENCOUNTER");
        brokenVerdict.Findings.Should().Contain(f => f.RuleId == "CORE-CONF-REF-ACTIVITY");
        brokenVerdict.Findings.Should().Contain(f => f.RuleId == "CORE-CONF-SCHED-TIMING-REF");
    }

    [Fact(DisplayName = "ValidateStudyEndpoint_Returns200_422_503_And403ForUnauthorizedCaller")]
    public async Task ValidateStudyEndpointHonorsVerdictAndAuthorization()
    {
        var clock = new FakeClock();
        var services = new ServiceCollection();
        services.AddSingleton<IProtocolConformanceEvaluator>(new ProtocolConformanceEvaluator(clock));
        var provider = services.BuildServiceProvider();

        var validDesign = ProtocolDesignDocument.Write(new ProtocolDesign
        {
            Title = "Valid Study",
            Epochs = [new Epoch("EP-1", "Screening", 1)],
            PlannedActivities = [new PlannedActivity("ACT-1", "Visit 1", "EP-1", [ActivityLocation.Site], [], new ActivityTiming(1, 0, 1))],
        });

        var okContext = CreateHttpContext(provider, Tenant);
        var okResult = await KernelValidationEndpoints.ValidateStudyAsync(
            new KernelValidateStudyRequest(validDesign),
            okContext,
            new AllowAllVisibility(),
            new StubActor(Actor.Person("user-1")),
            TestContext.Current.CancellationToken);

        okResult.Result.Should().BeOfType<Ok<KernelStudyValidationResponse>>();
        var okPayload = ((Ok<KernelStudyValidationResponse>)okResult.Result).Value!;
        okPayload.Accepted.Should().BeTrue();
        okPayload.Findings.Should().BeEmpty();

        var invalidDesign = ProtocolDesignDocument.Write(new ProtocolDesign
        {
            Title = "Invalid Study",
            Epochs = [new Epoch("EP-1", "Screening", 1)],
            PlannedActivities = [new PlannedActivity("ACT-1", "Orphan Activity", "EP-UNKNOWN", [ActivityLocation.Site], [], new ActivityTiming(1, 0, 1))],
        });

        var rejectedResult = await KernelValidationEndpoints.ValidateStudyAsync(
            new KernelValidateStudyRequest(invalidDesign),
            CreateHttpContext(provider, Tenant),
            new AllowAllVisibility(),
            new StubActor(Actor.Person("user-1")),
            TestContext.Current.CancellationToken);

        rejectedResult.Result.Should().BeOfType<UnprocessableEntity<KernelStudyValidationResponse>>();
        var rejectedPayload = ((UnprocessableEntity<KernelStudyValidationResponse>)rejectedResult.Result).Value!;
        rejectedPayload.Accepted.Should().BeFalse();
        rejectedPayload.Findings.Should().Contain(f => f.RuleId == "CORE-CONF-REF");

        // Masked/unauthorized caller -> 403
        var deniedResult = await KernelValidationEndpoints.ValidateStudyAsync(
            new KernelValidateStudyRequest(validDesign),
            CreateHttpContext(provider, Tenant),
            new DenyAllVisibility(),
            new StubActor(Actor.Person("user-unauthorized")),
            TestContext.Current.CancellationToken);

        deniedResult.Result.Should().BeOfType<ProblemHttpResult>();
        ((ProblemHttpResult)deniedResult.Result).StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        // Missing evaluator -> fail-closed 503
        var emptyProvider = new ServiceCollection().BuildServiceProvider();
        var indeterminateResult = await KernelValidationEndpoints.ValidateStudyAsync(
            new KernelValidateStudyRequest(validDesign),
            CreateHttpContext(emptyProvider, Tenant),
            new AllowAllVisibility(),
            new StubActor(Actor.Person("user-1")),
            TestContext.Current.CancellationToken);

        indeterminateResult.Result.Should().BeOfType<ProblemHttpResult>();
        ((ProblemHttpResult)indeterminateResult.Result).StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
    }

    private static DefaultHttpContext CreateHttpContext(IServiceProvider provider, TenantId tenant)
    {
        var context = new DefaultHttpContext { RequestServices = provider };
        KernelRequestTenant.Set(context, tenant);
        return context;
    }

    private sealed class StubActor(Actor? actor) : ICurrentActor
    {
        public Actor? Actor => actor;
    }

    private sealed class AllowAllVisibility : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant, Actor reader, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
    }

    private sealed class DenyAllVisibility : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant, Actor reader, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken)
        {
            var dict = new Dictionary<NodeRef, MaskReason>();
            foreach (var node in nodes)
            {
                dict[node] = MaskReason.NotPermitted;
            }

            return ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(dict);
        }
    }
}
