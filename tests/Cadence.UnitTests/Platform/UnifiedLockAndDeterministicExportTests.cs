using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Platform.Host;
using Cadence.Security.Exports;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using Xunit;

namespace Cadence.UnitTests.Platform;

/// <summary>
/// Unit tests for deterministic locked study ZIP exports, detached signature sidecar retrieval,
/// and blinded casebook manifest digest generation.
/// </summary>
[Trait("Category", "Unit")]
public sealed class UnifiedLockAndDeterministicExportTests
{
    private sealed class MutableClock(DateTimeOffset initial) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = initial;
    }

    private sealed class StubLockRecords(StudyLockList lockList) : ILockRecords
    {
        public Task<StudyLockEntry?> FindAsync(TenantId tenant, AssertionId lockId, CancellationToken cancellationToken) =>
            Task.FromResult<StudyLockEntry?>(null);

        public Task<StudyLockList?> ListByStudyAsync(
            TenantId tenant,
            StudyId study,
            DateTimeOffset validAt,
            DateTimeOffset knownAt,
            bool activeOnly,
            CancellationToken cancellationToken) =>
            Task.FromResult<StudyLockList?>(lockList);
    }

    private sealed class StubNavigator : IKernelNavigator
    {
        public Task<NodeSummary?> ResolveAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<NodeSummary?>(new NodeSummary(node, node.Kind));

        public Task<IReadOnlyList<ZoomStep>?> GetZoomPathAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ZoomStep>?>([new ZoomStep(node.Kind, node.Kind, node)]);

        public Task<IReadOnlyList<ScopeChild>?> GetChildrenAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ScopeChild>?>([]);
    }

    private sealed class StubExportReader(StudyExportSnapshot snapshot) : IKernelExportReader
    {
        public Task<StudyExportSnapshot?> ReadStudySnapshotAsync(
            TenantId tenant,
            StudyId study,
            DateTimeOffset validAt,
            DateTimeOffset knownAt,
            CancellationToken cancellationToken) =>
            Task.FromResult<StudyExportSnapshot?>(snapshot with { ValidAt = validAt, KnownAt = knownAt });

        public Task<EnrollmentCasebookSnapshot?> ReadEnrollmentCasebookAsync(
            TenantId tenant,
            EnrollmentId enrollment,
            DateTimeOffset validAt,
            DateTimeOffset knownAt,
            CancellationToken cancellationToken) =>
            Task.FromResult<EnrollmentCasebookSnapshot?>(null);
    }

    private sealed class StubCommandSender(DateTimeOffset now) : IKernelCommandSender
    {
        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CommandResult<TResult>.Success(default!, now, Guid.CreateVersion7()));
    }

    private sealed class AllVisible : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
    }

    private sealed class AlwaysPermittedProbe : IAuthorizationProbe
    {
        public ValueTask<AuthorizationDecision> CanIAsync(
            TenantId tenant,
            Capability capability,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit("unit-test"));

        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(
            TenantId tenant,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);
    }

    private sealed class StubCurrentActor : ICurrentActor
    {
        public Actor? Actor => new(ActorKind.Person, "dm-export-01");
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    public async Task LockedStudyZipExport_SnapsCutToStudyLock_ProducesByteIdenticalZips_AndVerifiesViaDetachedSignatureSidecar()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId tenant = TenantId.FromGuid(Guid.CreateVersion7());
        StudyId studyId = StudyId.FromGuid(Guid.CreateVersion7());
        NodeRef studyNode = NodeRef.For(studyId);
        DateTimeOffset lockedAt = new(2026, 12, 14, 18, 0, 0, TimeSpan.Zero);

        var lockEntry = new StudyLockEntry(
            AssertionId.FromGuid(Guid.CreateVersion7()),
            studyId,
            null,
            null,
            null,
            LockKind.Locked,
            studyNode,
            false,
            AttestationId.FromGuid(Guid.CreateVersion7()),
            null,
            lockedAt,
            "qa-lead",
            "Final database lock",
            Released: false,
            null,
            null,
            null,
            null,
            null);
        var lockRecords = new StubLockRecords(new StudyLockList(studyId, "PROTO-DET", lockedAt, lockedAt, [lockEntry]));

        var snapshot = new StudyExportSnapshot(
            studyId,
            "PROTO-DET",
            "Deterministic Export Study",
            "Phase III",
            lockedAt,
            lockedAt,
            ProtocolVersions: [],
            StudySites: [],
            Enrollments: [],
            Collections: [],
            Observations: [],
            Locks: [lockEntry],
            Attestations: [],
            AuditEntries: []);

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string privatePem = ecdsa.ExportPkcs8PrivateKeyPem();
        string publicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
        var signer = new AsymmetricProtectedExportSigner(privatePem, "export-key-det-01");

        var services = new ServiceCollection();
        services.AddSingleton<ILockRecords>(lockRecords);
        services.AddSingleton<IProtectedExportSigner>(signer);
        using ServiceProvider sp = services.BuildServiceProvider();

        var clock = new MutableClock(lockedAt.AddMinutes(5));
        var navigator = new StubNavigator();
        var reader = new StubExportReader(snapshot);
        var sender = new StubCommandSender(lockedAt);
        var visibility = new AllVisible();
        var probe = new AlwaysPermittedProbe();
        var actor = new StubCurrentActor();

        async Task<(byte[] ZipBytes, IHeaderDictionary Headers)> RunExportAsync()
        {
            var ctx = new DefaultHttpContext { RequestServices = sp };
            KernelRequestTenant.Set(ctx, tenant);
            await using var responseBody = new MemoryStream();
            ctx.Response.Body = responseBody;

            await KernelExportEndpoints.StreamStudyExportAsync(
                studyNode.ToString(),
                format: "sas_bundle",
                lockFilter: "all",
                asOf: null,
                validAt: null,
                knownAt: null,
                ctx,
                navigator,
                reader,
                sender,
                visibility,
                probe,
                actor,
                clock,
                ct);

            return (responseBody.ToArray(), ctx.Response.Headers);
        }

        (byte[] zip1, IHeaderDictionary headers1) = await RunExportAsync();
        clock.UtcNow = lockedAt.AddHours(3);
        (byte[] zip2, IHeaderDictionary headers2) = await RunExportAsync();

        // 1. Cut snapped to active study lock and emitted X-Export-Cut-Source: study_lock.
        headers1[KernelExportEndpoints.ExportCutSourceHeader].ToString().Should().Be("study_lock");
        headers2[KernelExportEndpoints.ExportCutSourceHeader].ToString().Should().Be("study_lock");
        headers1[KernelExportEndpoints.GeneratedAtHeader].ToString().Should().Be(lockedAt.ToString("O"));
        headers2[KernelExportEndpoints.GeneratedAtHeader].ToString().Should().Be(lockedAt.ToString("O"));

        // 2. Repeated exports at different wall-clock times are byte-identical with identical SHA-256 and ETag.
        zip1.Should().NotBeEmpty();
        zip2.Should().Equal(zip1, "locked study ZIP exports with detached signatures must be byte-reproducible");
        string sha1 = headers1[KernelExportEndpoints.ContentSha256Header].ToString();
        sha1.Should().Be(headers2[KernelExportEndpoints.ContentSha256Header].ToString());
        headers1.ETag.ToString().Should().Be($"\"{sha1}\"");

        // 3. ZIP contains manifest.json and omits random-nonce embedded manifest.signature.json.
        using (var archive = new ZipArchive(new MemoryStream(zip1), ZipArchiveMode.Read))
        {
            archive.GetEntry("manifest.json").Should().NotBeNull();
            archive.GetEntry("manifest.signature.json").Should().BeNull("HTTP study ZIP exports must default to detached signatures");
        }

        // 4. Companion detached signature sidecar endpoint returns valid .sig.json matching the ZIP bytes.
        string versionId = headers1[KernelExportEndpoints.ExportVersionIdHeader].ToString();
        versionId.Should().NotBeNullOrWhiteSpace();
        var sigCtx = new DefaultHttpContext { RequestServices = sp };
        KernelRequestTenant.Set(sigCtx, tenant);
        await using var sigBody = new MemoryStream();
        sigCtx.Response.Body = sigBody;

        IResult sigResult = await KernelExportSignatureSidecarStore.GetStudyExportSignatureAsync(
            studyNode.ToString(),
            versionId,
            sigCtx,
            navigator,
            visibility,
            probe,
            actor,
            ct);
        await sigResult.ExecuteAsync(sigCtx);

        sigCtx.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        string sidecarJson = Encoding.UTF8.GetString(sigBody.ToArray());
        using JsonDocument sidecarDoc = JsonDocument.Parse(sidecarJson);
        var envelope = new ProtectedExportSignatureEnvelope(
            PayloadSha256: sidecarDoc.RootElement.GetProperty("payload_sha256").GetString()!,
            ContentType: sidecarDoc.RootElement.GetProperty("content_type").GetString()!,
            SubjectRef: sidecarDoc.RootElement.GetProperty("subject_ref").GetString()!,
            GeneratedAtUtc: sidecarDoc.RootElement.GetProperty("generated_at_utc").GetDateTimeOffset(),
            ValidAtUtc: sidecarDoc.RootElement.GetProperty("valid_at_utc").GetDateTimeOffset(),
            KnownAtUtc: sidecarDoc.RootElement.GetProperty("known_at_utc").GetDateTimeOffset(),
            Disclosure: sidecarDoc.RootElement.GetProperty("disclosure").GetString()!,
            HiddenMoreExist: sidecarDoc.RootElement.GetProperty("hidden_more_exist").GetBoolean(),
            KeyId: sidecarDoc.RootElement.GetProperty("key_id").GetString()!,
            Algorithm: sidecarDoc.RootElement.GetProperty("algorithm").GetString()!,
            EnvelopeVersion: sidecarDoc.RootElement.GetProperty("envelope_version").GetString()!,
            SignatureBase64: sidecarDoc.RootElement.GetProperty("signature_base64").GetString()!);

        envelope.PayloadSha256.Should().Be(sha1);
        AsymmetricProtectedExportVerifier.Instance
            .VerifyDetached(zip1, envelope, publicPem)
            .IsValid.Should().BeTrue("detached sidecar signature must cryptographically verify the ZIP bytes");
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    public async Task LocalKernelExportManifestPort_ProducesDeterministicBlindedDigests_WithoutLeakingTreatmentArm()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId tenant = TenantId.FromGuid(Guid.CreateVersion7());
        StudyId studyId = StudyId.FromGuid(Guid.CreateVersion7());
        StudySiteId siteId = StudySiteId.FromGuid(Guid.CreateVersion7());
        ParticipantId participantId = ParticipantId.FromGuid(Guid.CreateVersion7());
        EnrollmentId enrollmentId = EnrollmentId.FromGuid(Guid.CreateVersion7());
        ObservationId obsId = ObservationId.FromGuid(Guid.CreateVersion7());
        DateTimeOffset cut = new(2026, 12, 14, 18, 0, 0, TimeSpan.Zero);

        StudyExportSnapshot BuildSnapshot(string treatmentArm) =>
            new(
                studyId,
                "PROTO-BLIND",
                "Blinded Study",
                "Phase III",
                cut,
                cut,
                ProtocolVersions: [],
                StudySites: [],
                Enrollments: [new ExportEnrollmentSnapshot(enrollmentId, participantId, siteId, "SITE-01", "SUBJ-001", EnrollmentStatus.Enrolled, 1)],
                Collections: [],
                Observations:
                [
                    new ExportObservationSnapshot(
                        obsId,
                        enrollmentId,
                        participantId,
                        siteId,
                        CollectionInstanceId: null,
                        CollectionSpecId: "TRT",
                        PlannedActivityId: "V1",
                        ItemId: "ARM",
                        Concept: new ConceptRef(ConceptId.FromGuid(Guid.CreateVersion7()), 1),
                        ConceptCode: "ARM",
                        ConceptLabel: "Treatment Arm",
                        IsBlindedTreatment: true,
                        ObservedAt: cut,
                        CurrentRevision: new ObservationRevisionView(1, new TextValue(treatmentArm), "Randomize", "rtms", cut, null),
                        Revisions: [],
                        EffectiveLock: LockKind.Locked,
                        Assertions: []),
                ],
                Locks: [],
                Attestations: [],
                AuditEntries: []);

        var clock = new MutableClock(cut);
        ICurrentTenantAccessor tenantAccessor = Substitute.For<ICurrentTenantAccessor>();
        tenantAccessor.GetCurrentTenantIdAsync(Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<Guid?>(tenant.Value));
        var portA = new LocalKernelExportManifestPort(new StubExportReader(BuildSnapshot("ACTIVE-DRUG-100MG")), tenantAccessor, clock);
        var portB = new LocalKernelExportManifestPort(new StubExportReader(BuildSnapshot("PLACEBO")), tenantAccessor, clock);

        IReadOnlyList<string> digestsA = await portA.GetStudyCasebookDigestsAsync(new ClinicalTenantId(tenant.Value), new ClinicalStudyId(studyId.Value), cut, ct);
        IReadOnlyList<string> digestsB = await portB.GetStudyCasebookDigestsAsync(new ClinicalTenantId(tenant.Value), new ClinicalStudyId(studyId.Value), cut, ct);

        digestsA.Should().HaveCount(1);
        digestsA.Should().Equal(digestsB, "blinded treatment arm values must never affect or leak into casebook digests");
    }
}
