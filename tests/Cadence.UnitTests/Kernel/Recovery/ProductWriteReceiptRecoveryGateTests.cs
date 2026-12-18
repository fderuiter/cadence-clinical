using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Cli.Services.Recovery;
using Cadence.Core.GxP.Recovery;
using Cadence.Database.Signatures;
using Cadence.Kernel;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Recovery;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Cadence.UnitTests.Kernel.Recovery;

/// <summary>
/// Unit tests for durable product write-receipt ledger guards, certificate receipt accounting,
/// and redacted Markdown rendering (<c>CORE-NFR-704</c>).
/// </summary>
[Trait("Category", "Unit")]
public sealed class ProductWriteReceiptRecoveryGateTests
{
    private static readonly byte[] TestKey = RandomNumberGenerator.GetBytes(32);

    [Fact(DisplayName = "ProductWriteReceipts_RegisteredInInsertOnlyAndMultiSchemaFencingGuards")]
    public void ProductWriteReceiptsRegisteredInInsertOnlyAndMultiSchemaFencingGuards()
    {
        InsertOnlySql.Tables.Should().Contain("product_write_receipts");
        RecoveryEpochSql.FencedTables.Should().Contain("product_write_receipts");
        MultiSchemaRecoveryFencingSql.GovernedTables.Should().Contain(("kernel", "product_write_receipts"));
        MultiSchemaRecoveryFencingSql.GovernedTables.Should().HaveCount(12);
    }

    [Fact(DisplayName = "BuildReconciliationResult_IncludesVerifiedProductWriteReceiptsInCertificate")]
    public void BuildReconciliationResultIncludesVerifiedProductWriteReceiptsInCertificate()
    {
        var tenant = TenantId.New();
        var now = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var manifest = new BackupManifest(
            BackupId: Guid.CreateVersion7(),
            CapturedAtUtc: now,
            DeclaredScope: new RecoveryScope([tenant]),
            PostgresVersion: "18.0",
            ConsistencyWatermarkLsn: "0/16B3748",
            ExportedSnapshotId: "00000001-00000001-1",
            ActiveRecoveryEpoch: 1,
            TenantWatermarks: [new TenantAuditWatermark(tenant, 1, "head-hash", 1, "seal-hash", 1, 1)],
            Artifacts: [],
            CompletenessStatus: BackupCompletenessStatus.Complete,
            IsEligibleForActivation: true,
            CompletenessFindings: [],
            ManifestIntegritySeal: "sig");

        var outcomes = new List<ProductWriteReceiptReconciliationEntry>
        {
            new(tenant, "folio", "CrfRecord", "crf-1", 1, HasMatchingAuditTransition: true, Discrepancy: null),
            new(tenant, "allocate", "RandomizationAllocation", "[REDACTED]", 1, HasMatchingAuditTransition: true, Discrepancy: null),
        };

        var coverageStart = new DateTimeOffset(2026, 12, 15, 11, 30, 0, TimeSpan.Zero);
        var signer = new CliRecoverySigner(TestKey);
        var result = RecoverySharedLogic.BuildReconciliationResult(
            reportId: Guid.CreateVersion7(),
            manifest: manifest,
            candidateDigest: "cand-digest",
            reconciledAt: now.AddMinutes(1),
            actorId: "recovery-op@cadence.test",
            manifestSealValid: true,
            tenantSummaries: [new TenantReconciliationSummary(tenant, true, 1, 1, true, 1, 1, 0, null)],
            receiptOutcomes: [new ReceiptReconciliationEntry(tenant, "k-1", "Cmd", Guid.CreateVersion7(), 1, "h1", true, null)],
            versionOutcomes: [],
            blockingReasons: [],
            totalAuditEntries: 1,
            computeCertificateSignature: signer.ComputeCertificateSignature,
            schemaSummaries: null,
            productWriteReceiptOutcomes: outcomes,
            productWriteReceiptLedgerCoverageStartUtc: coverageStart);

        result.IsSuccess.Should().BeTrue();
        ReconciliationReport report = result.Value!;
        report.Status.Should().Be(ReconciliationStatus.Verified);
        report.Certificate.Should().NotBeNull();
        report.Certificate!.VerifiedReceipts.Should().Be(3, "1 kernel receipt + 2 verified product write receipts");
        report.ProductWriteReceiptOutcomes.Should().HaveCount(2);
        report.ProductWriteReceiptLedgerCoverageStartUtc.Should().Be(coverageStart);

        string markdown = CliRecoveryReconcilerService.RenderMarkdownReport(report);
        markdown.Should().Contain("## Product Write Receipt Reconciliation");
        markdown.Should().Contain("Product Write Receipt Ledger Coverage Start (UTC):");
        markdown.Should().Contain(coverageStart.UtcDateTime.ToString("O"));
        markdown.Should().Contain("`folio` | `CrfRecord` | `crf-1` | 1 | True |");
        markdown.Should().Contain("`allocate` | `[REDACTED]` | `[REDACTED]` | 1 | True |");
    }

