using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Host.Onboarding;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Audit;
using Cadence.Security.Authentication;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Unit verification for Keycloak self-registration claim writeback, the dedicated trial onboarding operator,
/// commercial vs. clinical authority separation, and expired-trial read/export preservation.
/// </summary>
[Trait("Category", "Unit")]
public sealed class CommercialAndOnboardingUnitTests
{
    private static readonly DateTimeOffset T0 = FakeClock.DefaultStart;

    [Fact(DisplayName = "TrialOnboardingOperator_IsPermittedToProvisionTenants_WithoutDevelopmentBootstrap")]
    public async Task TrialOnboardingOperatorIsPermittedToProvisionTenantsWithoutDevelopmentBootstrap()
    {
        var tenantId = TenantId.New();
        var options = new KernelAuthorityOptions(new HashSet<string>([KernelAuthorityOptions.TrialOnboardingOperator.Id]));
        var evaluator = new AuthorityEvaluator(new EmptyAuthorityStore(), options);

        var decision = await evaluator.EvaluateAsync(
            new AuthorizationRequest(
                KernelAuthorityOptions.TrialOnboardingOperator,
                tenantId,
                new Capability("tenant.provision", VerbClass.Execute),
                NodeRef.For(tenantId),
                T0,
                T0),
            CancellationToken.None);

        decision.Permitted.Should().BeTrue();

        var randomUserDecision = await evaluator.EvaluateAsync(
            new AuthorizationRequest(
                Actor.Person("01960000-0000-7000-8000-000000000010"),
                tenantId,
                new Capability("tenant.provision", VerbClass.Execute),
                NodeRef.For(tenantId),
                T0,
                T0),
            CancellationToken.None);

        randomUserDecision.Permitted.Should().BeFalse();
    }

    [Fact(DisplayName = "CompleteCommercialEntitlement_NeverGrantsClinicalVisibilityOrCommandAuthority_WithoutStudyGrant")]
    public async Task CompleteCommercialEntitlementNeverGrantsClinicalVisibilityOrCommandAuthorityWithoutStudyGrant()
    {
        var tenantId = TenantId.New();
        var sponsorId = OrganizationId.New();
        var studyId = StudyId.New();
        var studyRef = NodeRef.For(studyId);
        var obsRef = NodeRef.For(ObservationId.New());
        var callerWithoutStudyGrant = Actor.Person("01960000-0000-7000-8000-000000000020");

        // Even when the tenant holds CommercialTier.Complete and all eight product families,
        // commercial state is orthogonal to AuthorityEvaluator and GrantNodeVisibility.
        CommercialCatalog.FamiliesForTier(CommercialTier.Complete).Should().HaveCount(8);

        var store = new SingleStudyAuthorityStore(sponsorId, studyId);
        var visibility = new GrantNodeVisibility(store, new FakeClock(T0));
        var masked = await visibility.MaskAsync(
            tenantId,
            callerWithoutStudyGrant,
            [studyRef, obsRef],
            CancellationToken.None);

        masked.Should().ContainKey(studyRef).WhoseValue.Should().Be(MaskReason.NotPermitted);
        masked.Should().ContainKey(obsRef).WhoseValue.Should().Be(MaskReason.NotPermitted);

        var evaluator = new AuthorityEvaluator(
            store,
            new KernelAuthorityOptions(new HashSet<string>([KernelAuthorityOptions.TrialOnboardingOperator.Id])));

        var commandDecision = await evaluator.EvaluateAsync(
            new AuthorizationRequest(
                callerWithoutStudyGrant,
                tenantId,
                new Capability("observation.record", VerbClass.Execute),
                studyRef,
                T0,
                T0),
            CancellationToken.None);

        commandDecision.Permitted.Should().BeFalse();
        commandDecision.Conditions.Should().ContainSingle(c => !c.Met && c.Code == AuthorityEvaluator.GrantCondition);
    }

    [Fact(DisplayName = "ExpiredTrialSubscription_RefusesClinicalMutationsWith403_WhileAdmittingBaselineKernelCommands")]
    public async Task ExpiredTrialSubscriptionRefusesClinicalMutationsWith403WhileAdmittingBaselineKernelCommands()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenantId = TenantId.New();
        var sponsorId = OrganizationId.New();
        var subscriptionId = SubscriptionId.New();
        var clock = new FakeClock(T0.AddDays(15));

        var expiredReader = new StubEntitlementReader(new TenantEntitlementSnapshot(
            tenantId,
            subscriptionId,
            CommercialTier.Individual,
            SubscriptionStatus.Expired,
            StartedAt: T0,
            TrialEndsAt: T0.AddDays(14),
            IsReadOnly: true,
            ProductFamilies: [ProductFamily.Blueprint, ProductFamily.Capture]));

        var unitOfWork = new RecordingNoOpUnitOfWorkFactory();
        await using var services = new ServiceCollection()
            .AddSingleton<IClock>(clock)
            .AddSingleton<ICurrentActor>(new FixedActor(Actor.Person("01960000-0000-7000-8000-000000000030")))
            .AddSingleton<IAuthorizer>(new PermitAllAuthorizer())
            .AddSingleton<ITenantEntitlementReader>(expiredReader)
            .AddSingleton<IKernelUnitOfWorkFactory>(unitOfWork)
            .AddKernelCommandPipeline()
            .BuildServiceProvider();

        var sender = services.GetRequiredService<IKernelCommandSender>();

        // 1. Clinical study mutation is blocked with 403 K.Subscription.Expired (audited as a refusal without committing).
        var studyResult = await sender.SendAsync(
            new RegisterStudy(
                tenantId,
                StudyId.New(),
                sponsorId,
                "TRIAL-EXP-101",
                "Blocked Post-Trial Study",
                "Phase II",
                "idem-blocked-study",
                "Attempt study creation after trial expiry"),
            cancellationToken: ct);

        studyResult.IsSuccess.Should().BeFalse();
        studyResult.Error!.Code.Should().Be(KernelErrors.SubscriptionExpired.Code);
        studyResult.Error.Code.Should().Be("K.Subscription.Expired");
        studyResult.Error.HttpStatus.Should().Be(403);
        unitOfWork.CommittedCount.Should().Be(0, "expired-trial refusal never commits state mutations");
        unitOfWork.Refusals.Should().ContainSingle(r => r.Code == "K.Subscription.Expired");

