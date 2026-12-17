using System;
using System.Collections.Generic;
using System.Security.Cryptography;

using Cadence.Cli.Services.Recovery;
using Cadence.Kernel;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Recovery;

using FluentAssertions;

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
            productWriteReceiptOutcomes: outcomes);

        result.IsSuccess.Should().BeTrue();
        ReconciliationReport report = result.Value!;
        report.Status.Should().Be(ReconciliationStatus.Verified);
        report.Certificate.Should().NotBeNull();
        report.Certificate!.VerifiedReceipts.Should().Be(3, "1 kernel receipt + 2 verified product write receipts");
        report.ProductWriteReceiptOutcomes.Should().HaveCount(2);

        string markdown = CliRecoveryReconcilerService.RenderMarkdownReport(report);
        markdown.Should().Contain("## Product Write Receipt Reconciliation");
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
}
