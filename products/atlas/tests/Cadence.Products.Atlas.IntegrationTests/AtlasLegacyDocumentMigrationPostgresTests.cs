using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.Products.Atlas.IntegrationTests;

/// <summary>
/// Live PostgreSQL migration upgrade test proving that applying
/// <c>20270102065432_AddAtlasEssentialDocumentBlobStorageAndDraftDefault</c> on top of an existing
/// database at <c>20261215025200_AddAtlasDoaKernelGrantId</c> downgrades every pre-existing
/// unverified <c>APPROVED</c> row (both unsigned and client-typed-receipt rows) to
/// <c>LEGACY_UNVERIFIED</c>, clears unverified signature fields, appends valid Merkle-chained audit
/// entries, excludes them from DIA TMF completeness, and causes site greenlight to report them as missing.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AtlasLegacyDocumentMigrationPostgresTests(AtlasPostgresFixture fixture)
    : IClassFixture<AtlasPostgresFixture>
{
    private const string PreviousMigrationId = "20261215025200_AddAtlasDoaKernelGrantId";
    private const string TargetMigrationId = "20270102065432_AddAtlasEssentialDocumentBlobStorageAndDraftDefault";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-SSU-003")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task UpgradeFromPreviousMigration_DowngradesLegacyApprovedAndClientSignedRows_AuditsChanges_AndBlocksGreenlight()
    {
        fixture.SkipIfUnavailable();
        string baseAdminConnectionString = fixture.AdminDatabaseConnectionString!;

        string tempDbName = $"atlas_mig_{Guid.NewGuid():N}";
        var adminBuilder = new NpgsqlConnectionStringBuilder(baseAdminConnectionString);
        string serverDb = adminBuilder.Database ?? "postgres";
        var maintenanceBuilder = new NpgsqlConnectionStringBuilder(baseAdminConnectionString) { Database = serverDb };
        var tempDbBuilder = new NpgsqlConnectionStringBuilder(baseAdminConnectionString) { Database = tempDbName };

        await using (var maintenanceConn = new NpgsqlConnection(maintenanceBuilder.ConnectionString))
        {
            await maintenanceConn.OpenAsync(Ct);
            await using var createCmd = new NpgsqlCommand($"""CREATE DATABASE "{tempDbName}" """, maintenanceConn);
            await createCmd.ExecuteNonQueryAsync(Ct);
        }

        try
        {
            await using (var bootstrapConn = new NpgsqlConnection(tempDbBuilder.ConnectionString))
            {
                await bootstrapConn.OpenAsync(Ct);
                await using var bootstrapCmd = new NpgsqlCommand(
                    StandaloneTenantIsolationSql.BootstrapKernelTenantFunctionSql,
                    bootstrapConn);
                await bootstrapCmd.ExecuteNonQueryAsync(Ct);
            }

            DbContextOptions<AtlasDbContext> dbOptions = new DbContextOptionsBuilder<AtlasDbContext>()
                .UseNpgsql(
                    tempDbBuilder.ConnectionString,
                    npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AtlasDbContext.AtlasSchemaName))
                .Options;

            // 1. Migrate ONLY to the previous migration (before blob storage + DRAFT default).
            await using (var preMigDb = new AtlasDbContext(dbOptions))
            {
                IMigrator migrator = preMigDb.Database.GetService<IMigrator>();
                await migrator.MigrateAsync(PreviousMigrationId, Ct);
            }

            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalSiteId siteId = ClinicalSiteId.New();
            Guid unsignedDocId = Guid.CreateVersion7();
            Guid clientSignedDocId = Guid.CreateVersion7();
            DateTimeOffset seededAtUtc = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

            // 2. Seed at the previous migration:
            //    (a) an existing genesis audit entry for AtlasEssentialDocumentRecord (to verify Merkle chaining),
            //    (b) one APPROVED unsigned essential document (05.02.01 FDA Form 1572),
            //    (c) one APPROVED row with client-typed Signer, SignedAtUtc, and SignatureReceiptId (05.02.02 Financial Disclosure).
            await using (var seedConn = new NpgsqlConnection(tempDbBuilder.ConnectionString))
            {
                await seedConn.OpenAsync(Ct);
                await using NpgsqlTransaction tx = await seedConn.BeginTransactionAsync(Ct);

                await using (var setTenant = new NpgsqlCommand(
                    $"SELECT set_config('{StandaloneTenantIsolationSql.TenantSetting}', @tid, true)",
                    seedConn,
                    tx))
                {
                    setTenant.Parameters.AddWithValue("tid", tenantId.Value.ToString("D"));
                    await setTenant.ExecuteNonQueryAsync(Ct);
                }

                DateTime genesisTs = AuditLogEntry.NormalizeTimestamp(seededAtUtc.UtcDateTime);
                const string genesisChangesJson = "{\"seeded\":true}";
                string genesisBlockHash = AuditLogEntry.ComputeBlockHash(
                    "AtlasEssentialDocumentRecord",
                    unsignedDocId.ToString("D"),
                    "FILE_ESSENTIAL_DOCUMENT",
                    genesisTs,
                    "legacy-uploader",
                    1L,
                    genesisChangesJson,
                    AuditLogEntry.GenesisPredecessorHash);

                await using (var insertAudit = new NpgsqlCommand(
                    """
                    INSERT INTO atlas.audit_log_entries (
                        "Id", tenant_id, "EntityName", "EntityId", "Action", "Timestamp",
                        "UserId", "ReasonForChange", "VersionIndex", "ChangesJson", "PredecessorHash", "BlockHash"
                    ) VALUES (
                        @id, @tid, 'AtlasEssentialDocumentRecord', @eid, 'FILE_ESSENTIAL_DOCUMENT', @ts,
                        'legacy-uploader', 'Legacy upload before Part 11 sign-off', 1, @changes, '', @hash
                    )
                    """,
                    seedConn,
                    tx))
                {
                    insertAudit.Parameters.AddWithValue("id", Guid.CreateVersion7());
                    insertAudit.Parameters.AddWithValue("tid", tenantId.Value);
                    insertAudit.Parameters.AddWithValue("eid", unsignedDocId.ToString("D"));
                    insertAudit.Parameters.AddWithValue("ts", genesisTs);
                    insertAudit.Parameters.AddWithValue("changes", genesisChangesJson);
                    insertAudit.Parameters.AddWithValue("hash", genesisBlockHash);
                    await insertAudit.ExecuteNonQueryAsync(Ct);
                }

                await using (var insertUnsigned = new NpgsqlCommand(
                    """
                    INSERT INTO atlas.atlas_essential_document_records (
                        "Id", tenant_id, study_key, site_key, "TmfZoneCode", "TmfZone", "TmfSection", "ArtifactName",
                        "Status", "Title", "FileName", "ContentType", "SizeBytes", "Sha256Digest", "StorageKey",
                        "AuditBlockHash", "Signer", "SignedAtUtc", "SignatureReceiptId", "SignatureManifestation",
                        "FiledAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex"
                    ) VALUES (
                        @id, @tid, @study, @site, '05.02.01', 5, '05.02', 'FDA Form 1572',
                        'APPROVED', 'Legacy Unsigned 1572', 'legacy-1572.pdf', 'application/pdf', 128, 'deadbeef', 'legacy/key-1',
                        @hash, NULL, NULL, NULL, NULL,
                        @filedAt, @createdAt, 'legacy-uploader', 'Legacy filing', 1
                    )
                    """,
                    seedConn,
                    tx))
                {
                    insertUnsigned.Parameters.AddWithValue("id", unsignedDocId);
                    insertUnsigned.Parameters.AddWithValue("tid", tenantId.Value);
                    insertUnsigned.Parameters.AddWithValue("study", studyId.Value);
                    insertUnsigned.Parameters.AddWithValue("site", siteId.Value);
                    insertUnsigned.Parameters.AddWithValue("hash", genesisBlockHash);
                    insertUnsigned.Parameters.AddWithValue("filedAt", seededAtUtc);
                    insertUnsigned.Parameters.AddWithValue("createdAt", seededAtUtc.UtcDateTime);
                    await insertUnsigned.ExecuteNonQueryAsync(Ct);
                }

                await using (var insertClientSigned = new NpgsqlCommand(
                    """
                    INSERT INTO atlas.atlas_essential_document_records (
                        "Id", tenant_id, study_key, site_key, "TmfZoneCode", "TmfZone", "TmfSection", "ArtifactName",
                        "Status", "Title", "FileName", "ContentType", "SizeBytes", "Sha256Digest", "StorageKey",
                        "AuditBlockHash", "Signer", "SignedAtUtc", "SignatureReceiptId", "SignatureManifestation",
                        "FiledAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex"
                    ) VALUES (
                        @id, @tid, @study, @site, '05.02.02', 5, '05.02', 'Financial Disclosure',
                        'APPROVED', 'Legacy Client-Signed Financial Disclosure', 'legacy-fin.pdf', 'application/pdf', 256, 'cafebabe', 'legacy/key-2',
                        @hash, 'Client Typed PI', @signedAt, 'client-typed-receipt-001', 'Client Typed PI | APPROVE',
                        @filedAt, @createdAt, 'legacy-uploader', 'Legacy filing with client-typed receipt', 1
                    )
                    """,
                    seedConn,
                    tx))
                {
                    insertClientSigned.Parameters.AddWithValue("id", clientSignedDocId);
                    insertClientSigned.Parameters.AddWithValue("tid", tenantId.Value);
                    insertClientSigned.Parameters.AddWithValue("study", studyId.Value);
                    insertClientSigned.Parameters.AddWithValue("site", siteId.Value);
                    insertClientSigned.Parameters.AddWithValue("hash", genesisBlockHash);
                    insertClientSigned.Parameters.AddWithValue("signedAt", seededAtUtc);
                    insertClientSigned.Parameters.AddWithValue("filedAt", seededAtUtc.AddMinutes(1));
                    insertClientSigned.Parameters.AddWithValue("createdAt", seededAtUtc.AddMinutes(1).UtcDateTime);
                    await insertClientSigned.ExecuteNonQueryAsync(Ct);
                }

                await tx.CommitAsync(Ct);
            }

            // 3. Apply the target migration (AddAtlasEssentialDocumentBlobStorageAndDraftDefault).
            await using (var upgradeDb = new AtlasDbContext(dbOptions))
            {
                IMigrator migrator = upgradeDb.Database.GetService<IMigrator>();
                await migrator.MigrateAsync(TargetMigrationId, Ct);
            }

            // 4. Verify via Atlas services that both rows are downgraded, signature fields cleared,
            //    Merkle audit chain is valid, completeness excludes both, and greenlight names them missing.
            using ServiceProvider sp = AtlasPostgresFixture.BuildServiceProvider(tempDbBuilder.ConnectionString);
            using IServiceScope scope = sp.CreateScope();
            using IDisposable tenantBind = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenantId.Value);
            using IDisposable auditBind = scope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:atlas-mig-verify", "Verify legacy migration downgrade");

            IAtlasDocumentService documents = scope.ServiceProvider.GetRequiredService<IAtlasDocumentService>();
            IAtlasSiteStartupService startup = scope.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
            IGxPMerkleAuditService<AtlasDbContext> auditService = scope.ServiceProvider.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();

            EssentialDocumentDescriptor? upgradedUnsigned = await documents.RetrieveDocumentMetadataAsync(tenantId, unsignedDocId, Ct);
            EssentialDocumentDescriptor? upgradedClientSigned = await documents.RetrieveDocumentMetadataAsync(tenantId, clientSignedDocId, Ct);

            upgradedUnsigned.Should().NotBeNull();
            upgradedUnsigned!.Status.Should().Be("LEGACY_UNVERIFIED");
            upgradedUnsigned.VersionIndex.Should().Be(2);
            upgradedUnsigned.Signer.Should().BeNull();
            upgradedUnsigned.SignedAtUtc.Should().BeNull();
            upgradedUnsigned.SignatureReceiptId.Should().BeNull();
            upgradedUnsigned.SignatureManifestation.Should().BeNull();

            upgradedClientSigned.Should().NotBeNull();
            upgradedClientSigned!.Status.Should().Be("LEGACY_UNVERIFIED");
            upgradedClientSigned.VersionIndex.Should().Be(2);
            upgradedClientSigned.Signer.Should().BeNull();
            upgradedClientSigned.SignedAtUtc.Should().BeNull();
            upgradedClientSigned.SignatureReceiptId.Should().BeNull();
            upgradedClientSigned.SignatureManifestation.Should().BeNull();

            // Audit chain must remain cryptographically intact and include both migration downgrade entries.
            GxPAuditVerificationResult chainVerification = await auditService.VerifyChainAsync(
                tenantId,
                "AtlasEssentialDocumentRecord",
                Ct);
            chainVerification.IsValid.Should().BeTrue(chainVerification.FailureReason);
            chainVerification.VerifiedCount.Should().Be(3);

            IReadOnlyList<GxPAuditChainEntry> auditEntries = await auditService.GetChainAsync(
                tenantId,
                "AtlasEssentialDocumentRecord",
                Ct);
            auditEntries.Where(static e => e.Action == "MIGRATE_DOWNGRADE_LEGACY_UNVERIFIED_DOCUMENT")
                .Select(static e => e.EntityKey)
                .Should().BeEquivalentTo(unsignedDocId.ToString("D"), clientSignedDocId.ToString("D"));

            // Neither legacy row may count toward DIA TMF completeness.
            AtlasFilingCompletenessReport completeness = await documents.EvaluateCompletenessAsync(
                tenantId,
                studyId,
                siteId,
                [],
                cutoffUtc: null,
                Ct);
            completeness.IsComplete.Should().BeFalse();
            completeness.PresentCount.Should().Be(0);
            completeness.MissingArtifacts.Should().Contain(["FDA Form 1572", "Financial Disclosure"]);

            // Greenlight must reject EssentialDocumentsFiled and name both missing DIA TMF artifacts.
            var caller = new GxPCallerContext(
                "ctm-mig-verify",
                tenantId,
                new HashSet<string>(["ctm"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["SITE-MIG-1"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["STUDY-MIG-1"], StringComparer.OrdinalIgnoreCase),
                false,
                null);
            SiteGreenlightStatus greenlight = await startup.EvaluateGreenlightAsync(
                caller,
                new SiteGreenlightRequest(
                    tenantId,
                    studyId,
                    siteId,
                    "US",
                    RegulatoryApproved: true,
                    ContractExecuted: true,
                    EssentialDocumentsFiled: true,
                    StaffDelegated: false,
                    TrainingComplete: true,
                    SupplyReady: true,
                    ReasonForChange: "Verify greenlight names legacy unverified documents as missing"),
                Ct);
            greenlight.IsGreenlit.Should().BeFalse();
            greenlight.Status.Should().Be("Pending");
            greenlight.UnfulfilledFacets.Should().Contain(f =>
                f.StartsWith("EssentialDocumentsFiled", StringComparison.Ordinal)
                && f.Contains("05.02.01 (FDA Form 1572)", StringComparison.Ordinal)
                && f.Contains("05.02.02 (Financial Disclosure)", StringComparison.Ordinal));
        }
        finally
        {
            await using var cleanupConn = new NpgsqlConnection(maintenanceBuilder.ConnectionString);
            await cleanupConn.OpenAsync(Ct);
            await using var dropCmd = new NpgsqlCommand($"""DROP DATABASE IF EXISTS "{tempDbName}" WITH (FORCE)""", cleanupConn);
            await dropCmd.ExecuteNonQueryAsync(Ct);
        }
    }
}
