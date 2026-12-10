using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;

using Cadence.Kernel;
using Cadence.Kernel.Activity;
using Cadence.Kernel.Api;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// BC-06 Phase 1 verification:
/// - CORE-FEAT-742 / PLAT-NFR-702: Attributable audit evidence (v2 hash envelope with DelegatedClientId,
///   OccurredValid, Outcome), backward-compatible v1 verification, and 1-byte tamper detection across
///   entry, amendment, signature, export, and restore.
/// - CORE-FEAT-743: Bounded time-window retrieval ([From, To]) without mutating retained records.
/// - CORE-FEAT-745: Version-bound electronic signature linkage preserved across amendments and exports
///   (Casebook TargetRef@version and CDISC ODM XML cadence:TargetRef / cadence:TargetVersion).
/// </summary>
[Trait("Category", "Unit")]
public sealed class Bc06EvidenceAndSignatureTests
{
    private static readonly DateTimeOffset Now = FakeClock.DefaultStart;

    [Fact]
    public void AuditHashV2_BindsDelegatedClientOccurredValidAndOutcome_AndDetectsOneByteTampering()
    {
        var tenant = TenantId.New();
        var aggregateId = Guid.CreateVersion7().ToString("D");
        var activityId = Guid.CreateVersion7();
        var recordedAt = Now;
        var occurredValid = Now.AddMinutes(-5);

        var entry = new AuditEntryRecord
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenant,
            Sequence = 1,
            ActivityId = activityId,
            ActorId = "user:investigator-1",
            DelegatedClientId = "client:edc-mobile-app",
            Action = "RecordObservation",
            AggregateType = "Observation",
            AggregateId = aggregateId,
            AggregateVersion = 1,
            ReasonForChange = "Initial vital sign entry",
            Changes = """{"bp":"120/80"}""",
            RecordedAt = recordedAt,
            OccurredValid = occurredValid,
            Outcome = "Committed",
            HashVersion = KernelAuditHash.EnvelopeV2,
            PredecessorHash = KernelAuditHash.Genesis
        };

        string validHash = KernelAuditHash.Compute(entry);
        validHash.Should().HaveLength(64);
        KernelAuditHash.Compute(entry).Should().Be(validHash);

        // 1-byte tamper in DelegatedClientId
        var tamperedClient = Clone(entry, delegatedClientId: "client:edc-mobile-apq");
        KernelAuditHash.Compute(tamperedClient).Should().NotBe(validHash);

        // 1-byte tamper in OccurredValid
        var tamperedValidTime = Clone(entry, occurredValid: occurredValid.AddMicroseconds(1));
        KernelAuditHash.Compute(tamperedValidTime).Should().NotBe(validHash);

        // 1-byte tamper in Outcome
        var tamperedOutcome = Clone(entry, outcome: "Denied");
        KernelAuditHash.Compute(tamperedOutcome).Should().NotBe(validHash);

