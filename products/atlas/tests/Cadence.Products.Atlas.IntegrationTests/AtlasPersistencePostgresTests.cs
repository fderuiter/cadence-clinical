using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Documents;
using Cadence.Security.Authentication;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.Products.Atlas.IntegrationTests;

/// <summary>
/// Live PostgreSQL integration tests proving all Atlas services persist durably to <c>atlas.*</c> tables
/// (including <c>atlas.atlas_essential_document_blobs</c>), survive fresh DbContext reloads, reject forged
/// client signatures on upload, enforce forced PostgreSQL tenant RLS under a non-superuser role
/// (<c>NOSUPERUSER NOBYPASSRLS</c>), fail closed on SHA-256 blob tampering, enforce DIA TMF completeness
/// in site greenlight, and persist single-use Part 11 signature tokens in <c>atlas.consumed_signature_tokens</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AtlasPersistencePostgresTests(AtlasPostgresFixture fixture)
    : IClassFixture<AtlasPostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-SSU-003")]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-SYS-003")]
    public async Task AllFourAtlasServices_PersistDurablyToPostgres_EnforceForcedTenantRls_AndPreventSigTokenReplay()
    {
        fixture.SkipIfUnavailable();
        string rlsConnectionString = fixture.RlsConnectionString!;

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();

        var piCallerA = new GxPCallerContext(
            "pi-pg-a",
            tenantA,
            new HashSet<string>(["principal_investigator", "cra", "ctm"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-PG-1"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-PG-1"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        byte[] fda1572Bytes = Encoding.UTF8.GetBytes("%PDF-1.7 Postgres FDA 1572 Durable Original Bytes");
        Guid filedDocumentId;
        string filedSha256;
        Guid scheduledVisitId;
        string certifiedToken;

        // 1. Persist data across all four Atlas services under Tenant A using the non-superuser RLS role.
        using (ServiceProvider writeSp = AtlasPostgresFixture.BuildServiceProvider(rlsConnectionString))
        using (IServiceScope writeScope = writeSp.CreateScope())
        using (writeScope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenantA.Value))
        using (writeScope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:atlas-postgres-test", "Atlas Postgres persistence verification"))
        {
            IAtlasDocumentService documents = writeScope.ServiceProvider.GetRequiredService<IAtlasDocumentService>();
            IAtlasDelegationService delegation = writeScope.ServiceProvider.GetRequiredService<IAtlasDelegationService>();
            IAtlasMonitoringService monitoring = writeScope.ServiceProvider.GetRequiredService<IAtlasMonitoringService>();
            IAtlasSiteStartupService startup = writeScope.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
            writeScope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>()
                .Grant(tenantA, piCallerA.ActorId, "folio.ecrf.enter", "SITE-PG-1");

            // Reject invalid DIA TMF code before persistence.
            Func<Task> invalidCodeAct = () => documents.FileDocumentAsync(
                piCallerA,
                new EssentialDocumentFilingRequest(
                    tenantA,
                    studyId,
                    siteId,
                    "99.99.99",
                    "Invalid DIA TMF Code",
                    "invalid.pdf",
                    "application/pdf",
                    Encoding.UTF8.GetBytes("%PDF-1.7 invalid"),
                    "Verify DIA TMF code rejection"),
                Ct);
            await invalidCodeAct.Should().ThrowAsync<ArgumentException>();

            // Reject client-asserted APPROVED status and signature fields on upload.
            Func<Task> forgedUploadAct = () => documents.FileDocumentAsync(
                piCallerA,
                new EssentialDocumentFilingRequest(
                    tenantA,
                    studyId,
                    siteId,
                    "05.02.01",
                    "Forged FDA 1572",
                    "fda-1572-forged.pdf",
                    "application/pdf",
                    fda1572Bytes,
                    "Attempt forged upload",
                    Status: "APPROVED",
                    Signer: "Dr. Spoofed PI",
                    SignedAtUtc: new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
                    SignatureReceiptId: "sig-forged-001"),
                Ct);
            await forgedUploadAct.Should().ThrowAsync<AtlasClientSignatureAssertionException>();

            // File 05.02.01 -> defaults to DRAFT with null signature fields.
            EssentialDocumentDescriptor draft1572 = await documents.FileDocumentAsync(
                piCallerA,
                new EssentialDocumentFilingRequest(
                    tenantA,
                    studyId,
                    siteId,
                    "05.02.01",
                    "Form FDA 1572",
                    "fda-1572-pg.pdf",
                    "application/pdf",
                    fda1572Bytes,
                    "Persist FDA 1572 in Postgres"),
                Ct);
            filedDocumentId = draft1572.DocumentId;
            filedSha256 = draft1572.Sha256Digest;
            draft1572.Status.Should().Be("DRAFT");
            draft1572.Signer.Should().BeNull();
            draft1572.SignedAtUtc.Should().BeNull();
            draft1572.SignatureReceiptId.Should().BeNull();
            draft1572.TmfZone.Should().Be(5);
            draft1572.TmfSection.Should().Be("05.02");
            draft1572.ArtifactName.Should().Be("FDA Form 1572");

            // Grant active DoA first so greenlight failure is strictly due to incomplete/draft essential documents.
            DoaPropagationReceipt doa = await delegation.GrantDelegationAsync(
                piCallerA,
                new DoaAssignmentRequest(
                    tenantA,
                    studyId,
                    siteId,
                    "crc-pg-a",
                    "folio.ecrf.enter",
                    "SITE-PG-1",
                    "Dr. Postgres PI",
                    "DELEGATE_SITE_DUTY",
                    "Persist DoA in Postgres"),
                Ct);
            doa.Status.Should().Be("Active");

            // Greenlight must reject draft/partial essential documents even when StudyCode/SiteCode are omitted.
            SiteGreenlightStatus incompleteEval = await startup.EvaluateGreenlightAsync(
                piCallerA,
                new SiteGreenlightRequest(
                    tenantA,
                    studyId,
                    siteId,
                    "US",
                    RegulatoryApproved: true,
                    ContractExecuted: true,
                    EssentialDocumentsFiled: true,
                    StaffDelegated: true,
                    TrainingComplete: true,
                    SupplyReady: true,
                    ReasonForChange: "Verify greenlight rejects draft and partial DIA TMF artifacts"),
                Ct);
            incompleteEval.CompletedFacetCount.Should().Be(5);
            incompleteEval.Status.Should().Be("Pending");
            incompleteEval.UnfulfilledFacets.Should().Contain(f =>
                f.StartsWith("EssentialDocumentsFiled", StringComparison.Ordinal)
                && f.Contains("05.02.01", StringComparison.Ordinal)
                && f.Contains("05.02.04", StringComparison.Ordinal));

            // Sign off 05.02.01 via server-verified Part 11 workflow using a distinct QC approver actor.
            GxPCallerContext qcApproverA = piCallerA with { ActorId = "qc-pg-approver" };
            EssentialDocumentDescriptor signed1572 = await documents.SignOffDocumentAsync(
                qcApproverA,
                tenantA,
                draft1572.DocumentId,
                "APPROVE_ESSENTIAL_DOCUMENT",
                "Approve FDA 1572 in Postgres",
                "Dr. Postgres QC Approver",
                "sig-doc-pg-001",
                expectedVersionIndex: 1,
                Ct);
            signed1572.Status.Should().Be("APPROVED");
            signed1572.VersionIndex.Should().Be(2);

            // File and sign off the remaining three required site DIA TMF artifacts (05.02.02-05.02.04).
            (string Code, string Title, string File)[] remainingDocs =
            [
                ("05.02.02", "Financial Disclosure", "fin-disclosure-pg.pdf"),
                ("05.02.03", "Principal Investigator CV", "pi-cv-pg.pdf"),
                ("05.02.04", "Medical License", "medical-license-pg.pdf"),
            ];
            for (int i = 0; i < remainingDocs.Length; i++)
            {
                (string code, string title, string file) = remainingDocs[i];
                EssentialDocumentDescriptor draft = await documents.FileDocumentAsync(
                    piCallerA,
                    new EssentialDocumentFilingRequest(
                        tenantA,
                        studyId,
                        siteId,
                        code,
                        title,
                        file,
                        "application/pdf",
                        Encoding.UTF8.GetBytes($"%PDF-1.7 Postgres {title}"),
                        $"Persist {title} in Postgres"),
                    Ct);
                await documents.SignOffDocumentAsync(
                    qcApproverA,
                    tenantA,
                    draft.DocumentId,
                    "APPROVE_ESSENTIAL_DOCUMENT",
                    $"Approve {title} in Postgres",
                    "Dr. Postgres QC Approver",
                    $"sig-doc-pg-00{i + 2}",
                    expectedVersionIndex: 1,
                    Ct);
            }

            MonitoringVisitSummary visit = await monitoring.ScheduleVisitAsync(
                piCallerA,
                new MonitoringVisitRequest(
                    tenantA,
                    studyId,
                    siteId,
                    "IMV",
                    "cra-pg-a",
                    new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
                    null,
                    "Persist monitoring visit in Postgres"),
                Ct);
            scheduledVisitId = visit.VisitId;

            var greenlightRequest = new SiteGreenlightRequest(
                tenantA,
                studyId,
                siteId,
                "US",
                RegulatoryApproved: true,
                ContractExecuted: true,
                EssentialDocumentsFiled: true,
                StaffDelegated: true,
                TrainingComplete: true,
                SupplyReady: true,
                ReasonForChange: "Persist certified greenlight in Postgres",
                StudyCode: "STUDY-PG-1",
                SiteCode: "SITE-PG-1");
            SiteGreenlightStatus evaluated = await startup.EvaluateGreenlightAsync(piCallerA, greenlightRequest, Ct);
            evaluated.CompletedFacetCount.Should().Be(6);
            SiteGreenlightStatus certified = await startup.CertifyGreenlightAsync(
                piCallerA,
                greenlightRequest with { ExpectedReadinessRevision = evaluated.ReadinessRevision },
                verifiedSignerDisplayName: "pi-pg-a",
                signatureReceiptId: "sig-pg-001",
                Ct);
            certified.IsGreenlit.Should().BeTrue();
            certifiedToken = certified.GreenlightToken!;
        }

        // 2. Reload from a brand new ServiceProvider + fresh AtlasDbContext to prove durable persistence of metadata AND binary blobs.
        using (ServiceProvider readSp = AtlasPostgresFixture.BuildServiceProvider(rlsConnectionString))
        using (IServiceScope readScope = readSp.CreateScope())
        using (readScope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenantA.Value))
        using (readScope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:atlas-postgres-test", "Atlas Postgres persistence verification"))
        {
            IAtlasSiteStartupService startup = readScope.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
            IAtlasMonitoringService monitoring = readScope.ServiceProvider.GetRequiredService<IAtlasMonitoringService>();
            IAtlasDocumentService documents = readScope.ServiceProvider.GetRequiredService<IAtlasDocumentService>();

            (EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)? reloadedDoc =
                await documents.RetrieveDocumentAsync(tenantA, filedDocumentId, Ct);
            reloadedDoc.Should().NotBeNull("essential document binary payload must survive fresh ServiceProvider reload");
            reloadedDoc!.Value.Payload.ContentBytes.Should().Equal(fda1572Bytes);
            reloadedDoc.Value.Payload.Sha256Digest.Should().Be(filedSha256);

            (EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)? crossTenantDoc =
                await documents.RetrieveDocumentAsync(tenantB, filedDocumentId, Ct);
            crossTenantDoc.Should().BeNull();

            AtlasFilingCompletenessReport completeness = await documents.EvaluateCompletenessAsync(
                tenantA, studyId, siteId, [], null, Ct);
            completeness.IsComplete.Should().BeTrue();
            completeness.PresentCount.Should().Be(4);

            EssentialDocumentSignatureEvidence? sigEvidence = await documents.GetVersionSignatureEvidenceAsync(
                tenantA, filedDocumentId, Ct);
            sigEvidence.Should().NotBeNull();
            sigEvidence!.IsSigned.Should().BeTrue();
            sigEvidence.VersionIndex.Should().Be(2);
            sigEvidence.Signer.Should().Be("Dr. Postgres QC Approver");
            sigEvidence.SignatureReceiptId.Should().Be("sig-doc-pg-001");
            sigEvidence.SignatureManifestation.Should().Contain($"doc={filedDocumentId:D}");
            sigEvidence.SignatureManifestation.Should().Contain($"sha256={filedSha256}");

            EssentialDocumentSignatureEvidence? crossTenantEvidence = await documents.GetVersionSignatureEvidenceAsync(
                tenantB, filedDocumentId, Ct);
            crossTenantEvidence.Should().BeNull();

            SiteGreenlightStatus? reloadedGreenlight = await startup.GetGreenlightStatusAsync(tenantA, studyId, siteId, Ct);
            reloadedGreenlight.Should().NotBeNull();
            reloadedGreenlight!.IsGreenlit.Should().BeTrue();
            reloadedGreenlight.GreenlightToken.Should().Be(certifiedToken);

            // Tenant B must not see Tenant A's greenlight record.
            SiteGreenlightStatus? crossTenantGreenlight = await startup.GetGreenlightStatusAsync(tenantB, studyId, siteId, Ct);
            crossTenantGreenlight.Should().BeNull();

            // Monitoring visit report update survives across fresh provider.
            MonitoringVisitSummary reported = await monitoring.FileVisitReportAsync(
                piCallerA,
                tenantA,
                scheduledVisitId,
                ["PostgreSQL durable finding verified"],
                "File report from fresh scope",
                Ct);
            reported.Status.Should().Be("Reported");
            reported.Findings.Should().ContainSingle();
        }

        // 3. Verify PostgreSQL forced RLS directly via SQL under Tenant A (visible) and Tenant B (hidden) on all five Atlas tables including blobs.
        await using (var rlsConn = new NpgsqlConnection(rlsConnectionString))
        {
            await rlsConn.OpenAsync(Ct);
            await using var txA = await rlsConn.BeginTransactionAsync(Ct);
            await using (var setTenantA = new NpgsqlCommand($"SELECT set_config('cadence.tenant_id', '{tenantA.Value:D}', true);", rlsConn, txA))
            {
                await setTenantA.ExecuteNonQueryAsync(Ct);
            }

            await using (var blobCountCmd = new NpgsqlCommand("SELECT COUNT(*) FROM atlas.\"atlas_essential_document_blobs\";", rlsConn, txA))
            {
                long blobCountA = (long)(await blobCountCmd.ExecuteScalarAsync(Ct))!;
                blobCountA.Should().Be(4, "Tenant A must see all four filed essential document blobs under forced RLS");
            }

            await txA.CommitAsync(Ct);

            await using var txB = await rlsConn.BeginTransactionAsync(Ct);
            await using (var setTenantB = new NpgsqlCommand($"SELECT set_config('cadence.tenant_id', '{tenantB.Value:D}', true);", rlsConn, txB))
            {
                await setTenantB.ExecuteNonQueryAsync(Ct);
            }

            string[] tables =
            [
                "atlas_site_greenlight_records",
                "atlas_doa_assignment_records",
                "atlas_monitoring_visit_records",
                "atlas_essential_document_records",
                "atlas_essential_document_blobs",
            ];

            foreach (string table in tables)
            {
                await using var countCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM atlas.\"{table}\";", rlsConn, txB);
                long count = (long)(await countCmd.ExecuteScalarAsync(Ct))!;
                count.Should().Be(0, $"PostgreSQL forced RLS must hide Tenant A rows in atlas.{table} from Tenant B");
            }

            await txB.CommitAsync(Ct);
        }

        // 4. Tamper with stored bytes in PostgreSQL and prove retrieval fails closed on SHA-256 verification.
        await using (var tamperConn = new NpgsqlConnection(rlsConnectionString))
        {
            await tamperConn.OpenAsync(Ct);
            await using var tx = await tamperConn.BeginTransactionAsync(Ct);
            await using (var setTenant = new NpgsqlCommand($"SELECT set_config('cadence.tenant_id', '{tenantA.Value:D}', true);", tamperConn, tx))
            {
                await setTenant.ExecuteNonQueryAsync(Ct);
            }

            await using var tamperCmd = new NpgsqlCommand(
                "UPDATE atlas.atlas_essential_document_blobs SET \"ContentBytes\" = E'\\\\xDEADBEEF' WHERE document_id = @docId;",
                tamperConn,
                tx);
            tamperCmd.Parameters.AddWithValue("docId", filedDocumentId);
            (await tamperCmd.ExecuteNonQueryAsync(Ct)).Should().Be(1);
            await tx.CommitAsync(Ct);
        }

        using (ServiceProvider tamperSp = AtlasPostgresFixture.BuildServiceProvider(rlsConnectionString))
        using (IServiceScope tamperScope = tamperSp.CreateScope())
        using (tamperScope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenantA.Value))
        {
            IAtlasDocumentService documents = tamperScope.ServiceProvider.GetRequiredService<IAtlasDocumentService>();
            Func<Task> retrieveTamperedAct = () => documents.RetrieveDocumentAsync(tenantA, filedDocumentId, Ct);
            await retrieveTamperedAct.Should().ThrowAsync<InvalidOperationException>(
                "tampered blob bytes must fail closed on SHA-256 integrity verification");
        }

        // 5. Verify single-use Part 11 signature token replay protection in atlas.consumed_signature_tokens.
        using (ServiceProvider sigSp = AtlasPostgresFixture.BuildServiceProvider(rlsConnectionString))
        using (IServiceScope sigScope = sigSp.CreateScope())
        {
            ISigTokenUseStore tokenStore = sigScope.ServiceProvider.GetRequiredService<ISigTokenUseStore>();
            string jti = $"jti-pg-{Guid.NewGuid():N}";
            DateTimeOffset retainUntil = Cadence.Kernel.Time.SystemClock.Instance.UtcNow.AddHours(1);

            bool firstConsume = await tokenStore.TryRecordFirstUseAsync(jti, retainUntil, Ct);
            bool replayConsume = await tokenStore.TryRecordFirstUseAsync(jti, retainUntil, Ct);

            firstConsume.Should().BeTrue();
            replayConsume.Should().BeFalse("replayed jti must be rejected by atlas.consumed_signature_tokens");
        }

        filedDocumentId.Should().NotBeEmpty();
    }
}
