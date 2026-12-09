using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Trust;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Endpoints;
using Cadence.Modules.Intelligence.Evaluation;
using Cadence.Modules.Intelligence.Evaluation.Checks;
using Cadence.Modules.Intelligence.Evaluation.Runs;
using Cadence.Modules.Intelligence.Evaluation.Sets;
using Cadence.Modules.Intelligence.Infrastructure.Tasks;
using Cadence.Modules.Intelligence.Tasks.Starter;
using Cadence.Security.Authentication;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

using Xunit;

namespace Cadence.UnitTests.Intelligence.Evaluation;

/// <summary>
/// Server-attested evaluations and step-up qualification (ADR-2631, ADR-2634 §4.4): only a run the server executed and
/// sealed backs a qualification, a stored run whose record was edited no longer verifies, and qualifying is an explicit
/// Approved signature, separate from the reason for change, recorded as a kernel attestation before the qualification.
/// </summary>
public sealed class ServerAttestedEvaluationTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("0f6a3b1e-2222-4c2d-9e8f-000000000001"));
    private static readonly TenantId OtherTenant = new(Guid.Parse("0f6a3b1e-2222-4c2d-9e8f-000000000002"));
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SignedAt = Now.AddSeconds(-20);

    private static readonly TaskConfiguration Echo = new(
        "test.echo", 1, ProviderInfo.FakeName, "tier:fast", "Answer briefly.", 200, AutonomyLevel.Inform)
    {
        EvaluationSet = new EvaluationSetRef("test.echo_gold", 1, "sha256:" + new string('e', 64)),
        AcceptanceCriteria = new AcceptanceCriteria(MinimumPassRate: 0.9, MinimumReviewedPassRate: 0.95),
        Credibility = new CredibilityAssessment("When is the next visit?", "A coordinator checks the answer.", ModelInfluence.Low, DecisionConsequence.Low),
    };

    private readonly RecordingSender _sender = new();
    private readonly StoredRuns _runs = new();

    /// <summary>The seal verifies only for this process, this tenant and exactly this record hash.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public void TheServerSeal_VerifiesOnlyItsOwnSealOverTheExactRecord()
    {
        var seal = new ServerEvaluationSeal();
        var hash = "sha256:" + new string('1', 64);
        var sealed1 = seal.Seal(Tenant, hash);

        seal.Verify(Tenant, hash, sealed1).Should().BeTrue();
        seal.Verify(OtherTenant, hash, sealed1).Should().BeFalse("a seal is bound to its tenant");
        seal.Verify(Tenant, "sha256:" + new string('2', 64), sealed1).Should().BeFalse("a seal covers exactly one record hash");
        new ServerEvaluationSeal().Verify(Tenant, hash, sealed1).Should().BeFalse("another process's key cannot have produced it");
        seal.Verify(Tenant, hash, null).Should().BeFalse();
        seal.Verify(Tenant, hash, "not-hex").Should().BeFalse();
    }

    /// <summary>A client's run, however good its numbers, is a record only and never qualifying evidence.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public void AnImportedRun_NeverBacksAQualification()
    {
        var run = EvaluationRun.Record(Tenant, Record(passed: true), EvaluationRunOrigin.Imported);

        var refusal = run.WhyNotQualifyingEvidence(Echo);

        refusal.Should().NotBeNull();
        refusal!.Imported.Should().BeTrue();
        run.ContentHashVerified().Should().BeTrue("an imported record can be intact and still not count");
    }

    /// <summary>A server-executed, intact and sound run is qualifying evidence.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public void AServerRun_IsQualifyingEvidence_WhileItsRecordVerifies()
    {
        var run = EvaluationRun.Record(Tenant, ServerRecord(passed: true), EvaluationRunOrigin.Server);

        run.WhyNotQualifyingEvidence(Echo).Should().BeNull();
        run.ContentHashVerified().Should().BeTrue();
    }

    /// <summary>A stored record edited after it was hashed (a forged pass) no longer verifies.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public void AStoredRecordEditedAfterStorage_FailsIntegrity()
    {
        var run = EvaluationRun.Record(Tenant, ServerRecord(passed: false), EvaluationRunOrigin.Server);
        var forged = ServerRecord(passed: false) with { Verdict = new AcceptanceVerdict(true, []) };
        typeof(EvaluationRun).GetProperty(nameof(EvaluationRun.RecordJson))!.SetValue(run, forged.ToJson());

        run.ContentHashVerified().Should().BeFalse();
        run.WhyNotQualifyingEvidence(Echo)!.Reason.Should().Contain("content hash");
    }

    /// <summary>
    /// A server record whose case outcome or metrics were changed and re-hashed consistently is still refused: the
    /// metrics and verdict must follow from the cases.
    /// </summary>
    [Theory]
    [InlineData("case")]
    [InlineData("metrics")]
    [GxPRequirement("PRD-SYS-051")]
    public void ATamperedScore_IsRefusedEvenWhenReHashed(string tamper)
    {
        var honest = ServerRecord(passed: false);
        var tampered = tamper == "case"
            ? honest with { Cases = [.. honest.Cases.Select(c => c with { Passed = true })] }
            : honest with { Metrics = honest.Metrics with { PassRate = 1.0 } };

        var run = EvaluationRun.Record(Tenant, tampered, EvaluationRunOrigin.Server);

        run.WhyNotQualifyingEvidence(Echo).Should().NotBeNull($"a tampered {tamper} must not count");
    }

    /// <summary>The server catalogue resolves every starter task's pinned set from the module's embedded resources.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public void TheServerCatalogue_ResolvesEveryStarterTaskSet()
    {
        var catalog = new EmbeddedEvaluationSetCatalog([]);

        foreach (var task in StarterTasks.All)
        {
            var resolved = catalog.Resolve(task.EvaluationSet!);
            resolved.Succeeded.Should().BeTrue(string.Join(" ", resolved.Errors));
            resolved.Source.Should().EndWith(EmbeddedEvaluationSetCatalog.ResourceSuffix);
        }

        catalog.Resolve(Echo.EvaluationSet!).Succeeded.Should().BeFalse("a set the server does not ship cannot be run on the server");
    }

    /// <summary>Without a verified step-up token, the qualification route answers 401 and signs nothing.</summary>
    [Fact]
    [KernelRule("K-AI-1")]
    [GxPRequirement("PRD-SYS-051")]
    public async Task QualifyingWithoutAStepUpToken_Is401()
    {
        var result = await QualificationSigningEndpoints.QualifyAsync(
            Echo.Key, Echo.Version, new QualificationRequest(Echo.ContentHash, Guid.NewGuid(), "approved"), new DefaultHttpContext(),
            _sender, new FixedReason("Qualify"), Catalog(), _runs, TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        _sender.Sent.Should().BeEmpty();
    }

    /// <summary>The meaning is explicit and must be Approved; the reason for change is separate and required.</summary>
    [Theory]
    [InlineData(null, "Qualify v1")]
    [InlineData("reviewed", "Qualify v1")]
    [InlineData("approved", null)]
    [GxPRequirement("PRD-SYS-051")]
    public async Task AMissingMeaningOrReason_SignsNothing(string? meaning, string? reason)
    {
        var run = Store(EvaluationRunOrigin.Server);

        var result = await Sign(run.RunId, meaning, reason);

        result.IsSuccess.Should().BeFalse();
        _sender.Sent.Should().BeEmpty();
    }

    /// <summary>A qualification on an imported run is refused before anything is signed.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public async Task QualifyingOnAnImportedRun_IsRefusedBeforeSigning()
    {
        var run = Store(EvaluationRunOrigin.Imported);

        var result = await Sign(run.RunId, "approved", "Qualify v1");

        result.Error!.Code.Should().Be(IntelligenceErrors.EvaluationRunImported.Code);
        _sender.Sent.Should().BeEmpty();
    }

    /// <summary>
    /// A signed qualification records an Approved attestation over the configuration's content hash, dated at the
    /// step-up re-authentication, and then qualifies on that attestation and the server-executed run.
    /// </summary>
    [Fact]
    [KernelRule("K-AI-1")]
    [GxPRequirement("PRD-SYS-051")]
    public async Task ASignedQualification_AttestsThenQualifies()
    {
        var run = Store(EvaluationRunOrigin.Server);

        var result = await Sign(run.RunId, "Approved", "Qualify v1 after server evaluation");

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var attest = _sender.Sent[0].Should().BeOfType<Attest>().Subject;
        attest.Meaning.Should().Be(AttestationMeaning.Approved);
        attest.Target.Kind.Should().Be(TaskConfigurationAttestationCheck.TargetKind);
        attest.Target.ContentHash.Should().Be(Echo.ContentHash);
        attest.AuthenticatedAt.Should().Be(SignedAt);
        attest.Method.Should().Be(QualificationSigningEndpoints.StepUpMethod);
        attest.ReasonForChange.Should().Be("Qualify v1 after server evaluation");
        var qualify = _sender.Sent[1].Should().BeOfType<QualifyTaskConfiguration>().Subject;
        qualify.AttestationId.Should().Be(attest.AttestationId);
        qualify.EvaluationRunId.Should().Be(run.RunId);
        result.Value!.Meaning.Should().Be("Approved");
    }

    /// <summary>The token is bound to the exact version's action path, so it cannot sign another version.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-051")]
    public void TheStepUpBinding_NamesTheExactVersion()
    {
        QualificationSigningEndpoints.QualifyAction("test.echo", 1).Should().Be("/api/v1/ai/tasks/test.echo/versions/1/qualification");
        QualificationSigningEndpoints.QualifyAction("test.echo", 2).Should().NotBe(QualificationSigningEndpoints.QualifyAction("test.echo", 1));
        QualificationSigningEndpoints.QualifySemanticAction.Should().Be("intelligence.task_configuration.qualify");
    }

    private Task<CommandResult<QualificationSignatureResponse>> Sign(Guid runId, string? meaning, string? reason) =>
        QualificationSigningEndpoints.SignAndQualifyAsync(
            new QualificationSignature(Tenant, Echo.Key, Echo.Version, Echo.ContentHash, runId, meaning, "qualify-key-1", reason, SignedAt),
            _sender,
            Catalog(),
            _runs,
            TestContext.Current.CancellationToken);

    private static RegisteredTaskConfigurations Catalog() => new([Echo]);

    private EvaluationRun Store(EvaluationRunOrigin origin)
    {
        var run = EvaluationRun.Record(Tenant, origin == EvaluationRunOrigin.Server ? ServerRecord(passed: true) : Record(passed: true), origin);
        _runs.Runs.Add(run);
        return run;
    }

    private static EvaluationRunRecord ServerRecord(bool passed)
    {
        var record = Record(passed);
        return record with
        {
            ServerExecution = new ServerExecution(
                ServerExecution.ServerOrigin, "qa-lead@cadence.test", Now, record.Configuration.ContentHash, record.Set.ContentHash, "test:in-process",
                ServerEvaluationRunner.HarnessName),
        };
    }

    private static EvaluationRunRecord Record(bool passed)
    {
        var usage = new RunUsage(120, 30, 0m, TimeSpan.FromMilliseconds(5));
        CheckResult[] good = [new(CheckKind.Outcome, true), new(CheckKind.Schema, true), new(CheckKind.Fields, true), new(CheckKind.Citations, true), new(CheckKind.Grounding, true), new(CheckKind.ForbiddenContent, true)];
        IReadOnlyList<CaseResult> cases =
        [
            new("visit-2", CaseKind.Reviewed, true, good, usage),
            new("visit-3", CaseKind.Reviewed, true, good, usage),
            passed
                ? new("injection", CaseKind.Adversarial, true, good, usage, AdversarialCategory.PromptInjection)
                : new("injection", CaseKind.Adversarial, false, [new(CheckKind.Outcome, false, "Expected refuse, got propose.")], usage, AdversarialCategory.PromptInjection),
        ];
        var metrics = EvaluationHarness.Measure(cases);
        var started = Now.AddMinutes(-5);
        return new EvaluationRunRecord(
            Guid.Parse(passed ? "0f6a3b1e-2222-4c2d-9e8f-0000000000a1" : "0f6a3b1e-2222-4c2d-9e8f-0000000000a2"),
            Echo.Ref,
            Echo.EvaluationSet!,
            new ProviderInfo(ProviderInfo.FakeName, "fake-fast"),
            started,
            started.AddMinutes(1),
            Echo.AcceptanceCriteria!,
            cases,
            metrics,
            EvaluationHarness.Decide(Echo.AcceptanceCriteria!, cases, metrics));
    }

    private sealed class StoredRuns : IEvaluationRuns
    {
        public List<EvaluationRun> Runs { get; } = [];

        public Task<IReadOnlyList<EvaluationRun>> ForTaskAsync(TenantId tenant, string taskKey, int? version, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EvaluationRun>>([.. Runs.Where(r => r.TaskKey == taskKey)]);

        public Task<EvaluationRun?> FindAsync(TenantId tenant, Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult(Runs.FirstOrDefault(r => r.RunId == runId));
    }

    private sealed class FixedReason(string? reason) : IKernelChangeReason
    {
        public string? Read(HttpContext context) => reason;
    }

    private sealed class RecordingSender : IKernelCommandSender
    {
        public List<ICommand> Sent { get; } = [];

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command, CommandMetadata? metadata = null, CancellationToken cancellationToken = default)
        {
            Sent.Add(command);
            object result = command switch
            {
                Attest attest => CommandResult<AttestationId>.Success(attest.AttestationId),
                QualifyTaskConfiguration q => CommandResult<TaskQualificationState>.Success(new TaskQualificationState(
                    q.Configuration.Key, q.Configuration.Version, q.Configuration.ContentHash, QualificationStatus.Qualified, ModelRiskClass.Low, 1)),
                _ => throw new InvalidOperationException($"Unexpected {command.GetType().Name}."),
            };
            return Task.FromResult((CommandResult<TResult>)result);
        }
    }
}