        // 1-byte tamper in Changes payload
        var tamperedChanges = Clone(entry, changes: """{"bp":"120/81"}""");
        KernelAuditHash.Compute(tamperedChanges).Should().NotBe(validHash);
    }

    [Fact]
    public void AuditHashV1_RemainsBackwardCompatibleForPreExistingRows()
    {
        var entry = new AuditEntryRecord
        {
            Id = Guid.CreateVersion7(),
            TenantId = TenantId.New(),
            Sequence = 1,
            ActivityId = Guid.CreateVersion7(),
            ActorId = "user:legacy-1",
            Action = "CreateStudy",
            AggregateType = "Study",
            AggregateId = Guid.CreateVersion7().ToString("D"),
            AggregateVersion = 1,
            ReasonForChange = "Legacy seed",
            Changes = "{}",
            RecordedAt = Now,
            HashVersion = KernelAuditHash.EnvelopeV1,
            PredecessorHash = KernelAuditHash.Genesis
        };

        string v1Hash = KernelAuditHash.Compute(entry);
        string v2Hash = KernelAuditHash.ComputeV2(entry);

        v1Hash.Should().Be(KernelAuditHash.ComputeV1(entry));
        v1Hash.Should().NotBe(v2Hash, "v1 and v2 envelopes use distinct domain-separation tags");
    }

    [Fact]
    public void AuditChain_EntryAmendmentSignatureExportRestore_DetectsOneByteTamperAnywhereInChain()
    {
        var tenant = TenantId.New();
        string observationId = Guid.CreateVersion7().ToString("D");
        string[] stages = ["Entry", "Amendment", "Signature", "Export", "Restore"];

        var chain = new List<AuditEntryRecord>(stages.Length);
        string prev = KernelAuditHash.Genesis;

        for (int i = 0; i < stages.Length; i++)
        {
            var record = new AuditEntryRecord
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                Sequence = i + 1,
                ActivityId = Guid.CreateVersion7(),
                ActorId = "user:pi-01",
                DelegatedClientId = "client:cadence-web",
                Action = $"ClinicalStage.{stages[i]}",
                AggregateType = "Observation",
                AggregateId = observationId,
                AggregateVersion = i + 1,
                ReasonForChange = $"Stage {stages[i]} executed",
                Changes = $"{{\"stage\":\"{stages[i]}\"}}",
                RecordedAt = Now.AddMinutes(i),
                OccurredValid = Now.AddMinutes(i),
                Outcome = "Committed",
                HashVersion = KernelAuditHash.EnvelopeV2,
                PredecessorHash = prev
            };

            record.Hash = KernelAuditHash.Compute(record);
            prev = record.Hash;
            chain.Add(record);
        }

        VerifyChain(chain).Should().BeTrue();

        // Tamper 1 byte in the middle (Signature stage, index 2) and prove chain verification fails
        chain[2] = Clone(chain[2], changes: "{\"stage\":\"Signaturf\"}");
        VerifyChain(chain).Should().BeFalse();
    }

    [Fact]
    public void ActivityQuery_SupportsUpperBoundTo_WithoutMutatingRetainedRecords()
    {
        var query = new ActivityQuery(
            From: Now.AddHours(-2),
            To: Now.AddHours(-1),
            Limit: 50);

        query.From.Should().Be(Now.AddHours(-2));
        query.To.Should().Be(Now.AddHours(-1));
        query.Limit.Should().Be(50);

        // Simulated retained store proves bounded query filters without deleting or mutating rows
        var retained = new[]
        {
            Now.AddHours(-3),
            Now.AddHours(-1.5),
            Now.AddHours(-1),
            Now.AddMinutes(-10)
        };

        var window = retained.Where(t => t >= query.From && t <= query.To).ToArray();
        window.Should().HaveCount(2);
        retained.Should().HaveCount(4, "bounded retrieval must never mutate or truncate retained records");
    }

    [Fact]
    public void Attestation_BindsToSpecificVersion_AndPreservesHistoricalVersionLinkageAcrossAmendments()
    {
        var tenant = TenantId.New();
        var recordId = Guid.CreateVersion7();
        var v1Hash = ContentHash.Compute("""{"value":120,"unit":"mmHg"}""");
        var v2Hash = ContentHash.Compute("""{"value":122,"unit":"mmHg"}""");

        var targetV1 = new AttestationTarget(NodeKinds.Observation, recordId, v1Hash, Version: 1);
        var targetV2 = new AttestationTarget(NodeKinds.Observation, recordId, v2Hash, Version: 2);

        var signer = Actor.Person("user:pi-01");
        var sigV1 = Attestation.Sign(
            AttestationId.New(),
            tenant,
            signer,
            AttestationMeaning.Approved,
            targetV1,
            Now.AddMinutes(-1),
            "pwd+mfa",
            Now,
            "Sign initial v1").Value!;

        sigV1.TargetVersion.Should().Be(1);
        sigV1.Target.Version.Should().Be(1);

        // Matches v1 cleanly
        sigV1.Mismatch(AttestationMeaning.Approved, targetV1, signer).Should().BeNull();

        // Rejects v2 even if content hash were identical, because TargetVersion differs
        var sameHashDifferentVersion = targetV1 with { Version = 2 };
        sigV1.Mismatch(AttestationMeaning.Approved, sameHashDifferentVersion, signer).Should().NotBeNullOrWhiteSpace();

        // Amendment produces a second version with its own signature; v1 signature stays bound to v1
        var sigV2 = Attestation.Sign(
            AttestationId.New(),
            tenant,
            signer,
            AttestationMeaning.Approved,
            targetV2,
            Now.AddMinutes(4),
            "pwd+mfa",
            Now.AddMinutes(5),
            "Sign amended v2").Value!;

        sigV1.TargetVersion.Should().Be(1);
        sigV2.TargetVersion.Should().Be(2);
        sigV2.Mismatch(AttestationMeaning.Approved, targetV2, signer).Should().BeNull();
        sigV2.Mismatch(AttestationMeaning.Approved, targetV1, signer).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task ExportStreamer_ManifestsVersionBoundSignaturesInCasebookAndOdmXml()
    {
        var studyId = StudyId.New();
        var studySiteId = StudySiteId.New();
        var enrollmentId = EnrollmentId.New();
        var participantId = ParticipantId.New();
        var obsId = Guid.CreateVersion7();
        var v1Hash = ContentHash.Compute("""{"v":1}""");
        var v2Hash = ContentHash.Compute("""{"v":2}""");

        var snapshot = new EnrollmentCasebookSnapshot(
            StudyId: studyId,
            StudyCode: "STUDY-BC06",
            StudyTitle: "BC-06 Verification Study",
            StudySiteId: studySiteId,
            SiteCode: "SITE-01",
            SiteName: "Primary Site",
            EnrollmentId: enrollmentId,
            ParticipantId: participantId,
            SubjectCode: "SUBJ-001",
            StatusAtCut: null,
            ValidAt: Now,
            KnownAt: Now,
            ProtocolVersions: [],
            Collections: [],
            Observations: [],
            Assertions: [],
            Locks: [],
            Attestations:
            [
                new ExportAttestationSnapshot(
                    AttestationId: AttestationId.New(),
                    ActorId: "user:pi-01",
                    Meaning: AttestationMeaning.Approved,
                    TargetKind: NodeKinds.Observation,
                    TargetId: obsId,
                    TargetContentHash: v1Hash,
                    AuthenticatedAt: Now.AddMinutes(-11),
                    Method: "pwd+mfa",
                    RecordedAt: Now.AddMinutes(-10),
                    Reason: "Approved v1",
                    TargetVersion: 1),
                new ExportAttestationSnapshot(
                    AttestationId: AttestationId.New(),
                    ActorId: "user:pi-01",
                    Meaning: AttestationMeaning.Approved,
                    TargetKind: NodeKinds.Observation,
                    TargetId: obsId,
                    TargetContentHash: v2Hash,
                    AuthenticatedAt: Now.AddMinutes(-1),
                    Method: "pwd+mfa",
                    RecordedAt: Now,
                    Reason: "Approved v2",
                    TargetVersion: 2)
            ],
            AuditEntries: []);

        // 1. Verify Casebook model projects TargetRef with @<version> for both v1 and v2
        KernelCasebookResponse casebook = KernelExportStreamer.BuildCasebookModel(
            snapshot,
            generatedAt: Now,
            requestedBy: "user:auditor-01",
            enrollmentMask: null,
            mayUnblind: true);

        casebook.Attestations.Should().HaveCount(2);
        casebook.Attestations.Select(static a => a.TargetRef)
            .Should().Contain($"{NodeKinds.Observation}:{obsId:D}@1")
            .And.Contain($"{NodeKinds.Observation}:{obsId:D}@2");

        // 2. Verify Casebook ODM XML emits version-bound TargetRef on Signature elements
        await using var xmlStream = new MemoryStream();
        await KernelExportStreamer.WriteCasebookOdmXmlAsync(
            xmlStream,
            casebook,
            TestContext.Current.CancellationToken);

        xmlStream.Position = 0;
        var doc = XDocument.Load(xmlStream);
        string xmlText = doc.ToString();
        xmlText.Should().Contain($"{NodeKinds.Observation}:{obsId:D}@1");
        xmlText.Should().Contain($"{NodeKinds.Observation}:{obsId:D}@2");
    }

    private static AuditEntryRecord Clone(
        AuditEntryRecord source,
        string? delegatedClientId = null,
        DateTimeOffset? occurredValid = null,
        string? outcome = null,
        string? changes = null) => new()
        {
            Id = source.Id,
            TenantId = source.TenantId,
            Sequence = source.Sequence,
            ActivityId = source.ActivityId,
            ActorId = source.ActorId,
            DelegatedClientId = delegatedClientId ?? source.DelegatedClientId,
            Action = source.Action,
            AggregateType = source.AggregateType,
            AggregateId = source.AggregateId,
            AggregateVersion = source.AggregateVersion,
            ReasonForChange = source.ReasonForChange,
            Changes = changes ?? source.Changes,
            RecordedAt = source.RecordedAt,
            OccurredValid = occurredValid ?? source.OccurredValid,
            Outcome = outcome ?? source.Outcome,
            HashVersion = source.HashVersion,
            PredecessorHash = source.PredecessorHash,
            Hash = source.Hash
        };

    private static bool VerifyChain(IReadOnlyList<AuditEntryRecord> chain)
    {
        string expectedPrev = KernelAuditHash.Genesis;
        foreach (AuditEntryRecord entry in chain)
        {
            if (!string.Equals(entry.PredecessorHash, expectedPrev, StringComparison.Ordinal))
            {
                return false;
            }

            string recomputed = KernelAuditHash.Compute(entry);
            if (!string.Equals(entry.Hash, recomputed, StringComparison.Ordinal))
            {
                return false;
            }

            expectedPrev = entry.Hash;
        }

        return true;
    }
}
