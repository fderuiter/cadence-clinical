using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Recovery;
using Cadence.Platform.Host;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.Extensions.Diagnostics.HealthChecks;

using Xunit;

namespace Cadence.UnitTests.Kernel.Recovery;

/// <summary>
/// Unit tests for Kernel recovery control-plane authorization, manifest/certificate signing, and readiness gating
/// (<c>CORE-FEAT-753</c>, <c>CORE-FEAT-754</c>, <c>CORE-FEAT-755</c>).
/// </summary>
[Trait("Category", "Unit")]
public sealed class KernelRecoveryControlPlaneTests
{
    private static readonly byte[] TestKey = RandomNumberGenerator.GetBytes(32);

    [Fact(DisplayName = "RecoveryScopeAuthorizer_DeniesOutOfScopeCallers_WithoutLeakingIdentifiersOrCounts")]
    public void RecoveryScopeAuthorizerDeniesOutOfScopeCallersWithoutLeakingIdentifiersOrCounts()
    {
        var authorizer = new RecoveryScopeAuthorizer();
        var allowedTenant = TenantId.New();
        var forbiddenTenant = TenantId.New();
        var allowedStudy = StudyId.New();
        var forbiddenStudy = StudyId.New();
        var allowedSite = SiteId.New();
        var forbiddenSite = SiteId.New();
        var allowedParticipant = ParticipantId.New();
        var forbiddenParticipant = ParticipantId.New();

        var caller = new RecoveryCallerContext(
            Actor.Person("recovery-op@cadence.test"),
            new HashSet<string>(StringComparer.Ordinal) { RecoveryCapabilities.CaptureBackup },
            new HashSet<TenantId> { allowedTenant },
            AuthorizedStudies: new HashSet<StudyId> { allowedStudy },
            AuthorizedSites: new HashSet<SiteId> { allowedSite },
            AuthorizedParticipants: new HashSet<ParticipantId> { allowedParticipant },
            CanAccessBlindedScope: false);

        var permittedScope = new RecoveryScope([allowedTenant], allowedStudy, allowedSite, allowedParticipant, IncludeBlindedRecords: false);
        authorizer.Authorize(caller, permittedScope, RecoveryCapabilities.CaptureBackup).Should().BeNull();

        var deniedCases = new[]
        {
            authorizer.Authorize(caller, new RecoveryScope([forbiddenTenant], allowedStudy, allowedSite, allowedParticipant), RecoveryCapabilities.CaptureBackup),
            authorizer.Authorize(caller, new RecoveryScope([allowedTenant], forbiddenStudy, allowedSite, allowedParticipant), RecoveryCapabilities.CaptureBackup),
            authorizer.Authorize(caller, new RecoveryScope([allowedTenant], allowedStudy, forbiddenSite, allowedParticipant), RecoveryCapabilities.CaptureBackup),
            authorizer.Authorize(caller, new RecoveryScope([allowedTenant], allowedStudy, allowedSite, forbiddenParticipant), RecoveryCapabilities.CaptureBackup),
            authorizer.Authorize(caller, new RecoveryScope([allowedTenant], allowedStudy, allowedSite, allowedParticipant, IncludeBlindedRecords: true), RecoveryCapabilities.CaptureBackup),
            authorizer.Authorize(caller, permittedScope, RecoveryCapabilities.ActivateRecovery),
            authorizer.Authorize(caller, new RecoveryScope([allowedTenant]), RecoveryCapabilities.CaptureBackup),
        };

        foreach (var error in deniedCases)
        {
            error.Should().Be(RecoveryErrors.UnauthorizedScope);
            error!.Message.Should().NotContain(forbiddenTenant.Value.ToString());
            error.Message.Should().NotContain(forbiddenStudy.Value.ToString());
            error.Message.Should().NotContain(forbiddenSite.Value.ToString());
            error.Message.Should().NotContain(forbiddenParticipant.Value.ToString());
        }
    }

