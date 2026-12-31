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
using Cadence.Security.Authentication;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.Products.Atlas.IntegrationTests;

/// <summary>
/// Live PostgreSQL integration tests proving all four Atlas services persist durably to <c>atlas.*</c> tables,
/// survive fresh DbContext reloads, enforce forced PostgreSQL tenant RLS under a non-superuser role
/// (<c>NOSUPERUSER NOBYPASSRLS</c>), and persist single-use Part 11 signature tokens in
/// <c>atlas.consumed_signature_tokens</c>.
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
            new HashSet<string>(["SITE-PG-1", siteId.Value.ToString()], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-PG-1", studyId.Value.ToString()], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        Guid filedDocumentId;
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

            EssentialDocumentDescriptor doc = await documents.FileDocumentAsync(
                piCallerA,
                new EssentialDocumentFilingRequest(
                    tenantA,
                    studyId,
                    siteId,
                    "05.02.01",
                    "Form FDA 1572",
                    "fda-1572-pg.pdf",
                    "application/pdf",
                    Encoding.UTF8.GetBytes("%PDF-1.7 Postgres FDA 1572"),
                    "Persist FDA 1572 in Postgres",
                    Status: "APPROVED",
                    Signer: "Dr. Postgres PI",
                    SignedAtUtc: new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
                    SignatureReceiptId: "sig-doc-pg-001",
                    SignatureManifestation: "Signed by Dr. Postgres PI for Postgres RLS test"),
                Ct);
            filedDocumentId = doc.DocumentId;
            doc.TmfZone.Should().Be(5);
            doc.TmfSection.Should().Be("05.02");
            doc.ArtifactName.Should().Be("FDA Form 1572");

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
            SiteGreenlightStatus certified = await startup.CertifyGreenlightAsync(
                piCallerA,
                greenlightRequest with { ExpectedReadinessRevision = evaluated.ReadinessRevision },
                verifiedSignerDisplayName: "pi-pg-a",
                signatureReceiptId: "sig-pg-001",
                Ct);
            certified.IsGreenlit.Should().BeTrue();
            certifiedToken = certified.GreenlightToken!;
        }

        // 2. Reload from a brand new ServiceProvider + fresh AtlasDbContext to prove durable persistence.
        using (ServiceProvider readSp = AtlasPostgresFixture.BuildServiceProvider(rlsConnectionString))
        using (IServiceScope readScope = readSp.CreateScope())
        using (readScope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenantA.Value))
        using (readScope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:atlas-postgres-test", "Atlas Postgres persistence verification"))
        {
            IAtlasSiteStartupService startup = readScope.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
            IAtlasMonitoringService monitoring = readScope.ServiceProvider.GetRequiredService<IAtlasMonitoringService>();
            IAtlasDocumentService documents = readScope.ServiceProvider.GetRequiredService<IAtlasDocumentService>();

            AtlasFilingCompletenessReport completeness = await documents.EvaluateCompletenessAsync(
                tenantA, studyId, siteId, ["05.02.01", "05.02.02"], null, Ct);
            completeness.IsComplete.Should().BeFalse();
            completeness.PresentCount.Should().Be(1);
            completeness.PresentArtifacts.Should().Equal("FDA Form 1572");
            completeness.MissingArtifacts.Should().Equal("Financial Disclosure");

            EssentialDocumentSignatureEvidence? sigEvidence = await documents.GetVersionSignatureEvidenceAsync(
                tenantA, filedDocumentId, Ct);
            sigEvidence.Should().NotBeNull();
            sigEvidence!.IsSigned.Should().BeTrue();
            sigEvidence.Signer.Should().Be("Dr. Postgres PI");
            sigEvidence.SignatureReceiptId.Should().Be("sig-doc-pg-001");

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
                piCallerA.ActorId,
                "sig-monitoring-pg-001",
                expectedVersionIndex: null,
                Ct);
            reported.Status.Should().Be("Reported");
            reported.Findings.Should().ContainSingle();
        }

        // 3. Verify PostgreSQL forced RLS directly via SQL under Tenant B on all four Atlas tables.
        await using (var rlsConn = new NpgsqlConnection(rlsConnectionString))
        {
            await rlsConn.OpenAsync(Ct);
            await using var tx = await rlsConn.BeginTransactionAsync(Ct);
            await using (var setTenant = new NpgsqlCommand($"SELECT set_config('app.current_tenant_id', '{tenantB.Value:D}', true);", rlsConn, tx))
            {
                await setTenant.ExecuteNonQueryAsync(Ct);
            }

            string[] tables =
            [
                "atlas_site_greenlight_records",
                "atlas_doa_assignment_records",
                "atlas_monitoring_visit_records",
                "atlas_essential_document_records",
            ];

            foreach (string table in tables)
            {
                await using var countCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM atlas.\"{table}\";", rlsConn, tx);
                long count = (long)(await countCmd.ExecuteScalarAsync(Ct))!;
                count.Should().Be(0, $"PostgreSQL forced RLS must hide Tenant A rows in atlas.{table} from Tenant B");
            }

            await tx.CommitAsync(Ct);
        }

        // 4. Verify single-use Part 11 signature token replay protection in atlas.consumed_signature_tokens.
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