        // 2. Baseline regulated capability ([BaselineKernelCommand], e.g. Attest / ApplyLock / ReleaseLock / ActivateSubscription) is never blocked by subscription expiry,
        //    whereas SwitchTrialTier, GrantProductEntitlement, and RevokeProductEntitlement are NOT baseline so expired workspaces cannot bypass scoped activation.
        BaselineKernelCommandAttribute.IsBaseline(typeof(Attest)).Should().BeTrue();
        BaselineKernelCommandAttribute.IsBaseline(typeof(SignCollectionInstance)).Should().BeTrue();
        BaselineKernelCommandAttribute.IsBaseline(typeof(ApplyLock)).Should().BeTrue();
        BaselineKernelCommandAttribute.IsBaseline(typeof(ReleaseLock)).Should().BeTrue();
        BaselineKernelCommandAttribute.IsBaseline(typeof(DefineRole)).Should().BeTrue();
        BaselineKernelCommandAttribute.IsBaseline(typeof(IssueGrant)).Should().BeTrue();
        BaselineKernelCommandAttribute.IsBaseline(typeof(ActivateSubscription)).Should().BeTrue();
        BaselineKernelCommandAttribute.IsBaseline(typeof(GrantProductEntitlement)).Should().BeFalse();
        BaselineKernelCommandAttribute.IsBaseline(typeof(RevokeProductEntitlement)).Should().BeFalse();
        BaselineKernelCommandAttribute.IsBaseline(typeof(SwitchTrialTier)).Should().BeFalse();
        BaselineKernelCommandAttribute.IsBaseline(typeof(RegisterStudy)).Should().BeFalse();
        BaselineKernelCommandAttribute.IsBaseline(typeof(RecordObservation)).Should().BeFalse();
        BaselineKernelCommandAttribute.IsBaseline(typeof(RecordCollectedValues)).Should().BeFalse();
    }

    [Fact(DisplayName = "TrialTierSwitchPreservesTrialCountdown_AndActivateSubscriptionRequiresValidatedStudyScoping")]
    public void TrialTierSwitchPreservesTrialCountdownAndActivateSubscriptionRequiresValidatedStudyScoping()
    {
        var tenantId = TenantId.New();
        var subscriptionId = SubscriptionId.New();
        var actor = Actor.Person("01960000-0000-7000-8000-000000000040");
        var trialEnd = T0.AddDays(30);

        var subscription = new Subscription(
            subscriptionId,
            tenantId,
            CommercialTier.Individual,
            SubscriptionStatus.Trialing,
            startedAt: T0,
            trialEndsAt: trialEnd,
            createdBy: actor.Id,
            reasonForChange: "Start trial");

        subscription.Status.Should().Be(SubscriptionStatus.Trialing);
        subscription.TrialEndsAt.Should().Be(trialEnd);

        // Switching tiers during an active trial appends bitemporal SubscriptionPeriod + ProductEntitlement rows,
        // keeps Status == Trialing, and preserves original 30-day TrialEndsAt and prior CreatedBy/ReasonForChange.
        subscription.SwitchTier(CommercialTier.Select, T0.AddDays(1), "actor-select", "Switch trial tier to Select");
        subscription.Tier.Should().Be(CommercialTier.Select);
        subscription.Status.Should().Be(SubscriptionStatus.Trialing);
        subscription.TrialEndsAt.Should().Be(trialEnd);
        EnabledProductFamilies(subscription).Should().HaveCount(5);

        subscription.SwitchTier(CommercialTier.Complete, T0.AddDays(2), "actor-complete-1", "Switch trial tier to Complete");
        subscription.Tier.Should().Be(CommercialTier.Complete);
        subscription.Status.Should().Be(SubscriptionStatus.Trialing);
        subscription.TrialEndsAt.Should().Be(trialEnd);
        EnabledProductFamilies(subscription).Should().HaveCount(8);

        subscription.SwitchTier(CommercialTier.Select, T0.AddDays(3), "actor-narrow", "Narrow trial tier to Select");
        EnabledProductFamilies(subscription).Should().HaveCount(5);

        subscription.SwitchTier(CommercialTier.Complete, T0.AddDays(4), "actor-complete-2", "Re-expand trial tier to Complete");
        subscription.Tier.Should().Be(CommercialTier.Complete);
        subscription.TrialEndsAt.Should().Be(trialEnd);
        EnabledProductFamilies(subscription).Should().HaveCount(8);
        subscription.Periods.Should().Contain(p => p.CreatedBy == actor.Id && p.ReasonForChange == "Start trial", "original period row is preserved untouched in bitemporal history");

        // Validation rejects missing or invalid scoping fields with structured per-field errors.
        var missingErrors = SubscriptionScopingValidator.Validate(null);
        missingErrors.Keys.Should().BeEquivalentTo(
            "study_phase",
            "study_duration_months",
            "countries",
            "site_count",
            "participant_count",
            "active_study_count",
            "billing_confirmation");

        var invalidScoping = new SubscriptionScoping(
            StudyPhase: new string('X', 65),
            StudyDurationMonths: 0,
            Countries: ["  "],
            SiteCount: -1,
            ParticipantCount: 0,
            ActiveStudyCount: 0,
            BillingConfirmation: "PO");
        var invalidErrors = SubscriptionScopingValidator.Validate(invalidScoping);
        invalidErrors.Keys.Should().BeEquivalentTo(
            "study_phase",
            "study_duration_months",
            "countries",
            "site_count",
            "participant_count",
            "active_study_count",
            "billing_confirmation");

        // Valid scoping transitions both Expired and Trialing workspaces to Active and records scoping metadata.
        subscription.Expire(T0.AddDays(31), actor.Id, "Trial window elapsed");
        subscription.Status.Should().Be(SubscriptionStatus.Expired);
        subscription.IsExpiredAt(T0.AddDays(31)).Should().BeTrue();

        var validScoping = new SubscriptionScoping(
            StudyPhase: "Phase II",
            StudyDurationMonths: 18,
            Countries: ["US", "DE", "NL"],
            SiteCount: 14,
            ParticipantCount: 220,
            ActiveStudyCount: 2,
            BillingConfirmation: "PO-2026-8841");
        SubscriptionScopingValidator.Validate(validScoping).Should().BeEmpty();

        subscription.Activate(CommercialTier.Select, validScoping, T0.AddDays(32), actor.Id, "Scoped activation");
        subscription.Status.Should().Be(SubscriptionStatus.Active);
        subscription.Tier.Should().Be(CommercialTier.Select);
        subscription.IsExpiredAt(T0.AddDays(32)).Should().BeFalse();
        subscription.GetScoping().Should().NotBeNull();
        subscription.GetScoping()!.StudyPhase.Should().Be("Phase II");
        subscription.GetScoping()!.Countries.Should().Equal("US", "DE", "NL");
        subscription.GetScoping()!.BillingConfirmation.Should().Be("PO-2026-8841");
    }

    [Fact(DisplayName = "SubscriptionQuoteToken_VerifiesHmacBoundQuotes_AndRejectsRawPoTamperingWrongTenantOrExpiry")]
    public void SubscriptionQuoteTokenVerifiesHmacBoundQuotesAndRejectsRawPoTamperingWrongTenantOrExpiry()
    {
        const string secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"; // pragma: allowlist secret
        var tenantId = TenantId.New();
        var scoping = new SubscriptionScoping(
            StudyPhase: "Phase II",
            StudyDurationMonths: 18,
            Countries: ["US", "DE"],
            SiteCount: 12,
            ParticipantCount: 240,
            ActiveStudyCount: 2,
            BillingConfirmation: "pending");

        string token = SubscriptionQuoteToken.Issue(
            signingSecret: secret,
            tenantId: tenantId,
            tier: CommercialTier.Select,
            scoping: scoping,
            quoteReference: "QUOTE-2026-901",
            issuedAt: T0,
            expiresAt: T0.AddHours(4));
        token.Should().StartWith("qtk1.");

        var signedScoping = scoping with { BillingConfirmation = token };
        SubscriptionQuoteToken.TryVerify(
            token,
            secret,
            tenantId,
            CommercialTier.Select,
            signedScoping,
            T0.AddHours(1),
            out var verified).Should().BeTrue();
        verified!.QuoteReference.Should().Be("QUOTE-2026-901");

        // Plain PO string is rejected
        SubscriptionQuoteToken.TryVerify("PO-2026-8841", secret, tenantId, CommercialTier.Select, signedScoping, T0, out _)
            .Should().BeFalse();

        // Wrong tenant, escalated tier, inflated scoping cap, expired token, or tampered signature all fail closed
        SubscriptionQuoteToken.TryVerify(token, secret, TenantId.New(), CommercialTier.Select, signedScoping, T0, out _)
            .Should().BeFalse();
        SubscriptionQuoteToken.TryVerify(token, secret, tenantId, CommercialTier.Complete, signedScoping, T0, out _)
            .Should().BeFalse();
        SubscriptionQuoteToken.TryVerify(token, secret, tenantId, CommercialTier.Select, signedScoping with { SiteCount = 13 }, T0, out _)
            .Should().BeFalse();
        SubscriptionQuoteToken.TryVerify(token, secret, tenantId, CommercialTier.Select, signedScoping, T0.AddHours(5), out _)
            .Should().BeFalse();
        SubscriptionQuoteToken.TryVerify(token[..^2] + "ff", secret, tenantId, CommercialTier.Select, signedScoping, T0, out _)
            .Should().BeFalse();

        SubscriptionQuoteToken.MinSecretLength.Should().Be(16);
        new CommercialQuoteOptions("secret-not-in-tostring").ToString().Should().NotContain("secret-not-in-tostring");
    }

    [Theory(DisplayName = "KernelHost_RejectsBlankOrShortCommercialQuoteSigningSecret_AtStartupWithoutFallingBackToGatewaySecret")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("short-secret-15")]
    [InlineData("   short   ")]
    public void KernelHostRejectsBlankOrShortCommercialQuoteSigningSecretAtStartup(string invalidQuoteSecret)
    {
        using var misconfiguredHost = new StartupValidationFactory<Cadence.Kernel.Host.Program>(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseTestPostgresConnectionString()
            .UseSetting("CommercialQuote:SigningSecret", invalidQuoteSecret));

        Action validateAll = () =>
        {
            foreach (var startupValidator in misconfiguredHost.Services.GetServices<IStartupValidator>())
            {
                startupValidator.Validate();
            }
        };
        validateAll.Should().Throw<OptionsValidationException>()
            .Which.Message.Should().Contain("CommercialQuote:SigningSecret");

        var ex = misconfiguredHost.ValidateStartup().Should().BeOfType<OptionsValidationException>().Which;
        ex.Message.Should().Contain("CommercialQuote:SigningSecret");
        if (!string.IsNullOrWhiteSpace(invalidQuoteSecret))
        {
            ex.Message.Should().NotContain(invalidQuoteSecret.Trim());
        }
    }

    [Fact(DisplayName = "KernelHost_RejectsMissingFallbackOrInvalidAuditKey_ThroughStartupValidators")]
    public void KernelHostRejectsMissingFallbackOrInvalidAuditKeyThroughStartupValidators()
    {
        using (var blankSecurityFallback = new StartupValidationFactory<Cadence.Kernel.Host.Program>(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseTestPostgresConnectionString()
            .UseSetting("Security:GatewaySecret", string.Empty)
            .ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CommercialQuote:SigningSecret"] = null,
            }))))
        {
            blankSecurityFallback.ValidateStartup().Should().BeOfType<OptionsValidationException>()
                .Which.Message.Should().Contain("CommercialQuote:SigningSecret");
        }

        using (var missingGatewayFallback = new StartupValidationFactory<Cadence.Kernel.Host.Program>(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseTestPostgresConnectionString()
            .UseSetting("GATEWAY_SECRET", string.Empty)
            .ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CommercialQuote:SigningSecret"] = null,
                ["Security:GatewaySecret"] = null,
            }))))
        {
            var ex = missingGatewayFallback.ValidateStartup().Should().BeOfType<OptionsValidationException>().Which;
            ex.Message.Should().Contain("GATEWAY_SECRET").And.Contain("CommercialQuote:SigningSecret");
        }

        using var missingAuditKey = new StartupValidationFactory<Cadence.Kernel.Host.Program>(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseTestPostgresConnectionString()
            .UseSetting(AuditSecretKey.EnvironmentVariable, string.Empty));
        missingAuditKey.ValidateStartup().Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain(AuditSecretKey.EnvironmentVariable);
    }

    [Fact(DisplayName = "KernelHost_WithNullCommercialQuoteSigningSecret_FallsBackToGatewaySecret_ServesHealthz_AndActivatesAndUpdatesEntitlements")]
    public async Task KernelHostWithNullCommercialQuoteSigningSecretFallsBackToGatewaySecretServesHealthzAndActivatesSubscription()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenantId = TenantId.New();
        var subscriptionId = SubscriptionId.New(T0);
        var subscription = new Subscription(
            subscriptionId,
            tenantId,
            CommercialTier.Individual,
            SubscriptionStatus.Trialing,
            startedAt: T0,
            trialEndsAt: T0.AddDays(30),
            createdBy: "svc:trial-onboarding",
            reasonForChange: "Initial trial workspace");
        var store = new InMemorySubscriptionUnitOfWork(subscription);

        await using var factory = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseTestPostgresConnectionString()
                .ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["CommercialQuote:SigningSecret"] = null,
                    ["Security:GatewaySecret"] = null,
                }));

            builder.ConfigureServices(services =>
            {
                services.RemoveBackgroundHostedServices();
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(new FakeClock(T0));
                services.RemoveAll<ITenantDirectory>();
                services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory(tenantId));
                services.RemoveAll<ITenantEntitlementReader>();
                services.AddSingleton<ITenantEntitlementReader>(store);
                services.RemoveAll<IKernelUnitOfWorkFactory>();
                services.AddSingleton<IKernelUnitOfWorkFactory>(store);
                services.RemoveAll<IAuthorityStore>();
                services.AddSingleton<IAuthorityStore>(new EmptyAuthorityStore());
                services.RemoveAll<IAuthorizer>();
                services.AddSingleton<IAuthorizer>(new PermitAllAuthorizer());
            });
        });

        using var anonymousClient = factory.CreateClient();
        var healthResponse = await anonymousClient.GetAsync("/healthz", ct);
        healthResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var scoping = new SubscriptionScoping(
            StudyPhase: "Phase II",
            StudyDurationMonths: 18,
            Countries: ["DE", "US"],
            SiteCount: 10,
            ParticipantCount: 180,
            ActiveStudyCount: 2,
            BillingConfirmation: "pending");
        string quoteToken = SubscriptionQuoteToken.Issue(
            signingSecret: TestSecurityContext.GatewaySecret,
            tenantId: tenantId,
            tier: CommercialTier.Select,
            scoping: scoping,
            quoteReference: "QUOTE-STARTUP-200",
            issuedAt: T0,
            expiresAt: T0.AddHours(2));

        var callerIdentity = TestSecurityContext.Identity("sponsor.admin", "Sponsor Admin");
        using var signedClient = factory.CreateSignedClient(callerIdentity);
        using var activateRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/kernel/entitlements/activate")
        {
            Content = JsonContent.Create(
                new KernelActivateSubscriptionRequest(
                    Tier: "Select",
                    StudyPhase: scoping.StudyPhase,
                    StudyDurationMonths: scoping.StudyDurationMonths,
                    Countries: scoping.Countries,
                    SiteCount: scoping.SiteCount,
                    ParticipantCount: scoping.ParticipantCount,
                    ActiveStudyCount: scoping.ActiveStudyCount,
                    BillingConfirmation: quoteToken),
                options: new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }),
        };
        activateRequest.Headers.Add("Idempotency-Key", "activate-startup-validated-01");
        activateRequest.Headers.Add(GatewayHeaders.ChangeReason, "Activate workspace subscription with signed quote");

        var activateResponse = await signedClient.SendAsync(activateRequest, ct);
        string activateBody = await activateResponse.Content.ReadAsStringAsync(ct);
        activateResponse.StatusCode.Should().Be(HttpStatusCode.OK, activateBody);
        using (var doc = JsonDocument.Parse(activateBody))
        {
            doc.RootElement.GetProperty("status").GetString().Should().Be("Active");
            doc.RootElement.GetProperty("tier").GetString().Should().Be("Select");
        }

        // Verify GrantProductEntitlementHandler and RevokeProductEntitlementHandler also resolve the validated CommercialQuoteOptions
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("sponsor.admin");
        var sender = scope.ServiceProvider.GetRequiredService<IKernelCommandSender>();

        var granted = await sender.SendAsync(
            new GrantProductEntitlement(
                tenantId,
                ProductEntitlementId.New(T0),
                subscriptionId,
                ProductFamily.Vigil,
                "grant-vigil-01",
                "Grant Vigil add-on under verified quote",
                QuoteToken: quoteToken),
            cancellationToken: ct);
        granted.IsSuccess.Should().BeTrue(granted.Error?.Message);

        var revoked = await sender.SendAsync(
            new RevokeProductEntitlement(
                tenantId,
                subscriptionId,
                ProductFamily.Vigil,
                "revoke-vigil-01",
                "Revoke Vigil add-on under verified quote",
                QuoteToken: quoteToken),
            cancellationToken: ct);
        revoked.IsSuccess.Should().BeTrue(revoked.Error?.Message);

        var forgedRevoke = await sender.SendAsync(
            new RevokeProductEntitlement(
                tenantId,
                subscriptionId,
                ProductFamily.Orbit,
                "revoke-forged-01",
                "Attempt unverified revoke",
                QuoteToken: "PO-UNSIGNED"),
            cancellationToken: ct);
        forgedRevoke.IsSuccess.Should().BeFalse();
        forgedRevoke.Error!.Code.Should().Be(CommercialErrors.QuoteInvalid.Code);
        forgedRevoke.Error.Message.Should().NotContain(TestSecurityContext.GatewaySecret);
    }

    [Fact(DisplayName = "HttpKeycloakOnboardingClient_WritesTenantClaimExplicitSiteAndStudyScopesWithoutProfileMutationOrWildcard_AndFailsClosedWhenUnconfigured")]
    public async Task HttpKeycloakOnboardingClientWritesTenantClaimExplicitSiteAndStudyScopesWithoutProfileMutationOrWildcardAndFailsClosedWhenUnconfigured()
    {
        var ct = TestContext.Current.CancellationToken;
        string subjectId = "4e999999-1111-4444-8888-999999999999";
        string tenantCode = "trial-4e9999991111";
        var handler = new FakeKeycloakAdminHandler(subjectId);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["KeycloakAdmin:BaseUrl"] = "http://keycloak.internal:8080",
                ["KeycloakAdmin:Realm"] = "cadence",
                ["KeycloakAdmin:AdminRealm"] = "master",
                ["KeycloakAdmin:ClientId"] = "admin-cli",
                ["KeycloakAdmin:AdminUsername"] = "admin",
                ["KeycloakAdmin:AdminPassword"] = "admin-secret",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeycloakOnboarding(config);
        services.AddHttpClient(KeycloakOnboardingServiceCollectionExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        await using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<IKeycloakOnboardingClient>();
        var scopeSync = provider.GetRequiredService<IKernelIdentityScopeSynchronizer>();

        await client.AssignTrialWorkspaceAsync(
            subjectId,
            tenantCode,
            ["Sponsor Admin", "Sponsor Designer", "Site Investigator"],
            ["SITE-MERIDIAN"],
            [],
            ct);

        handler.TokenRequested.Should().BeTrue();
        handler.ProfileEndpointCalled.Should().BeFalse("runtime code must never weaken Keycloak declarative user-profile policy");
        handler.UpdatedUserJson.Should().NotBeNull();
        handler.UpdatedUserJson!["username"]!.GetValue<string>().Should().Be("founder@meridian.example");
        handler.UpdatedUserJson["email"]!.GetValue<string>().Should().Be("founder@meridian.example");
        handler.UpdatedUserJson["firstName"]!.GetValue<string>().Should().Be("Elena");
        handler.UpdatedUserJson["attributes"]!["tenant_id"]![0]!.GetValue<string>().Should().Be(tenantCode);
        handler.UpdatedUserJson["attributes"]!["site_id"]![0]!.GetValue<string>().Should().Be("SITE-MERIDIAN");
        handler.UpdatedUserJson["attributes"]!["study_ids"].Should().BeNull("onboarding must never stamp wildcard study_ids = ['*'] onto OIDC tokens");
        handler.AssignedRoleNames.Should().Equal("Sponsor Admin", "Sponsor Designer", "Site Investigator");

        await scopeSync.GrantStudyScopeAsync(Actor.Person(subjectId), TenantId.New(), tenantCode, "MERIDIAN-101", ct);
        handler.ProfileEndpointCalled.Should().BeFalse("study scope sync must never call /users/profile");
        handler.UpdatedUserJson["attributes"]!["study_ids"]![0]!.GetValue<string>().Should().Be("MERIDIAN-101");
        handler.UpdatedUserJson["attributes"]!["study_ids"]!.AsArray().Select(n => n!.GetValue<string>())
            .Should().NotContain("*");

        // Blank KeycloakAdmin config fails closed instead of silently succeeding.
        var emptyConfig = new ConfigurationBuilder().Build();
        var unconfiguredServices = new ServiceCollection();
        unconfiguredServices.AddLogging();
        unconfiguredServices.AddKeycloakOnboarding(emptyConfig);
        await using var unconfiguredProvider = unconfiguredServices.BuildServiceProvider();
        var failClosedClient = unconfiguredProvider.GetRequiredService<IKeycloakOnboardingClient>();
        Func<Task> act = () => failClosedClient.AssignTrialWorkspaceAsync(
            subjectId,
            tenantCode,
            ["Sponsor Admin"],
            ["SITE-MERIDIAN"],
            [],
            ct);
        await act.Should().ThrowAsync<KeycloakOnboardingException>();
    }

    [Fact(DisplayName = "TrialOnboardingService_AndDevelopmentDemoData_GrantParticipantRegisterToExecutionForms_AndArtifactCapabilitiesToSponsorRoles")]
    public async Task TrialOnboardingServiceAndDevelopmentDemoDataGrantParticipantRegisterAndArtifactCapabilities()
    {
        var ct = TestContext.Current.CancellationToken;
        const string subjectId = "77777777-2222-4444-8888-aaaaaaaaaaaa";
        var sender = new RecordingBootstrapSender();
        var directory = new EmptyTenantDirectory();
        var entitlements = new StubEntitlementReader(new TenantEntitlementSnapshot(
            TenantId.New(),
            SubscriptionId: null,
            CommercialTier.Individual,
            SubscriptionStatus.Trialing,
            StartedAt: T0,
            TrialEndsAt: T0.AddDays(30),
            IsReadOnly: false,
            ProductFamilies: []));
        var keycloak = new NoOpKeycloakClient();

        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddScoped<ServiceActorScope>()
            .AddScoped<IKernelCommandSender>(_ => sender)
            .BuildServiceProvider();

        var service = new TrialOnboardingService(
            directory,
            new EmptyStudyDirectory(),
            new NoForeignBindingProbe(),
            entitlements,
            provider.GetRequiredService<IServiceScopeFactory>(),
            keycloak,
            new FakeClock(T0),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<TrialOnboardingService>>());

        var result = await service.BootstrapAsync(
            Actor.Person(subjectId),
            new TrialOnboardingInput("Meridian Bio", "US", "Individual"),
            ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);

        var definedRoles = sender.Commands.OfType<DefineRole>().ToDictionary(r => r.Code, r => r.Capabilities);
        definedRoles.Should().ContainKey("TRIAL_EXECUTION_FORMS");
        definedRoles["TRIAL_EXECUTION_FORMS"].Should().Contain(["execution.form.open", "participant.register"]);

        definedRoles.Should().ContainKey("SPONSOR_ADMIN");
        definedRoles["SPONSOR_ADMIN"].Should().Contain([
            "artifact.register",
            "artifact.add_version",
            "effectivity.declare",
            "effectivity.change_status",
            "attestation.sign",
            "simulation.run",
            "lock.release",
            "observation.review",
        ]);
        definedRoles["SPONSOR_ADMIN"].Should().NotContain("lock.apply", "lock.apply and lock.release are segregated across TRIAL_DATA_MANAGER and SPONSOR_ADMIN");

        definedRoles.Should().ContainKey("SPONSOR_DESIGNER");
        definedRoles["SPONSOR_DESIGNER"].Should().Contain([
            "protocol.submit_for_review",
            "protocol.return_to_draft",
            "protocol.approve",
            "artifact.register",
            "artifact.add_version",
            "effectivity.declare",
            "effectivity.change_status",
            "attestation.sign",
            "simulation.run",
        ]);

        definedRoles.Should().ContainKey("TRIAL_DATA_MANAGER");
        definedRoles["TRIAL_DATA_MANAGER"].Should().Contain(["simulation.run", "lock.apply", "observation.review"]);
        definedRoles["TRIAL_DATA_MANAGER"].Should().NotContain("lock.release", "TRIAL_DATA_MANAGER applies locks while SPONSOR_ADMIN releases them");

        var issuedGrants = sender.Commands.OfType<IssueGrant>().ToList();
        issuedGrants.Should().ContainSingle(g => g.Grantee == Actor.ServiceAccount("execution-forms"));
        issuedGrants.Should().ContainSingle(g =>
            g.Grantee == Actor.Person(subjectId) && g.Capability == SimulationCapabilities.Run.Token);
        issuedGrants.Should().ContainSingle(g =>
            g.Grantee == Actor.Person(subjectId)
            && g.IdempotencyKey.EndsWith(":grant:site-investigator", StringComparison.Ordinal)
            && g.WithGrantOption);
        issuedGrants.Should().ContainSingle(g =>
            g.Grantee == Actor.Person(subjectId)
            && g.Scope == AuthorityScope.Tenant()
            && g.IdempotencyKey.EndsWith(":grant:trial-data-manager", StringComparison.Ordinal)
            && g.WithGrantOption);

        sender.Commands.OfType<DefineQualificationRequirement>()
            .Select(r => r.Capability)
            .Should()
            .BeEquivalentTo(
                "participant.screen",
                "observation.record",
                "observation.correct",
                "collection.open",
                "collection.record",
                "collection.sign");

        var demoDesigner = Cadence.Kernel.Host.DevelopmentDemoData.Roles.Single(r => r.Code == "DEMO_DESIGNER");
        demoDesigner.Capabilities.Should().Contain([
            "protocol.submit_for_review",
            "protocol.return_to_draft",
            "protocol.approve",
            "artifact.register",
            "artifact.add_version",
            "effectivity.declare",
            "effectivity.change_status",
            "site.register",
            "study_site.link",
            "study_site.activate",
            "attestation.sign",
            "simulation.run",
            "lock.release",
            "subscription.switch_tier",
        ]);
        demoDesigner.Capabilities.Should().NotContain("lock.apply");

        var demoDm = Cadence.Kernel.Host.DevelopmentDemoData.Roles.Single(r => r.Code == "DEMO_DATA_MANAGER");
        demoDm.Capabilities.Should().Contain([
            "artifact.register",
            "artifact.add_version",
            "effectivity.declare",
            "effectivity.change_status",
            "site.register",
            "study_site.link",
            "study_site.activate",
            "simulation.run",
            "lock.apply",
            "observation.review",
            "subscription.switch_tier",
        ]);
        demoDm.Capabilities.Should().NotContain("lock.release");
    }

    [Fact(DisplayName = "TrialOnboarding_AndDemoSeed_BackfillSimulationRunGrants_WithoutDefineRoleHashConflict")]
    public async Task TrialOnboardingAndDemoSeedBackfillSimulationRunGrantsWithoutDefineRoleHashConflict()
    {
        var ct = TestContext.Current.CancellationToken;
        const string subjectId = "88888888-2222-4444-8888-bbbbbbbbbbbb";

        // 1. Existing trial workspace whose prior DefineRole commands lack simulation.run returns K.Command.IdempotencyConflict;
        //    BootstrapAsync tolerates the conflict and still issues the idempotent founder:simulation-run grant.
        var conflictingOnboardingSender = new RecordingBootstrapSender(conflictRoleCodes: ["SPONSOR_ADMIN", "SPONSOR_DESIGNER", "TRIAL_DATA_MANAGER"]);
        var existingTenantId = TenantId.New();
        var entitlements = new StubEntitlementReader(new TenantEntitlementSnapshot(
            existingTenantId,
            SubscriptionId: SubscriptionId.New(),
            CommercialTier.Individual,
            SubscriptionStatus.Trialing,
            StartedAt: T0,
            TrialEndsAt: T0.AddDays(30),
            IsReadOnly: false,
            ProductFamilies: [ProductFamily.Blueprint, ProductFamily.Capture]));

        await using var onboardingProvider = new ServiceCollection()
            .AddLogging()
            .AddScoped<ServiceActorScope>()
            .AddScoped<IKernelCommandSender>(_ => conflictingOnboardingSender)
            .BuildServiceProvider();

        var service = new TrialOnboardingService(
            new FixedTenantDirectory(existingTenantId),
            new EmptyStudyDirectory(),
            new NoForeignBindingProbe(),
            entitlements,
            onboardingProvider.GetRequiredService<IServiceScopeFactory>(),
            new NoOpKeycloakClient(),
            new FakeClock(T0),
            onboardingProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<TrialOnboardingService>>());

        var onboardingResult = await service.BootstrapAsync(
            Actor.Person(subjectId),
            new TrialOnboardingInput("Meridian Bio", "US", "Individual"),
            ct);

        onboardingResult.IsSuccess.Should().BeTrue(onboardingResult.Error?.Message);
        conflictingOnboardingSender.Commands.OfType<IssueGrant>().Should().ContainSingle(g =>
            g.Grantee == Actor.Person(subjectId)
            && g.Capability == SimulationCapabilities.Run.Token
            && g.RoleId == null
            && g.IdempotencyKey.EndsWith(":grant:simulation-run", StringComparison.Ordinal));

        // 2. Existing demo tenant where DEMO_DESIGNER and DEMO_DATA_MANAGER conflict with prior DefineRole hashes
        //    receives idempotent direct simulation.run grants for those users, while fresh demo tenants issue none.
        var freshDemoSender = new RecordingDemoSeedSender(conflictRoleCodes: []);
        await RunDemoSeedAsync(freshDemoSender, ct);
        freshDemoSender.Commands.OfType<IssueGrant>()
            .Where(g => g.Capability == SimulationCapabilities.Run.Token)
            .Should().BeEmpty("fresh demo roles already include simulation.run");
        freshDemoSender.Commands.OfType<ProvisionSubscription>()
            .Should().ContainSingle().Which.Should().Match<ProvisionSubscription>(ps =>
                ps.Tier == CommercialTier.Complete
                && ps.Status == SubscriptionStatus.Active
                && ps.TrialEndsAt == null);
        freshDemoSender.Commands.OfType<IssueGrant>()
            .Should().ContainSingle(
                g => g.Scope == AuthorityScope.Tenant()
                    && g.IdempotencyKey.EndsWith(":grant:dm.lead", StringComparison.Ordinal),
                "dm.lead receives a tenant-scoped DEMO_DATA_MANAGER grant so subscription.switch_tier works on /plans");

        var legacyDemoSender = new RecordingDemoSeedSender(conflictRoleCodes: ["DEMO_DESIGNER", "DEMO_DATA_MANAGER"]);
        await RunDemoSeedAsync(legacyDemoSender, ct);
        var backfilledGrants = legacyDemoSender.Commands.OfType<IssueGrant>()
            .Where(g => g.Capability == SimulationCapabilities.Run.Token)
            .ToList();
        backfilledGrants.Should().HaveCount(3);
        backfilledGrants.Select(g => g.IdempotencyKey).Should().BeEquivalentTo(
            "development-demo:grant:designer_demo:simulation.run",
            "development-demo:grant:designer.lead:simulation.run",
            "development-demo:grant:dm.lead:simulation.run");
        legacyDemoSender.Commands.OfType<IssueGrant>()
            .Where(g => g.Capability == "subscription.switch_tier")
            .Select(g => g.IdempotencyKey)
            .Should().BeEquivalentTo(
                "development-demo:grant:designer_demo:subscription.switch_tier",
                "development-demo:grant:designer.lead:subscription.switch_tier",
                "development-demo:grant:dm.lead:subscription.switch_tier");
    }

    [Fact(DisplayName = "DeclareEffectivity_EnforcesContractedCountriesAndStudyDurationHorizon_InKernelCommandPipeline")]
    public async Task DeclareEffectivityEnforcesContractedCountriesAndStudyDurationHorizonInKernelCommandPipeline()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenantId = TenantId.New();
        var subscriptionId = SubscriptionId.New();
        var protocolVersionId = ProtocolVersionId.New();
        var clock = new FakeClock(T0);

        var scopedReader = new StubEntitlementReader(new TenantEntitlementSnapshot(
            tenantId,
            subscriptionId,
            CommercialTier.Select,
            SubscriptionStatus.Active,
            StartedAt: T0,
            TrialEndsAt: null,
            IsReadOnly: false,
            ProductFamilies: [ProductFamily.Blueprint, ProductFamily.Capture, ProductFamily.Orbit],
            Scoping: new SubscriptionScoping(
                StudyPhase: "Phase I",
                StudyDurationMonths: 12,
                Countries: ["us", "NL"],
                SiteCount: 5,
                ParticipantCount: 50,
                ActiveStudyCount: 2,
                BillingConfirmation: "qtk1.scoped-test")));

        var unitOfWork = new AdmittingEffectivityUnitOfWorkFactory();
        var serviceCollection = new ServiceCollection()
            .AddSingleton<IClock>(clock)
            .AddSingleton<ICurrentActor>(new FixedActor(Actor.Person("01960000-0000-7000-8000-000000000099")))
            .AddSingleton<IAuthorizer>(new PermitAllAuthorizer())
            .AddSingleton<ITenantEntitlementReader>(scopedReader)
            .AddSingleton<IKernelUnitOfWorkFactory>(unitOfWork)
            .AddKernelCommandPipeline();
        serviceCollection.RemoveAll<ICommandHandler<DeclareEffectivity, EffectivityState>>();
        serviceCollection.AddSingleton<ICommandHandler<DeclareEffectivity, EffectivityState>, StubDeclareEffectivityHandler>();
        await using var services = serviceCollection.BuildServiceProvider();

        var sender = services.GetRequiredService<IKernelCommandSender>();

        // 1. Out-of-scope country ("DE" not in ["us", "NL"]) is refused with 403 K.Commercial.ScopingCapExceeded.
        var uncontractedCountry = await sender.SendAsync(
            new DeclareEffectivity(
                tenantId,
                EffectivityId.New(),
                protocolVersionId,
                EffectivityScope.InCountry("DE"),
                T0.AddDays(14),
                "idem-effectivity-de",
                "Attempt country effectivity outside contracted countries"),
            cancellationToken: ct);

        uncontractedCountry.IsSuccess.Should().BeFalse();
        uncontractedCountry.Error!.Code.Should().Be(CommercialErrors.ScopingCapExceeded.Code);
        uncontractedCountry.Error.HttpStatus.Should().Be(403);
        uncontractedCountry.Error.Message.Should().Contain("DE").And.Contain("us, NL");
        unitOfWork.CommittedCount.Should().Be(0);
        unitOfWork.Refusals.Should().ContainSingle(r => r.Code == CommercialErrors.ScopingCapExceeded.Code);

        // 2. Contracted country ("US") beyond 12-month study duration horizon is also refused with 403 K.Commercial.ScopingCapExceeded.
        var beyondHorizon = await sender.SendAsync(
            new DeclareEffectivity(
                tenantId,
                EffectivityId.New(),
                protocolVersionId,
                EffectivityScope.InCountry("US"),
                T0.AddDays(400),
                "idem-effectivity-us-horizon",
                "Attempt country effectivity beyond contracted duration"),
            cancellationToken: ct);

        beyondHorizon.IsSuccess.Should().BeFalse();
        beyondHorizon.Error!.Code.Should().Be(CommercialErrors.ScopingCapExceeded.Code);
        beyondHorizon.Error.HttpStatus.Should().Be(403);
        unitOfWork.CommittedCount.Should().Be(0);

        // 3. Contracted country ("US" matched case-insensitively against "us") and Study-wide scope within 12 months both succeed.
        var allowedCountry = await sender.SendAsync(
            new DeclareEffectivity(
                tenantId,
                EffectivityId.New(),
                protocolVersionId,
                EffectivityScope.InCountry("US"),
                T0.AddDays(30),
                "idem-effectivity-us-ok",
                "Declare US country effectivity within contracted scope"),
            cancellationToken: ct);
        allowedCountry.IsSuccess.Should().BeTrue(allowedCountry.Error?.Message);

        var allowedStudyWide = await sender.SendAsync(
            new DeclareEffectivity(
                tenantId,
                EffectivityId.New(),
                protocolVersionId,
                EffectivityScope.Study(),
                T0.AddDays(30),
                "idem-effectivity-study-ok",
                "Declare study-wide effectivity within contracted scope"),
            cancellationToken: ct);
        allowedStudyWide.IsSuccess.Should().BeTrue(allowedStudyWide.Error?.Message);
        unitOfWork.CommittedCount.Should().Be(2);
    }

    private sealed class StubDeclareEffectivityHandler : ICommandHandler<DeclareEffectivity, EffectivityState>
    {
        public Task<CommandResult<EffectivityState>> HandleAsync(
            DeclareEffectivity command,
            ICommandContext context,
            CancellationToken cancellationToken) =>
            Task.FromResult(CommandResult<EffectivityState>.Success(
                new EffectivityState(
                    command.EffectivityId,
                    command.ProtocolVersionId,
                    command.Scope,
                    EffectivityStatus.Pending,
                    command.DeclaredAt,
                    [])));
    }

    private sealed class AdmittingEffectivityUnitOfWorkFactory
        : IKernelUnitOfWorkFactory, IKernelCommandTransaction, IKernelUnitOfWork
    {
        public int CommittedCount { get; private set; }

        public List<KernelError> Refusals { get; } = [];

        public IKernelUnitOfWork Work => this;

        public IKernelCommandTransaction Begin(CommandExecution execution) => this;

        public Task<IdempotentOutcome?> FindPriorOutcomeAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IdempotentOutcome?>(null);

        public void RecordPermit(AuthorizationDecision permit)
        {
        }

        public void RecordProposalExecution(NodeRef proposal)
        {
        }

        public Task<CommitOutcome> CommitAsync(string resultJson, CancellationToken cancellationToken)
        {
            CommittedCount++;
            return Task.FromResult(CommitOutcome.Committed);
        }

        public Task RecordDenialAsync(AuthorizationDecision denial, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task RecordRefusalAsync(KernelError refusal, CancellationToken cancellationToken)
        {
            Refusals.Add(refusal);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<TAggregate?> FindAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult<TAggregate?>(null);

        public Task<bool> ExistsAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult(false);

        public Task<TAggregate?> ReadAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult<TAggregate?>(null);

        public Task<IReadOnlyList<TAggregate>> ReadAllAsync<TAggregate>(
            Expression<Func<TAggregate, bool>> filter,
            CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult<IReadOnlyList<TAggregate>>([]);

        public Task LockAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.CompletedTask;

        public Task LockCollectionAsync(CollectionInstanceId instance, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task ShareScopesAsync(IReadOnlyList<NodeRef> scopes, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task LockScopeAsync(NodeRef scope, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public void Add(AggregateRootBase aggregate)
        {
        }

        public void Raise(object domainEvent, DateTimeOffset? occurredValid = null)
        {
        }

        public void LinkInput(NodeRef input, LineageEdgeKind kind, DateTimeOffset? validFrom = null, NodeRef? target = null)
        {
        }

        public void IncludePart(NodeRef part, bool newVersion)
        {
        }

        public void LinkPart(NodeRef from, NodeRef to, LineageEdgeKind kind)
        {
        }
    }

    private static async Task RunDemoSeedAsync(RecordingDemoSeedSender sender, CancellationToken ct)
    {
        await using var demoProvider = new ServiceCollection()
            .AddSingleton<IClock>(new FakeClock(T0))
            .AddSingleton<IProtocolVersionReader>(new ApprovedProtocolReader())
            .AddSingleton<IStandardsRegistry>(new ApprovedStandardsRegistry())
            .AddScoped<ServiceActorScope>()
            .AddScoped<IKernelCommandSender>(_ => sender)
            .BuildServiceProvider();

        await Cadence.Kernel.Host.DevelopmentDemoData.SeedAsync(
            TenantId.New(),
            demoProvider.GetRequiredService<IServiceScopeFactory>(),
            ct);
    }

    private sealed class EmptyTenantDirectory : ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<TenantId?>(null);
    }

    private sealed class FixedTenantDirectory(TenantId tenantId) : ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<TenantId?>(tenantId);
    }

    private sealed class EmptyStudyDirectory : IStudyDirectory
    {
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

        public Task<SiteDirectoryEntry?> FindSiteByCodeAsync(
            TenantId tenant,
            string siteCode,
            OrganizationId? institutionId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<StudySiteDirectoryEntry>> ListStudySitesAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>([]);

        public Task<StudySiteDirectoryEntry?> FindStudySiteAsync(TenantId tenant, StudySiteId studySiteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);

        public Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(
            TenantId tenant,
            StudyId studyId,
            SiteId siteId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);
    }

    private sealed class NoForeignBindingProbe : ISubjectTenantBindingProbe
    {
        public Task<bool> HasForeignBindingAsync(
            string subjectId,
            PersonId derivedPersonId,
            TenantId excludedTenantId,
            CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class NoOpKeycloakClient : IKeycloakOnboardingClient
    {
        public Task AssignTrialWorkspaceAsync(
            string subjectId,
            string tenantCode,
            IReadOnlyList<string> realmRoles,
            IReadOnlyList<string> siteCodes,
            IReadOnlyList<string> studyCodes,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task GrantStudyScopeAsync(
            Actor caller,
            TenantId tenantId,
            string? tenantCode,
            string studyCode,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingBootstrapSender(IReadOnlyCollection<string>? conflictRoleCodes = null) : IKernelCommandSender
    {
        private readonly HashSet<string> _conflicts = new(conflictRoleCodes ?? [], StringComparer.Ordinal);

        public List<ICommand> Commands { get; } = [];

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            if (command is DefineRole role && _conflicts.Contains(role.Code))
            {
                return Task.FromResult(CommandResult<TResult>.Failure(KernelErrors.IdempotencyConflict));
            }

            object outcome = command switch
            {
                ProvisionTenant pt => pt.TenantId,
                DefineRole dr => new RoleState(dr.RoleId, dr.Code, dr.Name, dr.Capabilities),
                IssueGrant ig => new GrantState(ig.GrantId, ig.Grantee, ig.Capability, ig.RoleId, ig.Scope, null, ig.WithGrantOption, ig.ValidFrom, ig.ValidTo, false),
                RegisterOrganization ro => ro.OrganizationId,
                RegisterSite rs => rs.SiteId,
                RegisterPerson rp => rp.PersonId,
                RegisterTenantMembership rtm => rtm.TenantMembershipId,
                ProvisionSubscription ps => ps.SubscriptionId,
                GrantProductEntitlement gpe => gpe.ProductEntitlementId,
                DefineWorkQueue dwq => new WorkQueueDefinitionState(dwq.WorkQueueDefinitionId, dwq.Code, 1, dwq.Title, dwq.Capability, dwq.VerbClass, dwq.Source),
                DefineQualificationRequirement dqr => new QualificationRequirementState(dqr.RequirementId, dqr.Capability, dqr.QualificationCode, dqr.ProtocolVersionId, dqr.Scope, dqr.ValidFrom, dqr.ValidTo, false),
                RegisterArtifact ra => new ArtifactState(ra.ArtifactId, ra.Kind, ra.StudyId, ra.Title, ra.ArtifactVersionId, 1, ra.Content.ContentHash),
                RecordQualification rq => new QualificationState(rq.QualificationId, rq.Holder, rq.Kind, rq.Code, rq.ProtocolVersionId, rq.Evidence, rq.ValidFrom, rq.ValidTo, false),
                _ => throw new NotSupportedException($"Unexpected onboarding command {command.GetType().Name}."),
            };
            return Task.FromResult(CommandResult<TResult>.Success((TResult)outcome));
        }
    }

    private sealed class RecordingDemoSeedSender(IReadOnlyCollection<string> conflictRoleCodes) : IKernelCommandSender
    {
        private readonly HashSet<string> _conflicts = new(conflictRoleCodes, StringComparer.Ordinal);

        public List<ICommand> Commands { get; } = [];

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            if (command is DefineRole role && _conflicts.Contains(role.Code))
            {
                return Task.FromResult(CommandResult<TResult>.Failure(KernelErrors.IdempotencyConflict));
            }

            object outcome = command switch
            {
                DefineRole dr => new RoleState(dr.RoleId, dr.Code, dr.Name, dr.Capabilities),
                IssueGrant ig => new GrantState(ig.GrantId, ig.Grantee, ig.Capability, ig.RoleId, ig.Scope, null, ig.WithGrantOption, ig.ValidFrom, ig.ValidTo, false),
                RegisterOrganization ro => ro.OrganizationId,
                RegisterStudy rst => rst.StudyId,
                RegisterSite rs => rs.SiteId,
                LinkSiteToStudy lss => lss.StudySiteId,
                RegisterPerson rp => rp.PersonId,
                RegisterTenantMembership rtm => rtm.TenantMembershipId,
                ProvisionSubscription ps => ps.SubscriptionId,
                DefineConcept dc => new ConceptRef(dc.ConceptId, 1),
                CreateProtocolDraft cpd => new ProtocolVersionState(cpd.ProtocolVersionId, cpd.StudyId, 1, ProtocolVersionStatus.Draft, null),
                SubmitProtocolVersionForReview spv => new ProtocolVersionState(spv.ProtocolVersionId, default, 1, ProtocolVersionStatus.InReview, "sha256:0000000000000000000000000000000000000000000000000000000000000000"),
                RegisterArtifact ra => new ArtifactState(ra.ArtifactId, ra.Kind, ra.StudyId, ra.Title, ra.ArtifactVersionId, 1, ra.Content.ContentHash),
                DeclareEffectivity de => new EffectivityState(de.EffectivityId, de.ProtocolVersionId, de.Scope, EffectivityStatus.Pending, de.DeclaredAt, []),
                ChangeEffectivityStatus ces => new EffectivityState(ces.EffectivityId, default, EffectivityScope.Study(), ces.To, ces.EffectiveAt, ces.Evidence),
                ActivateStudySite ass => new StudySiteState(ass.StudySiteId, "Active", []),
                DraftLibraryItem dli => new LibraryItemVersion(dli.LibraryItemId, dli.Kind, dli.Key, 1, "sha256:1111111111111111111111111111111111111111111111111111111111111111"),
                DeclareStudyStandards dss => dss.ProfileId,
                DefineWorkQueue dwq => new WorkQueueDefinitionState(dwq.WorkQueueDefinitionId, dwq.Code, 1, dwq.Title, dwq.Capability, dwq.VerbClass, dwq.Source),
                RegisterParticipant part => part.ParticipantId,
                ScreenParticipant sp => new EnrollmentState(sp.EnrollmentId, sp.ParticipantId, default, sp.StudySiteId, sp.SubjectCode, EnrollmentStatus.Screening, sp.ScreenedAt, null, "sha256:2222222222222222222222222222222222222222222222222222222222222222"),
                DefineQualificationRequirement dqr => new QualificationRequirementState(dqr.RequirementId, dqr.Capability, dqr.QualificationCode, dqr.ProtocolVersionId, dqr.Scope, dqr.ValidFrom, dqr.ValidTo, false),
                RecordQualification rq => new QualificationState(rq.QualificationId, rq.Holder, rq.Kind, rq.Code, rq.ProtocolVersionId, rq.Evidence, rq.ValidFrom, rq.ValidTo, false),
                _ => throw new NotSupportedException($"Unexpected demo seed command {command.GetType().Name}."),
            };
            return Task.FromResult(CommandResult<TResult>.Success((TResult)outcome));
        }
    }

    private sealed class ApprovedProtocolReader : IProtocolVersionReader
    {
        public Task<IReadOnlyList<ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProtocolVersionSummary>>([]);

        public Task<ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<ProtocolVersionSummary?>(new ProtocolVersionSummary(
                version, default, 1, null, ProtocolVersionStatus.Approved, "sha256:00", null, AttestationId.New(), null));

        public Task<SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<SoaMatrix?>(null);
    }

    private sealed class ApprovedStandardsRegistry : IStandardsRegistry
    {
        public Task<IReadOnlyList<StandardVersionSummary>> ListStandardVersionsAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StandardVersionSummary>>([]);

        public Task<StandardVersionSummary?> FindStandardVersionAsync(TenantId tenant, StandardVersionId id, CancellationToken cancellationToken) =>
            Task.FromResult<StandardVersionSummary?>(ApprovedStandard(id));

        public Task<StandardVersionSummary?> FindStandardVersionAsync(TenantId tenant, string standardCode, string version, CancellationToken cancellationToken) =>
            Task.FromResult<StandardVersionSummary?>(ApprovedStandard(StandardVersionId.New()));

        public Task<StandardPackage?> GetStandardPackageAsync(TenantId tenant, StandardVersionId id, CancellationToken cancellationToken) =>
            Task.FromResult<StandardPackage?>(null);

        public Task<LibraryItemView?> FindLibraryItemAsync(TenantId tenant, LibraryItemId id, CancellationToken cancellationToken) =>
            Task.FromResult<LibraryItemView?>(new LibraryItemView(
                id, LibraryItemKind.RulePack, "cadence-101-edit-checks", 1, "Checks", JsonDocument.Parse("{}").RootElement,
                "sha256:11", GovernanceStatus.Approved, [], AttestationId.New(), null));

        public Task<IReadOnlyList<LibraryItemView>> ListLibraryItemVersionsAsync(TenantId tenant, LibraryItemKind kind, string key, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LibraryItemView>>([]);

        public Task<StudyStandardsProfileView?> FindStudyStandardsAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<StudyStandardsProfileView?>(null);

        private static StandardVersionSummary ApprovedStandard(StandardVersionId id) =>
            new(id, "CDASHIG", "2.3", "CDASHIG v2.3", "CDISC", null, null, "sha256:33", GovernanceStatus.Approved, AttestationId.New(), null, []);
    }

    private sealed class FixedActor(Actor actor) : ICurrentActor
    {
        public Actor? Actor { get; } = actor;
    }

    private sealed class PermitAllAuthorizer : IAuthorizer
    {
        public ValueTask<AuthorizationDecision> AuthorizeAsync(Actor actor, ICommand command, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit());
    }

    private static IReadOnlyList<ProductFamily> EnabledProductFamilies(Subscription subscription) =>
        subscription.Entitlements
            .Where(e => e.IsCurrent && e.IsEnabled && e.Period.Valid.End is null)
            .Select(e => e.Family)
            .Distinct()
            .OrderBy(f => (int)f)
            .ToArray();

    private sealed class InMemorySubscriptionUnitOfWork(Subscription subscription)
        : ITenantEntitlementReader, IKernelUnitOfWorkFactory, IKernelCommandTransaction, IKernelUnitOfWork
    {
        public IKernelUnitOfWork Work => this;

        public Task<TenantEntitlementSnapshot> GetEntitlementsAsync(
            TenantId tenantId,
            DateTimeOffset asOf,
            CancellationToken cancellationToken,
            DateTimeOffset? knownAt = null) =>
            Task.FromResult(new TenantEntitlementSnapshot(
                subscription.TenantId,
                subscription.Id,
                subscription.Tier,
                subscription.EffectiveStatusAt(asOf),
                subscription.StartedAt,
                subscription.TrialEndsAt,
                subscription.IsExpiredAt(asOf),
                EnabledProductFamilies(subscription),
                subscription.GetScoping()));

        public IKernelCommandTransaction Begin(CommandExecution execution) => this;

        public Task<IdempotentOutcome?> FindPriorOutcomeAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IdempotentOutcome?>(null);

        public void RecordPermit(AuthorizationDecision permit)
        {
        }

        public void RecordProposalExecution(NodeRef proposal)
        {
        }

        public Task<CommitOutcome> CommitAsync(string resultJson, CancellationToken cancellationToken) =>
            Task.FromResult(CommitOutcome.Committed);

        public Task RecordDenialAsync(AuthorizationDecision denial, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task RecordRefusalAsync(KernelError refusal, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<TAggregate?> FindAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult(typeof(TAggregate) == typeof(Subscription) && Equals(id, subscription.Id)
                ? (TAggregate)(object)subscription
                : null);

        public Task<bool> ExistsAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult(typeof(TAggregate) == typeof(Subscription) && Equals(id, subscription.Id));

        public Task<TAggregate?> ReadAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            FindAsync<TAggregate>(id, cancellationToken);

        public Task<IReadOnlyList<TAggregate>> ReadAllAsync<TAggregate>(
            Expression<Func<TAggregate, bool>> filter,
            CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult<IReadOnlyList<TAggregate>>([]);

        public Task LockAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.CompletedTask;

        public Task LockCollectionAsync(CollectionInstanceId instance, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task ShareScopesAsync(IReadOnlyList<NodeRef> scopes, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task LockScopeAsync(NodeRef scope, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public void Add(AggregateRootBase aggregate)
        {
        }

        public void Raise(object domainEvent, DateTimeOffset? occurredValid = null)
        {
        }

        public void LinkInput(NodeRef input, LineageEdgeKind kind, DateTimeOffset? validFrom = null, NodeRef? target = null)
        {
        }

        public void IncludePart(NodeRef part, bool newVersion)
        {
        }

        public void LinkPart(NodeRef from, NodeRef to, LineageEdgeKind kind)
        {
        }
    }

    private sealed class StubEntitlementReader(TenantEntitlementSnapshot snapshot) : ITenantEntitlementReader
    {
        public Task<TenantEntitlementSnapshot> GetEntitlementsAsync(
            TenantId tenantId,
            DateTimeOffset asOf,
            CancellationToken cancellationToken,
            DateTimeOffset? knownAt = null) =>
            Task.FromResult(snapshot);
    }

    private sealed class RecordingNoOpUnitOfWorkFactory : IKernelUnitOfWorkFactory, IKernelCommandTransaction
    {
        public int CommittedCount { get; private set; }

        public List<KernelError> Refusals { get; } = [];

        public IKernelUnitOfWork Work => throw new InvalidOperationException("Handler should not run on expired subscription refusal.");

        public IKernelCommandTransaction Begin(CommandExecution execution) => this;

        public Task<IdempotentOutcome?> FindPriorOutcomeAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IdempotentOutcome?>(null);

        public void RecordPermit(AuthorizationDecision permit)
        {
        }

        public void RecordProposalExecution(NodeRef proposal)
        {
        }

        public Task<CommitOutcome> CommitAsync(string resultJson, CancellationToken cancellationToken)
        {
            CommittedCount++;
            return Task.FromResult(CommitOutcome.Committed);
        }

        public Task RecordDenialAsync(AuthorizationDecision denial, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task RecordRefusalAsync(KernelError refusal, CancellationToken cancellationToken)
        {
            Refusals.Add(refusal);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class EmptyAuthorityStore : IAuthorityStore
    {
        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>([]);

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult<Grant?>(null);

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(ScopePath.TenantWide);

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);
    }

    private sealed class SingleStudyAuthorityStore(OrganizationId sponsorId, StudyId studyId) : IAuthorityStore
    {
        private readonly NodeRef _studyRef = NodeRef.For(studyId);

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>([]);

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult<Grant?>(null);

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(resource == _studyRef ? new ScopePath(sponsorId, studyId) : ScopePath.TenantWide);

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);
    }

    private sealed class FakeKeycloakAdminHandler(string subjectId) : HttpMessageHandler
    {
        public bool TokenRequested { get; private set; }

        public bool ProfileEndpointCalled { get; private set; }

        public JsonObject? UpdatedUserJson { get; private set; }

        public List<string> AssignedRoleNames { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;

            if (request.Method == HttpMethod.Post && path == "/realms/master/protocol/openid-connect/token")
            {
                TokenRequested = true;
                return JsonResponse("""{"access_token":"kc-admin-token"}""");
            }

            request.Headers.Authorization?.Scheme.Should().Be("Bearer");
            request.Headers.Authorization?.Parameter.Should().Be("kc-admin-token");

            if (path == "/admin/realms/cadence/users/profile")
            {
                ProfileEndpointCalled = true;
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }

            if (request.Method == HttpMethod.Get && path == $"/admin/realms/cadence/users/{subjectId}")
            {
                return JsonResponse($$"""
                    {
                      "id": "{{subjectId}}",
                      "username": "founder@meridian.example",
                      "email": "founder@meridian.example",
                      "firstName": "Elena",
                      "lastName": "Rostova",
                      "enabled": true
                    }
                    """);
            }

            if (request.Method == HttpMethod.Put && path == $"/admin/realms/cadence/users/{subjectId}")
            {
                UpdatedUserJson = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (request.Method == HttpMethod.Get && path.StartsWith("/admin/realms/cadence/roles/", StringComparison.Ordinal))
            {
                string roleName = Uri.UnescapeDataString(path["/admin/realms/cadence/roles/".Length..]);
                return JsonResponse($$"""{"id":"role-{{roleName}}","name":"{{roleName}}"}""");
            }

            if (request.Method == HttpMethod.Post && path == $"/admin/realms/cadence/users/{subjectId}/role-mappings/realm")
            {
                var arr = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsArray();
                foreach (var item in arr)
                {
                    AssignedRoleNames.Add(item!["name"]!.GetValue<string>());
                }

                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage JsonResponse(string json) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
    }
}