    [Fact(DisplayName = "RecoveryManifestSigner_VerifiesIntactSeals_AndRejectsTamperedManifestOrCertificate")]
    public void RecoveryManifestSignerVerifiesIntactSealsAndRejectsTamperedManifestOrCertificate()
    {
        var clock = new FakeClock();
        var signer = new RecoveryManifestSigner(new RecoverySigningOptions { SigningKey = TestKey });
        var tenant = TenantId.New();
        var backupId = Guid.CreateVersion7(clock.UtcNow);
        var sha = new string('a', 64);

        var unsigned = new BackupManifest(
            backupId,
            clock.UtcNow,
            new RecoveryScope([tenant]),
            "PostgreSQL 18.0",
            "0/16B3748",
            "00000003-00000001-1",
            ActiveRecoveryEpoch: 1,
            [new TenantAuditWatermark(tenant, 5, sha, 5, sha, 5, 5)],
            [new BackupArtifactDigest("logical/audit_entries.snap", sha, 128, "audit_entries")],
            BackupCompletenessStatus.Complete,
            IsEligibleForActivation: true,
            [],
            ManifestIntegritySeal: string.Empty);

        var sealedManifest = unsigned with { ManifestIntegritySeal = signer.ComputeManifestSeal(unsigned) };
        signer.VerifyManifestSeal(sealedManifest).Should().BeTrue();

        var tamperedManifest = sealedManifest with { ConsistencyWatermarkLsn = "0/9999999" };
        signer.VerifyManifestSeal(tamperedManifest).Should().BeFalse();

        var unsignedCert = new ReconciliationCertificate(
            Guid.CreateVersion7(clock.UtcNow),
            backupId,
            sha,
            clock.UtcNow,
            "reconciler@cadence.test",
            VerifiedReceipts: 5,
            VerifiedVersions: 5,
            VerifiedAuditEntries: 5,
            CertificateSignature: string.Empty);

        var signedCert = unsignedCert with { CertificateSignature = signer.ComputeCertificateSignature(unsignedCert) };
        signer.VerifyCertificateSignature(signedCert).Should().BeTrue();
        signer.VerifyCertificateSignature(signedCert with { VerifiedReceipts = 6 }).Should().BeFalse();
    }

    [Fact(DisplayName = "KernelRecoveryEpochHealthCheck_ReportsHealthyWhenAligned_AndUnhealthyWhenFenced")]
    public async Task KernelRecoveryEpochHealthCheckReportsHealthyWhenAlignedAndUnhealthyWhenFenced()
    {
        var ct = TestContext.Current.CancellationToken;
        var guard = new StubWriteAuthorityGuard(new WriteAuthorityStatus(true, 2, 2, "Aligned"));
        var check = new KernelRecoveryEpochHealthCheck(guard);

        var healthy = await check.CheckHealthAsync(new HealthCheckContext(), ct);
        healthy.Status.Should().Be(HealthStatus.Healthy);
        healthy.Data["host_epoch"].Should().Be(2L);
        healthy.Data["active_database_epoch"].Should().Be(2L);
        healthy.Data["fenced"].Should().Be(false);

        guard.Status = new WriteAuthorityStatus(false, 1, 2, "Fenced");
        var fenced = await check.CheckHealthAsync(new HealthCheckContext(), ct);
        fenced.Status.Should().Be(HealthStatus.Unhealthy);
        fenced.Data["host_epoch"].Should().Be(1L);
        fenced.Data["active_database_epoch"].Should().Be(2L);
        fenced.Data["fenced"].Should().Be(true);
    }

    [Fact(DisplayName = "KernelErrors_RegistersWriteAuthorityFenced_InCommandPipeline")]
    public void KernelErrorsRegistersWriteAuthorityFencedInCommandPipeline()
    {
        KernelErrors.CommandPipeline.Should().Contain(KernelErrors.WriteAuthorityFenced);
        KernelErrors.WriteAuthorityFenced.Code.Should().Be("K.Recovery.WriteAuthorityFenced");
        KernelErrors.WriteAuthorityFenced.HttpStatus.Should().Be(409);
        Enum.IsDefined(CommitOutcome.WriteAuthorityFenced).Should().BeTrue();
    }

    private sealed class StubWriteAuthorityGuard(WriteAuthorityStatus status) : IKernelWriteAuthorityGuard
    {
        public WriteAuthorityStatus Status { get; set; } = status;

        public long HostEpoch => Status.HostEpoch;

        public void SetHostEpoch(long epoch) => Status = Status with { HostEpoch = epoch };

        public Task<long> SyncWithDatabaseAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Status.ActiveDatabaseEpoch);

        public Task<WriteAuthorityStatus> CheckAlignmentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Status);

        public Task EnforceOnTransactionAsync(
            DbConnection connection,
            DbTransaction transaction,
            CancellationToken cancellationToken = default)
        {
            if (Status.HostEpoch != Status.ActiveDatabaseEpoch)
            {
                throw new WriteAuthorityFencedException(Status.HostEpoch, Status.ActiveDatabaseEpoch);
            }

            return Task.CompletedTask;
        }
    }
}
