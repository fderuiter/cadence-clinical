using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Time;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Dry-run authorization and the command catalogue (ADR-2483, Canvas D8): a dry run and a real command ask the same
/// evaluator the same question, dry runs write nothing to the audit chain and are logged instead, and every kernel
/// command declares its capability.
/// </summary>
[Trait("Category", "Unit")]
public sealed class KernelAuthorizationTests
{
    private const string Reason = "Unit test reason";

    private static readonly Actor Monitor = Actor.Person("00u-monitor");

    private static readonly TenantId Tenant = TenantId.New();

    private static readonly NodeRef Training = NodeRef.For(AttestationId.New(), 2);

    /// <summary>Capability tokens are lower snake_case <c>resource.action</c> segments.</summary>
    [Theory(DisplayName = "Capability_AcceptsOnlyWellFormedTokens")]
    [InlineData("observation.record", true)]
    [InlineData("identity.reveal.person", true)]
    [InlineData("study.declare_standards", true)]
    [InlineData("observation", false)]
    [InlineData("Observation.Record", false)]
    [InlineData("observation..record", false)]
    [InlineData("observation.record.", false)]
    [InlineData("observation._record", false)]
    [InlineData("observation.record ", false)]
    public void CapabilityAcceptsOnlyWellFormedTokens(string token, bool valid)
    {
        Capability.IsWellFormed(token).Should().Be(valid);
        var create = () => new Capability(token, VerbClass.Execute);
        if (valid)
        {
            create().Token.Should().Be(token);
        }
        else
        {
            create.Should().Throw<ArgumentException>();
        }
    }

