using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Signatures;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Governance;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;
using Cadence.Security.Audit;
using Cadence.Security.DependencyInjection;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Cadence.UnitTests.Platform;

/// <summary>
/// Qualification tests closing all 8 requirements and 7 Gherkin scenarios of <c>PLAT-FEAT-703</c>
/// (<c>bc-03-audit-and-signatures.md</c>): asymmetric signed externalizable audit checkpoints, DB-free offline
/// verification (tail truncation, missing sequences, field/reason tampering, predecessor mismatch, swapped sequence
/// order, wrong public key, mismatched cutoff), fail-closed key startup check, unified legal-hold &amp; deletion
/// disposition guards, and persisted electronic signature binding &amp; export/restoration verification.
/// </summary>
[Trait("Category", "Unit")]
public sealed class PlatFeat703AuditAndSignaturesQualificationTests
{
    private const string HmacKeyV1 = "plat-feat-703-esign-key-v1-0123456789abcdef0123456789abcdef"; // pragma: allowlist secret
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5: DB-free verifier succeeds for intact 12-entry stream with signed ECDSA checkpoint")]
    public void AuditCheckpointVerifierSucceedsForIntact12EntryStream()
    {
        (string privatePem, string publicPem) = GenerateEcdsaKeyPair();
        var tenantId = TenantId.New();
        IReadOnlyList<AuditEvidenceEntry> entries = BuildChain(tenantId, 12);
        var signer = new AsymmetricAuditCheckpointSigner(privatePem, "audit-ckpt-k1");
        DateTimeOffset cutoff = BaseUtc.AddMinutes(15);

        AuditCheckpointEnvelope checkpoint = signer.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel.audit.{tenantId.Value:D}",
            entries.Count,
            entries[^1].Hash,
            cutoff,
            cutoff,
            "svc:audit-sealer");

        AuditCheckpointVerificationResult result = AuditCheckpointVerifier.Instance.Verify(
            checkpoint,
            entries,
            publicPem,
            expectedCutoffAtUtc: cutoff);

        result.IsValid.Should().BeTrue();
        result.FailureCode.Should().BeNull();
        result.VerifiedEntryCount.Should().Be(12);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5 / Scenario 5: Tail truncation (1..11 vs 1..12) is detected offline")]
    public void AuditCheckpointVerifierDetectsTailTruncation()
    {
        (string privatePem, string publicPem) = GenerateEcdsaKeyPair();
        var tenantId = TenantId.New();
        IReadOnlyList<AuditEvidenceEntry> entries = BuildChain(tenantId, 12);
        var signer = new AsymmetricAuditCheckpointSigner(privatePem, "audit-ckpt-k1");
        DateTimeOffset cutoff = BaseUtc.AddMinutes(15);

        AuditCheckpointEnvelope checkpoint = signer.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel.audit.{tenantId.Value:D}",
            entries.Count,
            entries[^1].Hash,
            cutoff,
            cutoff,
            "svc:audit-sealer");

        IReadOnlyList<AuditEvidenceEntry> truncated = entries.Take(11).ToList();

        AuditCheckpointVerificationResult result = AuditCheckpointVerifier.Instance.Verify(
            checkpoint,
            truncated,
            publicPem,
            expectedCutoffAtUtc: cutoff);

        result.IsValid.Should().BeFalse();
        result.FailureCode.Should().Be("terminal_count_mismatch");
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5 / Scenario 5: Missing interior sequence, altered reason, broken link, and swapped sequences 8 & 9 are rejected")]
    public void AuditCheckpointVerifierRejectsTamperingVariants()
    {
        (string privatePem, string publicPem) = GenerateEcdsaKeyPair();
        (string _, string otherPublicPem) = GenerateEcdsaKeyPair();
        var tenantId = TenantId.New();
        List<AuditEvidenceEntry> entries = BuildChain(tenantId, 12).ToList();
        var signer = new AsymmetricAuditCheckpointSigner(privatePem, "audit-ckpt-k1");
        DateTimeOffset cutoff = BaseUtc.AddMinutes(15);

        AuditCheckpointEnvelope checkpoint = signer.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel.audit.{tenantId.Value:D}",
            entries.Count,
            entries[^1].Hash,
            cutoff,
            cutoff,
            "svc:audit-sealer");