    [Fact(DisplayName = "BuildReconciliationResult_BlocksAndWithholdsCertificate_WhenProductReceiptUnmatched")]
    public void BuildReconciliationResultBlocksAndWithholdsCertificateWhenProductReceiptUnmatched()
    {
        var tenant = TenantId.New();
        var now = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var manifest = new BackupManifest(
            BackupId: Guid.CreateVersion7(),
            CapturedAtUtc: now,
            DeclaredScope: new RecoveryScope([tenant]),
            PostgresVersion: "18.0",
            ConsistencyWatermarkLsn: "0/16B3748",
            ExportedSnapshotId: "00000001-00000001-1",
            ActiveRecoveryEpoch: 1,
            TenantWatermarks: [new TenantAuditWatermark(tenant, 1, "head-hash", 1, "seal-hash", 1, 1)],
            Artifacts: [],
            CompletenessStatus: BackupCompletenessStatus.Complete,
            IsEligibleForActivation: true,
            CompletenessFindings: [],
            ManifestIntegritySeal: "sig");

        var outcomes = new List<ProductWriteReceiptReconciliationEntry>
        {
            new(tenant, "allocate", "[REDACTED]", "[REDACTED]", 0, HasMatchingAuditTransition: false, Discrepancy: "RedactedBlindingAuthorityRequired"),
        };

        var signer = new CliRecoverySigner(TestKey);
        var result = RecoverySharedLogic.BuildReconciliationResult(
            reportId: Guid.CreateVersion7(),
            manifest: manifest,
            candidateDigest: "cand-digest",
            reconciledAt: now.AddMinutes(1),
            actorId: "recovery-op@cadence.test",
            manifestSealValid: true,
            tenantSummaries: [new TenantReconciliationSummary(tenant, true, 1, 1, true, 1, 1, 0, null)],
            receiptOutcomes: [],
            versionOutcomes: [],
            blockingReasons: ["Tenant product write receipts include blinded scope entries: RedactedBlindingAuthorityRequired."],
            totalAuditEntries: 1,
            computeCertificateSignature: signer.ComputeCertificateSignature,
            schemaSummaries: null,
            productWriteReceiptOutcomes: outcomes);

        result.IsSuccess.Should().BeTrue();
        ReconciliationReport report = result.Value!;
        report.Status.Should().Be(ReconciliationStatus.Blocked);
        report.Certificate.Should().BeNull();
        report.EligibleForActivation.Should().BeFalse();
        report.ProductWriteReceiptOutcomes.Should().ContainSingle(o => o.Discrepancy == "RedactedBlindingAuthorityRequired");
    }

    [Fact(DisplayName = "PlatformHostCompositionRoot_ResolvesProductWriteReceiptWriterAndReader")]
    public void PlatformHostCompositionRootResolvesProductWriteReceiptWriterAndReader()
    {
        using var host = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
            .UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey()
            .UseTestPostgresConnectionString()
            .UseSetting(SigTokenRetentionOptions.AuditRetentionFloorDaysEnvironmentVariable, "9125")
            .ConfigureTestServices(services => services.RemoveBackgroundHostedServices()));

        host.Services.GetService<IProductWriteReceiptWriter>().Should().NotBeNull(
            "Platform Host registers AddKernelPersistence alongside GxPModuleDbContext products and must resolve IProductWriteReceiptWriter");
        host.Services.GetService<IProductWriteReceiptReader>().Should().NotBeNull(
            "Platform Host must resolve IProductWriteReceiptReader for Host recovery reconciliation");
        host.Services.GetServices<IRecoverySchemaParticipant>().Should().NotBeEmpty();
    }

    [Fact(DisplayName = "ProductWriteReceiptWriterStartupCheck_FailsClosedInProductionWithoutWriter_AndPassesWithWriter")]
    public async Task ProductWriteReceiptWriterStartupCheckFailsClosedInProductionWithoutWriterAndPassesWithWriter()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IRecoverySchemaParticipant[] participants = [new StubSchemaParticipant("beacon")];

        var prodMissingWriter = new ProductWriteReceiptWriterStartupCheck(
            new StubHostEnvironment(Environments.Production),
            participants,
            receiptWriter: null);
        Func<Task> startMissing = () => prodMissingWriter.StartAsync(ct);
        await startMissing.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*beacon*IProductWriteReceiptWriter*");

        var prodWithWriter = new ProductWriteReceiptWriterStartupCheck(
            new StubHostEnvironment(Environments.Production),
            participants,
            receiptWriter: new NoOpReceiptWriter());
        await prodWithWriter.StartAsync(ct);

        var devMissingWriter = new ProductWriteReceiptWriterStartupCheck(
            new StubHostEnvironment(Environments.Development),
            participants,
            receiptWriter: null);
        await devMissingWriter.StartAsync(ct);
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Cadence.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubSchemaParticipant(string schemaName) : IRecoverySchemaParticipant
    {
        public string SchemaName => schemaName;

        public bool RequiresBlindingAuthority => false;

        public Task<SchemaAuditWatermark> CaptureWatermarkAsync(
            DbConnection connection,
            DbTransaction transaction,
            RecoveryCallerContext caller,
            TenantId tenantId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<RecoverySchemaReconciliationResult> ReconcileSchemaAsync(
            RecoveryCallerContext caller,
            TenantId tenantId,
            SchemaAuditWatermark? expectedWatermark,
            SignatureReceiptWatermark? expectedSignatureWatermark,
            IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditReferences,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ProductWriteReceiptReconciliationEntry>> ReconcileWriteReceiptsAsync(
            RecoveryCallerContext caller,
            TenantId tenantId,
            IReadOnlyList<ProductWriteReceipt> expectedReceipts,
            IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditReferences,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class NoOpReceiptWriter : IProductWriteReceiptWriter
    {
        public Task RecordReceiptsAsync(
            DbConnection connection,
            DbTransaction transaction,
            IReadOnlyList<ProductWriteReceipt> receipts,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