    /// <summary>
    /// Every kernel command declares a capability and a resource with a NodeRef kind, and no two commands share a
    /// token, so no command can reach the pipeline undeclared.
    /// </summary>
    [Fact(DisplayName = "Catalog_EveryKernelCommandDeclaresACapability")]
    [KernelRule("K-AUTH-7")]
    public void CatalogEveryKernelCommandDeclaresACapability()
    {
        var commandTypes = typeof(ICommand).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ICommand).IsAssignableFrom(t))
            .ToList();

        commandTypes.Should().NotBeEmpty();
        commandTypes.Should().OnlyContain(t => KernelCommandCatalog.Kernel.Find(t) != null, "every kernel command declares [KernelCapability]");
        KernelCommandCatalog.Kernel.Entries.Select(e => e.Capability.Token).Should().OnlyHaveUniqueItems();
        KernelCommandCatalog.Kernel.Entries.Should().OnlyContain(e => NodeKinds.IsRegistered(e.ResourceKind));
    }

    /// <summary>The catalogue lists the commands offered on a kind, and leaves out those never offered on an object.</summary>
    [Fact(DisplayName = "Catalog_ListsTheCommandsOfferedOnAKind")]
    public void CatalogListsTheCommandsOfferedOnAKind()
    {
        KernelCommandCatalog.Kernel.ForKind(NodeKinds.Concept).Select(e => e.Command)
            .Should().Equal(nameof(DeprecateConcept), nameof(ReviseConcept));
        KernelCommandCatalog.Kernel.ForKind(NodeKinds.Tenant).Select(e => e.Command)
            .Should().Contain(nameof(RegisterOrganization)).And.NotContain(nameof(ProvisionTenant));
        KernelCommandCatalog.Kernel.Find(typeof(ProvisionTenant))!.Capability.Should().Be(new Capability("tenant.provision", VerbClass.Execute));
    }

    /// <summary>Read capabilities such as <c>simulation.run</c> resolve for dry-run checks without entering command entries.</summary>
    [Fact(DisplayName = "Catalog_ResolvesReadCapabilitiesForCanIDryRun")]
    [KernelRule("K-AUTH-7")]
    public void CatalogResolvesReadCapabilitiesForCanIDryRun()
    {
        KernelCommandCatalog.Kernel.FindCapability(SimulationCapabilities.Run.Token)
            .Should().Be(SimulationCapabilities.Run);
        KernelCommandCatalog.Kernel.Capabilities.Should().Contain(SimulationCapabilities.Run);
        KernelCommandCatalog.Kernel.Entries.Should().NotContain(e => e.Capability.Token == SimulationCapabilities.Run.Token);
    }

    /// <summary>
    /// Verifies that <see cref="RegisterStudyWithInitialProtocol"/> declares a unique non-catalogue capability token
    /// while honoring existing <c>study.register</c> authorization semantics on both direct grants and delegated grants
    /// (and denying revoked or missing grants).
    /// </summary>
    [Fact(DisplayName = "RegisterStudyWithInitialProtocol_HonorsExistingStudyRegisterSemantics_OnDirectAndDelegatedCalls")]
    [KernelRule("K-AUTH-1")]
    [KernelRule("K-AUTH-7")]
    public async Task RegisterStudyWithInitialProtocolHonorsExistingStudyRegisterSemanticsOnDirectAndDelegatedCalls()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = FakeClock.DefaultStart;
        var clock = new FakeClock(now);
        var directActor = Actor.Person("direct-registrar@example.com");
        var delegatedActor = Actor.Person("delegated-registrar@example.com");
        var unauthorizedActor = Actor.Person("viewer@example.com");
        var store = new InMemoryGrantStore();

        var directGrant = Grant.Issue(
            GrantId.New(),
            Tenant,
            directActor,
            capability: "study.register",
            roleId: null,
            scope: AuthorityScope.Tenant(),
            validFrom: now.AddHours(-1),
            validTo: now.AddHours(8),
            withGrantOption: true,
            parentGrantId: null,
            issuedBy: directActor,
            recordedAt: now.AddHours(-1)).Value!;
        var delegatedGrant = Grant.Issue(
            GrantId.New(),
            Tenant,
            delegatedActor,
            capability: "study.register",
            roleId: null,
            scope: AuthorityScope.Tenant(),
            validFrom: now.AddHours(-1),
            validTo: now.AddHours(4),
            withGrantOption: false,
            parentGrantId: directGrant.Id,
            issuedBy: directActor,
            recordedAt: now.AddHours(-1)).Value!;
        store.Add(directGrant);
        store.Add(delegatedGrant);

        var evaluator = new AuthorityEvaluator(store, new KernelAuthorityOptions(new HashSet<string>()));
        var currentActor = new SettableActor { Actor = directActor };
        var auth = new KernelAuthorization(evaluator, currentActor, KernelCommandCatalog.Kernel, clock, new CapturingLogger(), store);
        var command = new RegisterStudyWithInitialProtocol(
            Tenant,
            StudyId.New(),
            OrganizationId.New(),
            ProtocolVersionId.New(),
            "STUDY-AUTH-1",
            "Auth Semantics Study",
            "Phase 2",
            "{}",
            "idem-auth-1",
            Reason);

        // Catalog one-token invariant: unique non-catalogue token.
        var entry = KernelCommandCatalog.Kernel.Find(typeof(RegisterStudyWithInitialProtocol));
        entry.Should().NotBeNull();
        entry!.Capability.Token.Should().Be("study.register_with_protocol");
        entry.InCatalogue.Should().BeFalse();

        // Direct grant for study.register permits atomic study registration.
        var directDecision = await auth.AuthorizeAsync(directActor, command, ct);
        directDecision.Permitted.Should().BeTrue();

        // Delegated grant for study.register permits atomic study registration.
        var delegatedDecision = await auth.AuthorizeAsync(delegatedActor, command, ct);
        delegatedDecision.Permitted.Should().BeTrue();

        // Caller without study.register is denied.
        var deniedDecision = await auth.AuthorizeAsync(unauthorizedActor, command, ct);
        deniedDecision.Permitted.Should().BeFalse();

        // Revoking the parent grant immediately revokes the delegated caller as well.
        directGrant.Revoke(now, now);
        (await auth.AuthorizeAsync(directActor, command, ct)).Permitted.Should().BeFalse();
        (await auth.AuthorizeAsync(delegatedActor, command, ct)).Permitted.Should().BeFalse();
    }

    /// <summary>
    /// The two paths cannot diverge: sending a command through the pipeline and asking CanI for the same capability
    /// and resource put an identical request to the one evaluator and get the same decision and explanation. Only the
    /// command opens a transaction and records the denial; the dry run touches no persistence.
    /// </summary>
    [Fact(DisplayName = "DryRun_AndCommand_AskTheEvaluatorTheSameQuestion")]
    [KernelRule("K-AUTH-7")]
    [KernelRule("K-AUTH-1")]
    public async Task DryRunAndCommandAskTheEvaluatorTheSameQuestion()
    {
        var harness = new Harness();
        var grant = NodeRef.For(AttestationId.New(), 1);
        harness.Evaluator.Policy = _ => AuthorizationDecision.Deny(
            "Concept stewardship training is not current.",
            EvaluatedCondition.Satisfied("grant.present", "Hold concept.revise", grant),
            EvaluatedCondition.Unsatisfied("qualification.current", "Complete concept stewardship training", Training));
        var command = new ReviseConcept(Tenant, ConceptId.New(), "Systolic blood pressure", "Pressure at systole.", "k-1", Reason);
        var entry = KernelCommandCatalog.Kernel.Find(typeof(ReviseConcept))!;

        var resource = NodeRef.For(command.ConceptId);
        var sent = await harness.Sender.SendAsync(command, cancellationToken: TestContext.Current.CancellationToken);
        var dryRun = await harness.Probe.CanIAsync(Tenant, entry.Capability, resource, TestContext.Current.CancellationToken);

        harness.Evaluator.Requests.Should().HaveCount(2);
        harness.Evaluator.Requests[1].Should().Be(harness.Evaluator.Requests[0]);
        harness.Evaluator.Requests[0].Should().Be(new AuthorizationRequest(
            Monitor, Tenant, new Capability("concept.revise", VerbClass.Execute), resource,
            harness.Clock.UtcNow, harness.Clock.UtcNow));
        sent.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
        sent.Error.Explanation.Should().Be(dryRun.Explain(nameof(ReviseConcept), resource));
        harness.Transactions.Begun.Should().Be(1);
        harness.Transactions.Denials.Should().ContainSingle().Which.Explain(nameof(ReviseConcept), resource).Should().Be(dryRun.Explain(nameof(ReviseConcept), resource));
    }

    /// <summary>
    /// A dry run is logged in the authorization access log (event 2483) with the actor, capability, resource, outcome
    /// and unmet condition codes, and never reaches the audit chain.
    /// </summary>
    [Fact(DisplayName = "DryRun_IsLoggedAndNotAudited")]
    [KernelRule("K-AUTH-7")]
    public async Task DryRunIsLoggedAndNotAudited()
    {
        var harness = new Harness();
        harness.Evaluator.Policy = _ => AuthorizationDecision.Deny(
            "Training is not current.", EvaluatedCondition.Unsatisfied("qualification.current", "Complete training", Training));
        var concept = NodeRef.For(ConceptId.New());

        var decision = await harness.Probe.CanIAsync(
            Tenant, new Capability("concept.revise", VerbClass.Execute), concept, TestContext.Current.CancellationToken);

        decision.Permitted.Should().BeFalse();
        harness.Transactions.Begun.Should().Be(0);
        var logged = harness.Log.Entries.Should().ContainSingle().Subject;
        logged.EventId.Should().Be(new EventId(2483, "AuthorizationDryRun"));
        logged.Level.Should().Be(LogLevel.Information);
        logged.Message.Should().Contain(Monitor.ToString()).And.Contain("concept.revise").And.Contain(concept.ToString())
            .And.Contain("permitted False").And.Contain("[qualification.current]");
    }

    /// <summary>A dry run answers only for an accountable caller; with none it is denied and logged (K-TX-5).</summary>
    [Fact(DisplayName = "DryRun_WithoutActor_IsDenied")]
    public async Task DryRunWithoutActorIsDenied()
    {
        var harness = new Harness();
        harness.CurrentActor.Actor = null;

        var decision = await harness.Probe.CanIAsync(
            Tenant, new Capability("concept.revise", VerbClass.Execute), NodeRef.For(ConceptId.New()), TestContext.Current.CancellationToken);

        decision.Permitted.Should().BeFalse();
        decision.Conditions.Should().ContainSingle().Which.Code.Should().Be(KernelAuthorization.ActorResolvedCondition);
        harness.Evaluator.Requests.Should().BeEmpty();
        harness.Log.Entries.Should().ContainSingle();
    }

    /// <summary>
    /// The command catalogue for an object lists each command offered on its kind with the actor's dry-run decision,
    /// explained with the object as subject.
    /// </summary>
    [Fact(DisplayName = "Commands_ForAnObject_CarryTheirDryRunDecisions")]
    public async Task CommandsForAnObjectCarryTheirDryRunDecisions()
    {
        var harness = new Harness();
        harness.Evaluator.Policy = request => request.Capability.VerbClass == VerbClass.Approve
            ? AuthorizationDecision.Deny("Only a terminology approver may deprecate.", EvaluatedCondition.Unsatisfied("grant.present", "Hold concept.deprecate"))
            : AuthorizationDecision.Permit("Granted.", EvaluatedCondition.Satisfied("grant.present", "Hold concept.revise", Training));
        var concept = NodeRef.For(ConceptId.New());

        var commands = await harness.Probe.GetCommandsAsync(Tenant, concept, TestContext.Current.CancellationToken);

        commands.Select(c => (c.Command, c.Decision.Permitted)).Should().Equal((nameof(DeprecateConcept), false), (nameof(ReviseConcept), true));
        commands.Should().OnlyContain(c => c.Resource == concept && c.Explanation.Subject == concept);
        commands[0].Explanation.NextActions.Should().Equal(new NextAction("Hold concept.deprecate"));
        harness.Log.Entries.Should().HaveCount(2);
    }

    /// <summary>A command type without a declared capability is denied without asking the evaluator (fail closed).</summary>
    [Fact(DisplayName = "Command_WithoutCapability_IsDenied")]
    [KernelRule("K-AUTH-7")]
    public async Task CommandWithoutCapabilityIsDenied()
    {
        var harness = new Harness();

        var decision = await harness.Authorization.AuthorizeAsync(Monitor, new UndeclaredCommand(Tenant), TestContext.Current.CancellationToken);

        decision.Permitted.Should().BeFalse();
        decision.Conditions.Should().ContainSingle().Which.Code.Should().Be(KernelAuthorization.CapabilityDeclaredCondition);
        harness.Evaluator.Requests.Should().BeEmpty();
    }

    /// <summary>A command whose resource identifier is empty is denied without asking the evaluator.</summary>
    [Fact(DisplayName = "Command_WithEmptyResource_IsDenied")]
    public async Task CommandWithEmptyResourceIsDenied()
    {
        var harness = new Harness();

        var decision = await harness.Authorization.AuthorizeAsync(
            Monitor, new ReviseConcept(Tenant, default, "Label", "Definition", "k-2", Reason), TestContext.Current.CancellationToken);

        decision.Permitted.Should().BeFalse();
        decision.Conditions.Should().ContainSingle().Which.Code.Should().Be(KernelAuthorization.ResourceNamedCondition);
        harness.Evaluator.Requests.Should().BeEmpty();
    }

    /// <summary>A denial without a reason gets the kernel's denial message on both paths.</summary>
    [Fact(DisplayName = "Denial_WithoutReason_GetsTheKernelMessage")]
    public async Task DenialWithoutReasonGetsTheKernelMessage()
    {
        var harness = new Harness();
        harness.Evaluator.Policy = _ => new AuthorizationDecision(false);

        var decision = await harness.Probe.CanIAsync(
            Tenant, new Capability("concept.revise", VerbClass.Execute), NodeRef.For(ConceptId.New()), TestContext.Current.CancellationToken);

        decision.Reason.Should().Be(KernelErrors.AuthorizationDenied.Message);
    }

    /// <summary>
    /// A caller denied on an existing code system (whether matched by ID or URI) must be refused even when they hold a
    /// tenant-level <c>code_system.import_version</c> grant, and nothing is written.
    /// </summary>
    [Theory(DisplayName = "ImportCodeSystemVersion_DeniedOnExistingCodeSystem_RefusesWithoutTenantFallbackOrWrites")]
    [InlineData(true)]
    [InlineData(false)]
    [KernelRule("K-AUTH-1")]
    public async Task ImportCodeSystemVersionDeniedOnExistingCodeSystemRefusesWithoutTenantFallbackOrWrites(bool matchById)
    {
        var ct = TestContext.Current.CancellationToken;
        var existingCodeSystemId = CodeSystemId.New();
        var commandCodeSystemId = matchById ? existingCodeSystemId : CodeSystemId.New();
        var existingSystem = new CodeSystemView(
            existingCodeSystemId,
            KnownCodeSystems.SdtmCt,
            "CDISC SDTMCT Controlled Terminology",
            "CDISC",
            LicenseClass.Open);
        var registry = new StubConceptRegistry([existingSystem]);
        var harness = new Harness(registry);

        harness.Evaluator.Policy = request =>
            request.Resource == NodeRef.For(Tenant)
                ? AuthorizationDecision.Permit("Tenant grant held.")
                : AuthorizationDecision.Deny("Denied on existing code system.");

        var command = NewAutoRegisterImportCommand(commandCodeSystemId);

        var sent = await harness.Sender.SendAsync(command, cancellationToken: ct);

        sent.IsSuccess.Should().BeFalse();
        sent.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
        harness.Evaluator.Requests.Should().ContainSingle()
            .Which.Resource.Should().Be(NodeRef.For(commandCodeSystemId));
        harness.Transactions.Begun.Should().Be(1);
        harness.Transactions.Denials.Should().ContainSingle();
    }

    /// <summary>
    /// When the code system does not exist yet in the tenant's concept registry, <c>ImportCodeSystemVersion</c> with
    /// <c>AutoRegisterCodeSystem</c> falls back to the tenant-level <c>code_system.import_version</c> decision.
    /// </summary>
    [Fact(DisplayName = "ImportCodeSystemVersion_NonExistentCodeSystem_FallsBackToTenantGrant")]
    [KernelRule("K-AUTH-1")]
    public async Task ImportCodeSystemVersionNonExistentCodeSystemFallsBackToTenantGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var codeSystemId = CodeSystemId.New();
        var harness = new Harness(new StubConceptRegistry([]));

        harness.Evaluator.Policy = request =>
            request.Resource == NodeRef.For(Tenant)
                ? AuthorizationDecision.Permit("Tenant grant held.")
                : AuthorizationDecision.Deny("Code system does not exist yet.");

        var decision = await harness.Authorization.AuthorizeAsync(Monitor, NewAutoRegisterImportCommand(codeSystemId), ct);

        decision.Permitted.Should().BeTrue();
        harness.Evaluator.Requests.Select(r => r.Resource).Should().Equal(
            NodeRef.For(codeSystemId),
            NodeRef.For(Tenant));
    }

    /// <summary>
    /// When <see cref="IConceptRegistry"/> is unavailable, <see cref="KernelAuthorization"/> fails closed and does not
    /// fall back to the tenant-level grant on a code-system denial.
    /// </summary>
    [Fact(DisplayName = "ImportCodeSystemVersion_WithoutConceptRegistry_FailsClosedOnDenial")]
    [KernelRule("K-AUTH-1")]
    public async Task ImportCodeSystemVersionWithoutConceptRegistryFailsClosedOnDenial()
    {
        var ct = TestContext.Current.CancellationToken;
        var codeSystemId = CodeSystemId.New();
        var harness = new Harness();

        harness.Evaluator.Policy = request =>
            request.Resource == NodeRef.For(Tenant)
                ? AuthorizationDecision.Permit("Tenant grant held.")
                : AuthorizationDecision.Deny("Denied on code system.");

        var decision = await harness.Authorization.AuthorizeAsync(Monitor, NewAutoRegisterImportCommand(codeSystemId), ct);

        decision.Permitted.Should().BeFalse();
        harness.Evaluator.Requests.Should().ContainSingle()
            .Which.Resource.Should().Be(NodeRef.For(codeSystemId));
    }

    private static ImportCodeSystemVersion NewAutoRegisterImportCommand(CodeSystemId codeSystemId) =>
        new(
            Tenant,
            CodeSystemVersionId.New(),
            codeSystemId,
            "2024-09-27",
            new DateOnly(2024, 9, 27),
            new TerminologyPackage(new string('a', 64), "SDTM_CT_2024-09-27.tsv", KnownCodeSystems.SdtmCt, 128, "nci-evs-tsv"),
            [new CodeSystemEntryData("C66731", "Sex", null, "SEX", "Sex codelist", [])],
            $"import-{codeSystemId.Value:N}",
            Reason,
            new CodeSystemRegistration(KnownCodeSystems.SdtmCt, "CDISC SDTMCT Controlled Terminology", "CDISC", LicenseClass.Open));

    private sealed record UndeclaredCommand(TenantId TenantId, string IdempotencyKey = "k", string ReasonForChange = Reason) : ICommand<TenantId>;

    private sealed class Harness
    {
        public Harness(IConceptRegistry? conceptRegistry = null)
        {
            var services = new ServiceCollection()
                .AddSingleton<IClock>(Clock)
                .AddSingleton<ICurrentActor>(CurrentActor)
                .AddSingleton<IAuthorizationEvaluator>(Evaluator)
                .AddSingleton<IKernelUnitOfWorkFactory>(Transactions)
                .AddSingleton<ILogger<KernelAuthorization>>(Log);
            if (conceptRegistry is not null)
            {
                services.AddSingleton(conceptRegistry);
            }

            var provider = services
                .AddKernelAuthorization()
                .AddKernelCommandPipeline()
                .BuildServiceProvider();
            var scope = provider.CreateScope().ServiceProvider;
            Sender = scope.GetRequiredService<IKernelCommandSender>();
            Probe = scope.GetRequiredService<IAuthorizationProbe>();
            Authorization = scope.GetRequiredService<KernelAuthorization>();
        }

        public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero));

        public SettableActor CurrentActor { get; } = new() { Actor = Monitor };

        public RecordingEvaluator Evaluator { get; } = new();

        public DenialRecorder Transactions { get; } = new();

        public CapturingLogger Log { get; } = new();

        public IKernelCommandSender Sender { get; }

        public IAuthorizationProbe Probe { get; }

        public KernelAuthorization Authorization { get; }
    }

    private sealed class SettableActor : ICurrentActor
    {
        public Actor? Actor { get; set; }
    }

    private sealed class RecordingEvaluator : IAuthorizationEvaluator
    {
        public Func<AuthorizationRequest, AuthorizationDecision> Policy { get; set; } = _ => AuthorizationDecision.Permit();

        public List<AuthorizationRequest> Requests { get; } = [];

        public ValueTask<AuthorizationDecision> EvaluateAsync(AuthorizationRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return ValueTask.FromResult(Policy(request));
        }
    }

    /// <summary>Counts transactions and records denials; any other persistence call is a test failure.</summary>
    private sealed class DenialRecorder : IKernelUnitOfWorkFactory
    {
        public int Begun { get; private set; }

        public List<AuthorizationDecision> Denials { get; } = [];

        public IKernelCommandTransaction Begin(CommandExecution execution)
        {
            Begun++;
            return new Transaction(this);
        }

        private sealed class Transaction(DenialRecorder owner) : IKernelCommandTransaction
        {
            public IKernelUnitOfWork Work => throw new InvalidOperationException("A denied command has no unit of work.");

            public void RecordPermit(AuthorizationDecision permit) =>
                throw new InvalidOperationException("A denied command has no permit.");

            public void RecordProposalExecution(NodeRef proposal) =>
                throw new InvalidOperationException("A denied command executes no proposal.");

            public Task<IdempotentOutcome?> FindPriorOutcomeAsync(CancellationToken cancellationToken) =>
                throw new InvalidOperationException("A denied command is not replayed.");

            public Task<CommitOutcome> CommitAsync(string resultJson, CancellationToken cancellationToken) =>
                throw new InvalidOperationException("A denied command is not committed.");

            public Task RecordDenialAsync(AuthorizationDecision denial, CancellationToken cancellationToken)
            {
                owner.Denials.Add(denial);
                return Task.CompletedTask;
            }

            public Task RecordRefusalAsync(KernelError refusal, CancellationToken cancellationToken) =>
                throw new InvalidOperationException("A denied command reaches no handler.");

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class CapturingLogger : ILogger<KernelAuthorization>
    {
        public List<(LogLevel Level, EventId EventId, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, eventId, formatter(state, exception)));
    }

    private sealed class InMemoryGrantStore : IAuthorityStore
    {
        private readonly Dictionary<GrantId, Grant> _grants = [];

        public void Add(Grant grant) => _grants[grant.Id] = grant;

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>([.. _grants.Values.Where(g => g.TenantId == tenant && g.Grantee == actor)]);

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult(_grants.TryGetValue(grant, out var found) && found.TenantId == tenant ? found : null);

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(ScopePath.TenantWide);

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>> InspectEvidenceNodesAsync(
            TenantId tenant, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>>(new Dictionary<NodeRef, EvidenceNodeClassification>());
    }

    private sealed class StubConceptRegistry(IReadOnlyList<CodeSystemView> codeSystems) : IConceptRegistry
    {
        public Task<ConceptVersionView?> ResolveAsync(TenantId tenant, ConceptRef concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<ConceptVersionView?> GetCurrentAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<ConceptVersionView?> FindBiomedicalConceptAsync(TenantId tenant, string cdiscConceptCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<CodeSystemView?> GetCodeSystemAsync(TenantId tenant, CodeSystemId codeSystemId, CancellationToken cancellationToken = default) =>
            Task.FromResult(codeSystems.FirstOrDefault(s => s.Id == codeSystemId));

        public Task<CodeSystemView?> FindCodeSystemAsync(TenantId tenant, string codeSystemUri, CancellationToken cancellationToken = default) =>
            Task.FromResult(codeSystems.FirstOrDefault(s => string.Equals(s.Uri, codeSystemUri, StringComparison.Ordinal)));

        public Task<CodeSystemVersionView?> FindCodeSystemVersionAsync(TenantId tenant, string codeSystemUri, string version, CancellationToken cancellationToken = default) =>
            Task.FromResult<CodeSystemVersionView?>(null);

        public Task<IReadOnlyList<CodeSystemEntryView>> LookupAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CodeSystemEntryView>>([]);

        public Task<IReadOnlyList<CodeSystemEntryView>> GetGroupAsync(TenantId tenant, CodeSystemVersionId version, string groupCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CodeSystemEntryView>>([]);

        public Task<IReadOnlyList<ConceptMappingView>> ResolveCodingAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);

        public Task<IReadOnlyList<ConceptMappingView>> GetMappingsAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);
    }
}