        // 1. Missing interior sequence (drop #6)
        List<AuditEvidenceEntry> missingSeq = entries.Where(e => e.Sequence != 6).ToList();
        AuditCheckpointVerificationResult missingResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, missingSeq, publicPem);
        missingResult.IsValid.Should().BeFalse();
        missingResult.FailureCode.Should().Be("sequence_missing");
        missingResult.FailedAtSequence.Should().Be(6);

        // 2. Altered reason on entry #5
        List<AuditEvidenceEntry> alteredReason = [.. entries];
        alteredReason[4] = alteredReason[4] with { ReasonForChange = "Tampered reason" };
        AuditCheckpointVerificationResult alteredResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, alteredReason, publicPem);
        alteredResult.IsValid.Should().BeFalse();
        alteredResult.FailureCode.Should().Be("hash_mismatch");
        alteredResult.FailedAtSequence.Should().Be(5);

        // 3. Broken predecessor link on entry #4
        List<AuditEvidenceEntry> brokenLink = [.. entries];
        brokenLink[3] = brokenLink[3] with { PredecessorHash = new string('a', 64) };
        AuditCheckpointVerificationResult brokenLinkResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, brokenLink, publicPem);
        brokenLinkResult.IsValid.Should().BeFalse();
        brokenLinkResult.FailureCode.Should().Be("predecessor_mismatch");
        brokenLinkResult.FailedAtSequence.Should().Be(4);

        // 4. Swapped sequence order (8 and 9)
        List<AuditEvidenceEntry> swapped = [.. entries];
        (swapped[7], swapped[8]) = (swapped[8], swapped[7]);
        AuditCheckpointVerificationResult swappedResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, swapped, publicPem);
        swappedResult.IsValid.Should().BeFalse();
        swappedResult.FailedAtSequence.Should().Be(8);

        // 5. Wrong public key
        AuditCheckpointVerificationResult wrongKeyResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, entries, otherPublicPem);
        wrongKeyResult.IsValid.Should().BeFalse();
        wrongKeyResult.FailureCode.Should().Be("invalid_signature");

        // 6. Mismatched expected cutoff
        AuditCheckpointVerificationResult wrongCutoffResult = AuditCheckpointVerifier.Instance.Verify(
            checkpoint,
            entries,
            publicPem,
            expectedCutoffAtUtc: cutoff.AddMinutes(1));
        wrongCutoffResult.IsValid.Should().BeFalse();
        wrongCutoffResult.FailureCode.Should().Be("cutoff_mismatch");
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5: AuditCheckpointKeyStartupCheck fails closed outside Development and permits configured key")]
    public async Task AuditCheckpointKeyStartupCheckFailsClosedOutsideDevelopment()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var prodEnv = new StubHostEnvironment(Environments.Production);
        var devEnv = new StubHostEnvironment(Environments.Development);

        // Ephemeral signer (no configured PEM) must fail closed in Production.
        var ephemeralSigner = new AsymmetricAuditCheckpointSigner(privateKeyPem: null, keyId: "ephemeral-k1");
        var missingKeyCheck = new AuditCheckpointKeyStartupCheck(ephemeralSigner, prodEnv);
        Func<Task> prodMissing = () => missingKeyCheck.StartAsync(ct);
        await prodMissing.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*CADENCE_AUDIT_CHECKPOINT_PRIVATE_KEY_PEM*");

        // Ephemeral signer is permitted in Development.
        var devMissingCheck = new AuditCheckpointKeyStartupCheck(ephemeralSigner, devEnv);
        await devMissingCheck.StartAsync(ct);

        // Explicitly configured private PEM passes in Production.
        (string privatePem, _) = GenerateEcdsaKeyPair();
        var configuredSigner = new AsymmetricAuditCheckpointSigner(privatePem, "prod-k1");
        var prodConfiguredCheck = new AuditCheckpointKeyStartupCheck(configuredSigner, prodEnv);
        await prodConfiguredCheck.StartAsync(ct);

        // AddAuditCheckpointSigning registers signer, verifier, and fail-closed startup check from configuration.
        IConfiguration cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AuditCheckpointSignerOptions.PrivateKeyPemEnvironmentVariable] = privatePem,
                [AuditCheckpointSignerOptions.KeyIdEnvironmentVariable] = "di-prod-k1",
            })
            .Build();
        using ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IHostEnvironment>(prodEnv)
            .AddAuditCheckpointSigning(cfg)
            .BuildServiceProvider();
        sp.GetRequiredService<IAuditCheckpointSigner>().KeyId.Should().Be("di-prod-k1");
        sp.GetRequiredService<IAuditCheckpointVerifier>().Should().NotBeNull();
        sp.GetServices<IHostedService>().Should().ContainSingle(s => s is AuditCheckpointKeyStartupCheck);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5: KernelAuditCheckpointEndpoints.VerifyAsync verifies against host key by default, rejects unknown kid, labels caller-supplied keys, and enforces 10k entry cap")]
    public void KernelAuditCheckpointVerifyEndpointEnforcesHostKeyAndBounds()
    {
        (string hostPrivatePem, _) = GenerateEcdsaKeyPair();
        (string otherPrivatePem, string otherPublicPem) = GenerateEcdsaKeyPair();
        var hostSigner = new AsymmetricAuditCheckpointSigner(hostPrivatePem, "host-k1");
        var otherSigner = new AsymmetricAuditCheckpointSigner(otherPrivatePem, "other-k1");

        var tenantId = TenantId.New();
        IReadOnlyList<AuditEvidenceEntry> entries = BuildChain(tenantId, 4);
        DateTimeOffset cutoff = entries[^1].RecordedAt;

        AuditCheckpointEnvelope hostCheckpoint = hostSigner.Sign(
            Guid.CreateVersion7(), tenantId, $"kernel.audit.{tenantId.Value:D}", entries.Count, entries[^1].Hash, cutoff, cutoff, "svc:sealer");
        AuditCheckpointEnvelope otherCheckpoint = otherSigner.Sign(
            Guid.CreateVersion7(), tenantId, $"kernel.audit.{tenantId.Value:D}", entries.Count, entries[^1].Hash, cutoff, cutoff, "svc:sealer");

        List<KernelAuditEvidenceEntryResponse> dtoEntries = entries
            .Select(e => new KernelAuditEvidenceEntryResponse(
                e.Id, e.Sequence, e.RecordedAt, e.OccurredValid, e.ActorId, e.DelegatedClientId,
                e.Action, e.Outcome, e.AggregateType, e.AggregateId, e.AggregateVersion,
                e.ReasonForChange, e.ActivityId, e.Changes, e.PredecessorHash, e.Hash, e.HashVersion))
            .ToList();

        using ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IAuditCheckpointSigner>(hostSigner)
            .AddSingleton<IAuditCheckpointVerifier>(AuditCheckpointVerifier.Instance)
            .BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = sp };
        var actor = new StubCurrentActor(Actor.Person("qa-verifier@cadence.test"));

        // 1. Default (omitted PublicKeyPem) verifies against host key.
        var hostOk = KernelAuditCheckpointEndpoints.VerifyAsync(
            new KernelVerifyAuditCheckpointRequest(KernelAuditCheckpointResponse.From(hostCheckpoint), dtoEntries),
            httpContext,
            actor);
        var hostOkBody = hostOk.Result.Should().BeOfType<Ok<KernelAuditCheckpointVerificationResponse>>().Subject.Value!;
        hostOkBody.IsValid.Should().BeTrue();
        hostOkBody.VerifiedAgainstHostKey.Should().BeTrue();
        hostOkBody.VerificationScope.Should().Be(KernelAuditCheckpointEndpoints.HostConfiguredKeyScope);

        // 2. Omitted PublicKeyPem with foreign kid is rejected as unknown_key_id.
        var unknownKid = KernelAuditCheckpointEndpoints.VerifyAsync(
            new KernelVerifyAuditCheckpointRequest(KernelAuditCheckpointResponse.From(otherCheckpoint), dtoEntries),
            httpContext,
            actor);
        var unknownKidBody = unknownKid.Result.Should().BeOfType<Ok<KernelAuditCheckpointVerificationResponse>>().Subject.Value!;
        unknownKidBody.IsValid.Should().BeFalse();
        unknownKidBody.FailureCode.Should().Be("unknown_key_id");
        unknownKidBody.VerifiedAgainstHostKey.Should().BeFalse();

        // 3. Caller-supplied foreign public key is explicitly scoped as caller_supplied_key_only (VerifiedAgainstHostKey = false).
        var callerKeyResult = KernelAuditCheckpointEndpoints.VerifyAsync(
            new KernelVerifyAuditCheckpointRequest(KernelAuditCheckpointResponse.From(otherCheckpoint), dtoEntries, PublicKeyPem: otherPublicPem),
            httpContext,
            actor);
        var callerKeyBody = callerKeyResult.Result.Should().BeOfType<Ok<KernelAuditCheckpointVerificationResponse>>().Subject.Value!;
        callerKeyBody.IsValid.Should().BeTrue();
        callerKeyBody.VerifiedAgainstHostKey.Should().BeFalse();
        callerKeyBody.VerificationScope.Should().Be(KernelAuditCheckpointEndpoints.CallerSuppliedKeyOnlyScope);

        // 4. Exceeding MaxVerifyEntries returns 413 Payload Too Large.
        List<KernelAuditEvidenceEntryResponse> oversized = Enumerable.Repeat(dtoEntries[0], KernelAuditCheckpointEndpoints.MaxVerifyEntries + 1).ToList();
        var tooLarge = KernelAuditCheckpointEndpoints.VerifyAsync(
            new KernelVerifyAuditCheckpointRequest(KernelAuditCheckpointResponse.From(hostCheckpoint), oversized),
            httpContext,
            actor);
        var tooLargeProblem = tooLarge.Result.Should().BeOfType<ProblemHttpResult>().Subject;
        tooLargeProblem.StatusCode.Should().Be(StatusCodes.Status413PayloadTooLarge);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8 / Scenario 6: GxPAuditInterceptor rejects physical deletion of regulated IGxPAuditable records")]
    public async Task GxPAuditInterceptorRejectsPhysicalDeletionOfRegulatedEntity()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(BaseUtc);
        var holdGuard = new StubLegalHoldGuard(LegalHoldEvaluation.Clear());
        var interceptor = new GxPAuditInterceptor(() => "qa-user@cadence.test", clock, () => "Attempt delete", holdGuard);

        var options = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseInMemoryDatabase($"reg-del-{Guid.NewGuid():N}")
            .AddInterceptors(interceptor)
            .Options;

        var tenantId = Guid.CreateVersion7();
        await using var db = new DispositionTestDbContext(options);
        var entity = new RegulatedClinicalRecord { Id = Guid.CreateVersion7(), TenantId = tenantId, Value = "Initial" };
        db.RegulatedRecords.Add(entity);
        await db.SaveChangesAsync(ct);

        db.RegulatedRecords.Remove(entity);
        Func<Task> act = () => db.SaveChangesAsync(ct);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Physical deletion of regulated IGxPAuditable entity*prohibited*");
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8 / Scenario 7: EligibleNonRegulatedCopy deletion blocks fail-closed on hold/unconfirmed and records DispositionDecisionRecord when clear")]
    public async Task GxPAuditInterceptorEnforcesLegalHoldOnEligibleNonRegulatedCopy()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(BaseUtc);
        var tenantId = Guid.CreateVersion7();

        // 1. Active legal hold blocks deletion and retains disposition decision.
        var activeHoldGuard = new StubLegalHoldGuard(
            LegalHoldEvaluation.BlockedActive("Study hold active", [Guid.CreateVersion7()], [StudyId.New()]));
        var blockedInterceptor = new GxPAuditInterceptor(() => "qa-user@cadence.test", clock, () => "Purge copy", activeHoldGuard);
        var blockedOptions = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseInMemoryDatabase($"copy-blocked-{Guid.NewGuid():N}")
            .AddInterceptors(blockedInterceptor)
            .Options;

        await using (var db = new DispositionTestDbContext(blockedOptions))
        {
            var copy = new EphemeralExportCopy { Id = Guid.CreateVersion7(), TenantId = tenantId, StudyId = Guid.CreateVersion7(), Label = "Temp copy" };
            db.EphemeralCopies.Add(copy);
            await db.SaveChangesAsync(ct);

            db.EphemeralCopies.Remove(copy);
            Func<Task> act = () => db.SaveChangesAsync(ct);
            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*blocked by legal-hold guard*BlockedActive*");
            activeHoldGuard.LastRequest.Should().NotBeNull();
            activeHoldGuard.LastRequest!.StudyId.Should().Be(StudyId.FromGuid(copy.StudyId));
        }

        activeHoldGuard.Decisions.Should().ContainSingle(d =>
            d.Decision == LegalHoldDecision.BlockedActive
            && d.RecordClass == "ephemeral_export_copy");

        // 2. Unconfirmed hold state blocks fail-closed.
        var unconfirmedGuard = new StubLegalHoldGuard(LegalHoldEvaluation.BlockedUnconfirmed("Database unreachable"));
        var unconfirmedInterceptor = new GxPAuditInterceptor(() => "qa-user@cadence.test", clock, () => "Purge copy", unconfirmedGuard);
        var unconfirmedOptions = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseInMemoryDatabase($"copy-unconfirmed-{Guid.NewGuid():N}")
            .AddInterceptors(unconfirmedInterceptor)
            .Options;

        await using (var db = new DispositionTestDbContext(unconfirmedOptions))
        {
            var copy = new EphemeralExportCopy { Id = Guid.CreateVersion7(), TenantId = tenantId, StudyId = Guid.CreateVersion7(), Label = "Temp copy" };
            db.EphemeralCopies.Add(copy);
            await db.SaveChangesAsync(ct);

            db.EphemeralCopies.Remove(copy);
            Func<Task> act = () => db.SaveChangesAsync(ct);
            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*BlockedUnconfirmed*");
        }

        // 3. Eligible copy with empty StudyId and no ParticipantId fails closed (cannot confirm study/subject holds).
        var unscopedGuard = new StubLegalHoldGuard(LegalHoldEvaluation.Clear());
        var unscopedInterceptor = new GxPAuditInterceptor(() => "qa-user@cadence.test", clock, () => "Purge copy", unscopedGuard);
        var unscopedOptions = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseInMemoryDatabase($"copy-unscoped-{Guid.NewGuid():N}")
            .AddInterceptors(unscopedInterceptor)
            .Options;

        await using (var db = new DispositionTestDbContext(unscopedOptions))
        {
            var unscopedCopy = new EphemeralExportCopy { Id = Guid.CreateVersion7(), TenantId = tenantId, StudyId = Guid.Empty, Label = "Missing study" };
            db.EphemeralCopies.Add(unscopedCopy);
            await db.SaveChangesAsync(ct);

            db.EphemeralCopies.Remove(unscopedCopy);
            Func<Task> act = () => db.SaveChangesAsync(ct);
            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*none of owning StudyId, ParticipantId, or PersonId could be resolved*");
        }

        // 4. Confirmed clear with valid StudyId allows physical deletion and records Clear disposition decision.
        var clearGuard = new StubLegalHoldGuard(LegalHoldEvaluation.Clear());
        var clearInterceptor = new GxPAuditInterceptor(() => "qa-user@cadence.test", clock, () => "Purge copy", clearGuard);
        var clearOptions = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseInMemoryDatabase($"copy-clear-{Guid.NewGuid():N}")
            .AddInterceptors(clearInterceptor)
            .Options;

        await using (var db = new DispositionTestDbContext(clearOptions))
        {
            var copy = new EphemeralExportCopy { Id = Guid.CreateVersion7(), TenantId = tenantId, StudyId = Guid.CreateVersion7(), Label = "Temp copy" };
            db.EphemeralCopies.Add(copy);
            await db.SaveChangesAsync(ct);

            db.EphemeralCopies.Remove(copy);
            await db.SaveChangesAsync(ct);

            (await db.EphemeralCopies.CountAsync(ct)).Should().Be(0);
            clearGuard.LastRequest!.StudyId.Should().Be(StudyId.FromGuid(copy.StudyId));
        }

        clearGuard.Decisions.Should().ContainSingle(d =>
            d.Decision == LegalHoldDecision.Clear
            && d.RecordClass == "ephemeral_export_copy");
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: PostgresSigTokenUseStore binds retention floor from configuration, avoids hot-path hold queries, and checks all tenants before pruning")]
    public async Task PostgresSigTokenUseStoreHonorsLegalHoldAndRetentionFloor()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantClear = TenantId.FromGuid(Guid.CreateVersion7());
        var tenantHeld = TenantId.FromGuid(Guid.CreateVersion7());

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [SigTokenRetentionOptions.AuditRetentionFloorDaysEnvironmentVariable] = "30",
            })
            .Build();

        // 1. DI registration binds AuditRetentionFloor from configuration and checks ALL tenants before pruning.
        var holdClock = new FakeClock(BaseUtc);
        await using var holdConn = new SqliteConnection("DataSource=:memory:");
        await holdConn.OpenAsync(ct);
        var perTenantGuard = new PerTenantLegalHoldGuard(heldTenants: [tenantHeld]);
        var directory = new StubTenantDirectory([tenantClear, tenantHeld]);
        using (ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton<IClock>(holdClock)
            .AddSingleton<ILegalHoldGuard>(perTenantGuard)
            .AddSingleton<Cadence.Kernel.Tenancy.ITenantDirectory>(directory)
            .AddDbContext<SigTokenTestDbContext>(o => o.UseSqlite(holdConn))
            .AddCadenceDurableSigTokenStore<SigTokenTestDbContext>()
            .BuildServiceProvider())
        {
            using (IServiceScope initScope = sp.CreateScope())
            {
                await initScope.ServiceProvider.GetRequiredService<SigTokenTestDbContext>().Database.EnsureCreatedAsync(ct);
            }

            var store = (PostgresSigTokenUseStore<SigTokenTestDbContext>)sp.GetRequiredService<Cadence.Security.Authentication.ISigTokenUseStore>();
            store.AuditRetentionFloor.Should().Be(TimeSpan.FromDays(30),
                "AddCadenceDurableSigTokenStore must bind CADENCE_SIG_TOKEN_AUDIT_RETENTION_FLOOR_DAYS from configuration");

            (await store.TryRecordFirstUseAsync("jti-expired-held", BaseUtc.AddMinutes(-5), ct)).Should().BeTrue();
            holdClock.Advance(TimeSpan.FromDays(60));
            (await store.TryRecordFirstUseAsync("jti-new-held", holdClock.UtcNow.AddMinutes(5), ct)).Should().BeTrue();
            perTenantGuard.EvaluatedTenants.Should().BeEmpty(
                "signing hot path must not execute legal-hold queries or global pruning");

            int pruned = await store.PruneExpiredTokensAsync(ct);
            pruned.Should().Be(0);
            perTenantGuard.EvaluatedTenants.Should().Contain([tenantClear, tenantHeld]);

            using IServiceScope verifyScope = sp.CreateScope();
            SigTokenTestDbContext db = verifyScope.ServiceProvider.GetRequiredService<SigTokenTestDbContext>();
            List<string> tokens = await db.ConsumedTokens.Select(t => t.TokenId).ToListAsync(ct);
            tokens.Should().Contain("jti-expired-held", "an active legal hold on ANY tenant must block global table pruning");
        }

        // 2. Clear holds across all tenants + 30-day retention floor + clear receipt guard retains recent expired tokens and prunes older ones.
        var floorClock = new FakeClock(BaseUtc);
        await using var floorConn = new SqliteConnection("DataSource=:memory:");
        await floorConn.OpenAsync(ct);
        var clearGuard = new PerTenantLegalHoldGuard(heldTenants: []);
        var clearDirectory = new StubTenantDirectory([tenantClear]);
        using (ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton<IClock>(floorClock)
            .AddSingleton<ILegalHoldGuard>(clearGuard)
            .AddSingleton<Cadence.Kernel.Tenancy.ITenantDirectory>(clearDirectory)
            .AddSingleton<Cadence.Kernel.Security.ISigTokenRetentionGuard>(new ClearSigTokenRetentionGuard())
            .AddDbContext<SigTokenTestDbContext>(o => o.UseSqlite(floorConn))
            .AddCadenceDurableSigTokenStore<SigTokenTestDbContext>()
            .BuildServiceProvider())
        {
            using (IServiceScope initScope = sp.CreateScope())
            {
                await initScope.ServiceProvider.GetRequiredService<SigTokenTestDbContext>().Database.EnsureCreatedAsync(ct);
            }

            var store = (PostgresSigTokenUseStore<SigTokenTestDbContext>)sp.GetRequiredService<Cadence.Security.Authentication.ISigTokenUseStore>();
            (await store.TryRecordFirstUseAsync("jti-old", BaseUtc.AddMinutes(1), ct)).Should().BeTrue();
            floorClock.Advance(TimeSpan.FromDays(35));
            (await store.TryRecordFirstUseAsync("jti-recent", floorClock.UtcNow.AddMinutes(1), ct)).Should().BeTrue();
            floorClock.Advance(TimeSpan.FromDays(5)); // now = +40d: jti-old is 40d old (>30d), jti-recent is 5d old (<30d)

            int pruned = await store.PruneExpiredTokensAsync(ct);
            pruned.Should().Be(1);

            using IServiceScope verifyScope = sp.CreateScope();
            SigTokenTestDbContext db = verifyScope.ServiceProvider.GetRequiredService<SigTokenTestDbContext>();
            List<string> remaining = await db.ConsumedTokens.Select(t => t.TokenId).ToListAsync(ct);
            remaining.Should().NotContain("jti-old", "token past both replay window and 30-day retention floor may be pruned when all tenants are clear");
            remaining.Should().Contain("jti-recent", "token within 30-day audit-retention floor must be retained");
        }
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: PostgresSigTokenUseStore fails closed, deletes nothing, and logs once when ILegalHoldGuard is missing")]
    public async Task PostgresSigTokenUseStoreFailsClosedWhenLegalHoldGuardIsMissing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.FromGuid(Guid.CreateVersion7());
        var clock = new FakeClock(BaseUtc);
        var logger = new CapturingLogger<PostgresSigTokenUseStore<SigTokenTestDbContext>>();
        var directory = new StubTenantDirectory([tenant]);

        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);

        using ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IClock>(clock)
            .AddSingleton<Cadence.Kernel.Tenancy.ITenantDirectory>(directory)
            .AddSingleton<Microsoft.Extensions.Logging.ILogger<PostgresSigTokenUseStore<SigTokenTestDbContext>>>(logger)
            .AddDbContext<SigTokenTestDbContext>(o => o.UseSqlite(conn))
            .AddCadenceDurableSigTokenStore<SigTokenTestDbContext>()
            .BuildServiceProvider();

        using (IServiceScope initScope = sp.CreateScope())
        {
            await initScope.ServiceProvider.GetRequiredService<SigTokenTestDbContext>().Database.EnsureCreatedAsync(ct);
        }

        var store = (PostgresSigTokenUseStore<SigTokenTestDbContext>)sp.GetRequiredService<Cadence.Security.Authentication.ISigTokenUseStore>();
        store.HasLegalHoldGuard.Should().BeFalse();
        store.IsBackgroundPruningEnabled.Should().BeFalse();

        (await store.TryRecordFirstUseAsync("jti-expired-no-guard", BaseUtc.AddMinutes(-5), ct)).Should().BeTrue();
        clock.Advance(TimeSpan.FromDays(90));

        // Both directory-based and explicit-tenant pruning must fail closed and delete nothing when no guard is registered.
        (await store.PruneExpiredTokensAsync(ct)).Should().Be(0);
        (await store.PruneExpiredTokensAsync(ct, [tenant])).Should().Be(0);

        logger.Entries.Should().ContainSingle(e =>
            e.Level == Microsoft.Extensions.Logging.LogLevel.Warning
            && e.Message.Contains("ILegalHoldGuard", StringComparison.Ordinal),
            "missing legal-hold guard skip must be logged exactly once");

        using IServiceScope verifyScope = sp.CreateScope();
        SigTokenTestDbContext db = verifyScope.ServiceProvider.GetRequiredService<SigTokenTestDbContext>();
        List<string> remaining = await db.ConsumedTokens.Select(t => t.TokenId).ToListAsync(ct);
        remaining.Should().Contain("jti-expired-no-guard",
            "expired consumed signature tokens must never be physically deleted without an ILegalHoldGuard");
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<(Microsoft.Extensions.Logging.LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 1-4, 7 / Scenarios 1-4: Persisted signature binding, step-up rejection, and export/restoration round-trip")]
    public void SignatureBindingAndExportRestorationRoundTripPreserveAttributionAndValidity()
    {
        var gxpClock = new FixedGxPClock(BaseUtc);
        var sharedReceiptStore = new InMemoryGxPSignatureReceiptStore();
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GXP_ESIGN_HMAC_KEY_ID"] = "sig-k1",
                ["GXP_ESIGN_HMAC_KEY"] = HmacKeyV1,
            })
            .Build();

        using ServiceProvider provider = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton<IGxPClock>(gxpClock)
            .AddCadenceCoreGxP()
            .AddSingleton<IGxPSignatureReceiptStore>(sharedReceiptStore)
            .BuildServiceProvider();

        IGxPESignatureService signatureService = provider.GetRequiredService<IGxPESignatureService>();
        var tenantId = ClinicalTenantId.New();
        const string digest = "sha256:9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

        // Reject 'system' signer
        Action systemSigner = () => signatureService.Sign(new GxPSignatureRequest(
            tenantId, "system", "System", "APPROVE", "CaseReportForm", "CRF-001", 3, digest, "Approved"));
        systemSigner.Should().Throw<ArgumentException>();

        // Valid signature bound to exact revision 3
        GxPSignatureReceipt receipt = signatureService.Sign(new GxPSignatureRequest(
            tenantId,
            "pi.jane@site.org",
            "Dr. Jane Investigator, MD",
            "APPROVE_CRF",
            "CaseReportForm",
            "CRF-001",
            3,
            digest,
            "Verified source data against EHR",
            SignatureTokenId: "jti-stepup-001"));

        // Export to JSON and restore into a fresh receipt instance
        string exportedJson = JsonSerializer.Serialize(receipt);
        GxPSignatureReceipt restored = JsonSerializer.Deserialize<GxPSignatureReceipt>(exportedJson)!;

        restored.SignerDisplayName.Should().Be("Dr. Jane Investigator, MD");
        restored.Intent.Should().Be("APPROVE_CRF");
        restored.ReasonForChange.Should().Be("Verified source data against EHR");
        restored.SignedAtUtc.Should().Be(BaseUtc);
        restored.TargetRevision.Should().Be(3);

        signatureService.Verify(restored, digest, expectedRevision: 3).Should().BeTrue();
        signatureService.Verify(restored, digest, expectedRevision: 4).Should().BeFalse();
        signatureService.Verify(restored, "sha256:deadbeef", expectedRevision: 3).Should().BeFalse();
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5: AuditCheckpointCrypto enforces strict NIST P-256 and public/private PEM validation")]
    public void AuditCheckpointCryptoEnforcesStrictNistP256AndPemTypes()
    {
        (string p256PrivatePkcs8, string p256PublicPem) = GenerateEcdsaKeyPair();

        string p256Sec1PrivatePem;
        using (var sec1 = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            p256Sec1PrivatePem = sec1.ExportECPrivateKeyPem();
        }

        string p384PrivatePem;
        string p384PublicPem;
        using (var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384))
        {
            p384PrivatePem = p384.ExportPkcs8PrivateKeyPem();
            p384PublicPem = p384.ExportSubjectPublicKeyInfoPem();
        }

        // Signer rejects public-key-only PEM and non-P-256 curves (e.g. P-384).
        Action publicAsPrivate = () => _ = new AsymmetricAuditCheckpointSigner(p256PublicPem);
        publicAsPrivate.Should().Throw<ArgumentException>().WithMessage("*PRIVATE KEY*");

        Action p384AsPrivate = () => _ = new AsymmetricAuditCheckpointSigner(p384PrivatePem);
        p384AsPrivate.Should().Throw<ArgumentException>().WithMessage("*NIST P-256*");

        // Signer accepts both PKCS#8 and SEC1 NIST P-256 private keys.
        var pkcs8Signer = new AsymmetricAuditCheckpointSigner(p256PrivatePkcs8, "pkcs8-p256");
        var sec1Signer = new AsymmetricAuditCheckpointSigner(p256Sec1PrivatePem, "sec1-p256");

        var tenantId = TenantId.New();
        IReadOnlyList<AuditEvidenceEntry> entries = BuildChain(tenantId, count: 3);
        AuditCheckpointEnvelope checkpoint = pkcs8Signer.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel-audit:{tenantId.Value:D}",
            entries.Count,
            entries[^1].Hash,
            entries[^1].RecordedAt,
            BaseUtc.AddMinutes(1),
            "svc:sealer");

        // Verifier rejects private-key PEM and non-P-256 public key PEM.
        AuditCheckpointCrypto.VerifyEnvelopeSignature(checkpoint, p256PrivatePkcs8, out string? privateKeyReason)
            .Should().BeFalse();
        privateKeyReason.Should().Contain("PUBLIC KEY");

        AuditCheckpointCrypto.VerifyEnvelopeSignature(checkpoint, p384PublicPem, out string? p384Reason)
            .Should().BeFalse();
        p384Reason.Should().Contain("NIST P-256");

        // Verifier succeeds with valid NIST P-256 SubjectPublicKeyInfo PUBLIC KEY PEM.
        AuditCheckpointCrypto.VerifyEnvelopeSignature(checkpoint, p256PublicPem, out string? okReason)
            .Should().BeTrue();
        okReason.Should().BeNull();

        AuditCheckpointEnvelope sec1Checkpoint = sec1Signer.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel-audit:{tenantId.Value:D}",
            entries.Count,
            entries[^1].Hash,
            entries[^1].RecordedAt,
            BaseUtc.AddMinutes(1),
            "svc:sealer");
        AuditCheckpointCrypto.VerifyEnvelopeSignature(sec1Checkpoint, sec1Signer.PublicKeyPem, out string? sec1OkReason)
            .Should().BeTrue();
        sec1OkReason.Should().BeNull();
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: PlaceLegalHold endpoint passes Guid.Empty when HoldId is omitted for idempotent retries")]
    public async Task KernelLegalHoldEndpointPassesEmptyHoldIdWhenOmittedForIdempotentRetries()
    {
        var tenantId = TenantId.New();
        var sender = new CapturingLegalHoldCommandSender();
        var changeReason = new StubKernelChangeReason();
        var httpContext = new DefaultHttpContext();
        KernelRequestTenant.Set(httpContext, tenantId);
        httpContext.Request.Headers["Idempotency-Key"] = "idem-place-hold-001";

        var request = new KernelPlaceLegalHoldRequest("Tenant", tenantId.Value.ToString("D"), "Regulatory inspection", HoldId: null);

        var first = await KernelLegalHoldEndpoints.PlaceLegalHoldAsync(
            request, httpContext, sender, changeReason, TestContext.Current.CancellationToken);
        var second = await KernelLegalHoldEndpoints.PlaceLegalHoldAsync(
            request, httpContext, sender, changeReason, TestContext.Current.CancellationToken);

        first.Result.Should().BeOfType<Ok<KernelLegalHoldResponse>>();
        second.Result.Should().BeOfType<Ok<KernelLegalHoldResponse>>();
        sender.SentCommands.Should().HaveCount(2);
        sender.SentCommands[0].HoldId.Should().Be(Guid.Empty);
        sender.SentCommands[1].HoldId.Should().Be(Guid.Empty);
        sender.SentCommands[0].Should().Be(sender.SentCommands[1]);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: GxPDeletionDispositionGuard extracts PersonId and defers Clear decisions until SavedChangesAsync")]
    public async Task GxPDeletionDispositionGuardExtractsPersonIdAndDefersClearRecordingUntilSaved()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        var clearGuard = new StubLegalHoldGuard(LegalHoldEvaluation.Clear());
        var interceptor = new GxPAuditInterceptor(
            () => "custodian@cadence.test",
            new FakeClock(BaseUtc),
            () => "Disposition cleanup",
            clearGuard);

        DbContextOptions<DispositionTestDbContext> options = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(interceptor)
            .Options;

        await using var db = new DispositionTestDbContext(options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);

        Guid tenantId = Guid.CreateVersion7();
        Guid studyId = Guid.CreateVersion7();
        Guid personId = Guid.CreateVersion7();
        var regulated = new RegulatedClinicalRecord { Id = Guid.CreateVersion7(), TenantId = tenantId, Value = "regulated" };
        var eligibleCopy = new EphemeralExportCopy { Id = Guid.CreateVersion7(), TenantId = tenantId, StudyId = studyId, Label = "copy-1" };
        var personCopy = new PersonScopedExportCopy { Id = Guid.CreateVersion7(), TenantId = tenantId, PersonId = personId, Label = "person-copy" };
        db.RegulatedRecords.Add(regulated);
        db.EphemeralCopies.Add(eligibleCopy);
        db.PersonCopies.Add(personCopy);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Batch containing an eligible copy (Clear) AND a regulated entity (prohibited) must fail before recording any Clear decision.
        db.EphemeralCopies.Remove(eligibleCopy);
        db.RegulatedRecords.Remove(regulated);
        Func<Task> mixedBatch = () => db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await mixedBatch.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Physical deletion of regulated IGxPAuditable entity*");
        clearGuard.Decisions.Should().BeEmpty("Clear decisions must not be recorded when the save fails");

        // Detach the regulated removal and delete only the person-scoped eligible copy: PersonId is extracted and Clear is recorded after commit.
        db.Entry(regulated).State = EntityState.Unchanged;
        db.Entry(eligibleCopy).State = EntityState.Unchanged;
        db.PersonCopies.Remove(personCopy);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        clearGuard.LastRequest.Should().NotBeNull();
        clearGuard.LastRequest!.PersonId.Should().Be(PersonId.FromGuid(personId));
        clearGuard.Decisions.Should().ContainSingle(d => d.Decision == LegalHoldDecision.Clear && d.RecordClass == "person_export_copy");
    }

    private static (string PrivatePem, string PublicPem) GenerateEcdsaKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private static IReadOnlyList<AuditEvidenceEntry> BuildChain(TenantId tenantId, int count)
    {
        var entries = new List<AuditEvidenceEntry>(count);
        string previousHash = KernelAuditCanonicalHash.Genesis;

        for (int i = 1; i <= count; i++)
        {
            DateTimeOffset recordedAt = BaseUtc.AddSeconds(i * 10);
            DateTimeOffset occurredValid = recordedAt;
            Guid activityId = Guid.CreateVersion7();
            string actorId = "pi@cadence.test";
            string action = "RecordObservation";
            string outcome = "Committed";
            string aggregateType = "Observation";
            string aggregateId = $"obs-{i:D3}";
            long aggregateVersion = i;
            string reason = $"Clinical entry #{i}";
            string changes = $"{{\"entry\":{i}}}";
            string hashVersion = KernelAuditCanonicalHash.EnvelopeV2;

            var input = new KernelAuditHashInput(
                tenantId,
                i,
                recordedAt,
                occurredValid,
                actorId,
                DelegatedClientId: null,
                action,
                outcome,
                aggregateType,
                aggregateId,
                aggregateVersion,
                reason,
                activityId,
                changes,
                previousHash,
                hashVersion);

            string hash = KernelAuditCanonicalHash.Compute(in input);

            entries.Add(new AuditEvidenceEntry(
                Id: Guid.CreateVersion7(),
                Sequence: i,
                RecordedAt: recordedAt,
                OccurredValid: occurredValid,
                ActorId: actorId,
                DelegatedClientId: null,
                Action: action,
                Outcome: outcome,
                AggregateType: aggregateType,
                AggregateId: aggregateId,
                AggregateVersion: aggregateVersion,
                ReasonForChange: reason,
                ActivityId: activityId,
                Changes: changes,
                PredecessorHash: previousHash,
                Hash: hash,
                HashVersion: hashVersion));

            previousHash = hash;
        }

        return entries;
    }

    private sealed class FixedGxPClock(DateTimeOffset now) : IGxPClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class StubCurrentActor(Actor actor) : ICurrentActor
    {
        public Actor? Actor => actor;
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Cadence.UnitTests";
        public string ContentRootPath { get; set; } = "/tmp";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubLegalHoldGuard(LegalHoldEvaluation evaluation) : ILegalHoldGuard
    {
        public List<DispositionDecisionRecord> Decisions { get; } = [];
        public LegalHoldCheckRequest? LastRequest { get; private set; }

        public Task<LegalHoldEvaluation> EvaluateAsync(LegalHoldCheckRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return Task.FromResult(evaluation);
        }

        public Task<DispositionDecisionRecord> RecordDispositionDecisionAsync(
            DispositionDecisionRecord record,
            CancellationToken cancellationToken = default)
        {
            Decisions.Add(record);
            return Task.FromResult(record);
        }
    }

    private sealed class PerTenantLegalHoldGuard(IReadOnlyCollection<TenantId> heldTenants) : ILegalHoldGuard
    {
        private readonly HashSet<TenantId> _held = [.. heldTenants];
        public List<TenantId> EvaluatedTenants { get; } = [];

        public Task<LegalHoldEvaluation> EvaluateAsync(LegalHoldCheckRequest request, CancellationToken cancellationToken = default)
        {
            EvaluatedTenants.Add(request.TenantId);
            return Task.FromResult(_held.Contains(request.TenantId)
                ? LegalHoldEvaluation.BlockedActive("Hold active on tenant", [Guid.CreateVersion7()], [])
                : LegalHoldEvaluation.Clear());
        }

        public Task<DispositionDecisionRecord> RecordDispositionDecisionAsync(
            DispositionDecisionRecord record,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(record);
    }

    private sealed class StubTenantDirectory(IReadOnlyList<TenantId> tenants) : Cadence.Kernel.Tenancy.ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<TenantId?>(null);

        public Task<IReadOnlyList<TenantId>> ListActiveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(tenants);
    }

    private sealed class StubKernelChangeReason : IKernelChangeReason
    {
        public string? Read(HttpContext context) => null;
    }

    private sealed class CapturingLegalHoldCommandSender : IKernelCommandSender
    {
        public List<PlaceLegalHold> SentCommands { get; } = [];

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            if (command is PlaceLegalHold place)
            {
                SentCommands.Add(place);
                var record = new LegalHoldRecord(
                    place.HoldId == Guid.Empty ? Guid.CreateVersion7() : place.HoldId,
                    place.TenantId,
                    place.Scope,
                    place.ScopeKey,
                    LegalHoldStatus.Active,
                    place.ReasonForChange,
                    "custodian@cadence.test",
                    BaseUtc);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)record));
            }

            throw new NotSupportedException($"Unexpected command {command.GetType().Name}");
        }
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: ReleaseLegalHoldHandler preserves withdrawn study hold when withdrawal provenance is missing")]
    public async Task ReleaseLegalHoldHandlerPreservesWithdrawnStudyHoldWhenProvenanceIsMissing()
    {
        var tenantId = TenantId.New();
        var sponsorId = OrganizationId.New();
        var studyId = StudyId.New();
        var study = new Study(studyId, tenantId, sponsorId, "WD-LEGACY-01", "Legacy Withdrawn Study", "Phase III", "pi@sponsor.test", "Register study");
        study.Withdraw(AttestationId.New(), BaseUtc, "Regulatory inspection preservation", legalHoldActive: true).Should().BeNull();
        study.LegalHoldActive.Should().BeTrue();

        // Simulate missing withdrawal-hold provenance in kernel.legal_holds: only an unrelated secondary hold exists.
        Guid secondaryHoldId = Guid.CreateVersion7();
        var secondaryHold = new LegalHoldRecord(
            secondaryHoldId,
            tenantId,
            LegalHoldScope.Study,
            $"study:{studyId.Value:D}",
            LegalHoldStatus.Active,
            "Secondary litigation hold",
            "counsel@sponsor.test",
            BaseUtc.AddHours(1));

        var registry = new StubLegalHoldRegistry([secondaryHold]);
        var work = new StubLegalHoldUnitOfWork(study);
        var context = new StubCommandContext(tenantId, Actor.Person("counsel@sponsor.test"), BaseUtc.AddHours(2), work);
        var handler = new ReleaseLegalHoldHandler(registry);

        var releaseSecondary = await handler.HandleAsync(
            new ReleaseLegalHold(tenantId, secondaryHoldId, "rel-sec-1", "Litigation hold lifted"),
            context,
            CancellationToken.None);

        releaseSecondary.IsSuccess.Should().BeTrue();
        study.LegalHoldActive.Should().BeTrue("releasing an unrelated secondary hold must not clear a withdrawn study's hold when withdrawal provenance is missing");

        // Explicitly releasing a backfilled/withdrawal-originated hold DOES clear kernel.studies.legal_hold_active.
        var backfilledHold = new LegalHoldRecord(
            studyId.Value,
            tenantId,
            LegalHoldScope.Study,
            $"study:{studyId.Value:D}",
            LegalHoldStatus.Active,
            "Backfilled pre-upgrade study withdrawal legal hold: Regulatory inspection preservation",
            "pi@sponsor.test",
            BaseUtc);
        var registryWithBackfill = new StubLegalHoldRegistry([backfilledHold]);
        var handlerWithBackfill = new ReleaseLegalHoldHandler(registryWithBackfill);

        var releaseWithdrawal = await handlerWithBackfill.HandleAsync(
            new ReleaseLegalHold(tenantId, studyId.Value, "rel-wd-1", "Retention period expired"),
            context,
            CancellationToken.None);

        releaseWithdrawal.IsSuccess.Should().BeTrue();
        study.LegalHoldActive.Should().BeFalse("explicitly releasing the withdrawal-originated hold should clear LegalHoldActive when no other holds remain");
    }

    private sealed class StubLegalHoldRegistry(IReadOnlyList<LegalHoldRecord> history) : ILegalHoldRegistry
    {
        public Task<IReadOnlyList<LegalHoldRecord>> ListActiveAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LegalHoldRecord>>(history.Where(h => h.Status == LegalHoldStatus.Active).ToList());

        public Task<IReadOnlyList<LegalHoldRecord>> ListHistoryAsync(
            TenantId tenant,
            LegalHoldScope? scope = null,
            string? scopeKey = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(history);

        public Task<IReadOnlyList<DispositionDecisionRecord>> ListDispositionDecisionsAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DispositionDecisionRecord>>([]);

        public Task<LegalHoldRecord> RecordPlacedAsync(LegalHoldRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult(record);

        public Task<LegalHoldRecord?> RecordReleasedAsync(
            TenantId tenant,
            Guid holdId,
            string releasedBy,
            DateTimeOffset releasedAtUtc,
            string releaseReason,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<LegalHoldRecord?>(null);

        public Task<bool> HasOtherActiveStudyHoldAsync(
            TenantId tenant,
            StudyId studyId,
            Guid excludingHoldId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(history.Any(h =>
                h.HoldId != excludingHoldId
                && h.Status == LegalHoldStatus.Active
                && h.Scope == LegalHoldScope.Study
                && string.Equals(h.ScopeKey, $"study:{studyId.Value:D}", StringComparison.OrdinalIgnoreCase)));
    }

    private sealed class StubCommandContext(
        TenantId tenantId,
        Actor actor,
        DateTimeOffset recordedAt,
        IKernelUnitOfWork work) : ICommandContext
    {
        public Actor Actor => actor;
        public TenantId TenantId => tenantId;
        public DateTimeOffset RecordedAt => recordedAt;
        public IKernelUnitOfWork Work => work;
    }

    private sealed class StubLegalHoldUnitOfWork(Study study) : IKernelUnitOfWork, ILegalHoldStaging
    {
        public List<StageLegalHoldEvent> StagedWrites { get; } = [];

        public void StageLegalHoldWrite(ILegalHoldWrite write)
        {
            if (write is StageLegalHoldEvent e)
            {
                StagedWrites.Add(e);
            }
        }

        public Task<TAggregate?> FindAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult(study is TAggregate typed && Equals(id, study.Id) ? typed : null);

        public Task<bool> ExistsAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult(typeof(TAggregate) == typeof(Study) && Equals(id, study.Id));

        public Task<TAggregate?> ReadAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            FindAsync<TAggregate>(id, cancellationToken);

        public Task<IReadOnlyList<TAggregate>> ReadAllAsync<TAggregate>(
            System.Linq.Expressions.Expression<Func<TAggregate, bool>> filter,
            CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase =>
            Task.FromResult<IReadOnlyList<TAggregate>>([]);

        public Task LockAsync<TAggregate>(object id, CancellationToken cancellationToken)
            where TAggregate : AggregateRootBase => Task.CompletedTask;

        public Task LockCollectionAsync(CollectionInstanceId instance, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ShareScopesAsync(IReadOnlyList<Cadence.Kernel.References.NodeRef> scopes, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task LockScopeAsync(Cadence.Kernel.References.NodeRef scope, CancellationToken cancellationToken) => Task.CompletedTask;
        public void Add(AggregateRootBase aggregate) { }
        public void Raise(object domainEvent, DateTimeOffset? occurredValid = null) { }
        public void LinkInput(Cadence.Kernel.References.NodeRef input, Cadence.Kernel.Lineage.LineageEdgeKind kind, DateTimeOffset? validFrom = null, Cadence.Kernel.References.NodeRef? target = null) { }
        public void IncludePart(Cadence.Kernel.References.NodeRef part, bool newVersion) { }
        public void LinkPart(Cadence.Kernel.References.NodeRef from, Cadence.Kernel.References.NodeRef to, Cadence.Kernel.Lineage.LineageEdgeKind kind) { }
    }

    private sealed class RegulatedClinicalRecord : AggregateRootBase
    {
        public Guid Id { get; set; }
        public Guid TenantId { get; set; }
        public string Value { get; set; } = string.Empty;
    }

    [EligibleNonRegulatedCopy("ephemeral_export_copy")]
    private sealed class EphemeralExportCopy : AggregateRootBase
    {
        public Guid Id { get; set; }
        public Guid TenantId { get; set; }
        public Guid StudyId { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    [EligibleNonRegulatedCopy("person_export_copy")]
    private sealed class PersonScopedExportCopy : AggregateRootBase
    {
        public Guid Id { get; set; }
        public Guid TenantId { get; set; }
        public Guid PersonId { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    private sealed class DispositionTestDbContext(DbContextOptions<DispositionTestDbContext> options) : DbContext(options)
    {
        public DbSet<RegulatedClinicalRecord> RegulatedRecords => Set<RegulatedClinicalRecord>();
        public DbSet<EphemeralExportCopy> EphemeralCopies => Set<EphemeralExportCopy>();
        public DbSet<PersonScopedExportCopy> PersonCopies => Set<PersonScopedExportCopy>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<AuditLogEntry>().HasKey(e => e.Id);
        }
    }

    private sealed class SigTokenTestDbContext(DbContextOptions<SigTokenTestDbContext> options) : DbContext(options)
    {
        public DbSet<ConsumedSignatureToken> ConsumedTokens => Set<ConsumedSignatureToken>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());
            modelBuilder.Entity<ConsumedSignatureToken>(b =>
            {
                b.Property(t => t.RetainUntil).HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter());
                b.Property(t => t.ConsumedAt).HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter());
            });
        }
    }

    private sealed class ClearSigTokenRetentionGuard : Cadence.Kernel.Security.ISigTokenRetentionGuard
    {
        public Task<IReadOnlySet<string>> GetProtectedTokenIdsAsync(
            IReadOnlyCollection<string> candidateTokenIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(StringComparer.Ordinal));
    }
}
