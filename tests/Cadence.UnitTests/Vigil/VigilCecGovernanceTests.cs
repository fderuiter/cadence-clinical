using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Database;
using Cadence.Products.Vigil.CecAdjudication;
using Cadence.Products.Vigil.Contracts;
using Cadence.Products.Vigil.Endpoints;
using Cadence.Products.Vigil.Persistence;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

using Xunit;

namespace Cadence.UnitTests.Vigil;

public sealed class VigilCecGovernanceTests
{
    [Fact(DisplayName = "CecDecision_Sign_GeneratesSha256RecordDigestAndMetadata")]
    public void CecDecision_Sign_GeneratesSha256RecordDigestAndMetadata()
    {
        var tenantId = new ClinicalTenantId(Guid.Parse("44444444-5555-6666-7777-888888888888"));
        Guid dossierId = Guid.NewGuid();
        var request = new ChairAdjudication(
            FinalClassification: "MI",
            FinalSubtype: "Type 1",
            FinalOnsetDate: new DateOnly(2026, 2, 10),
            Rationale: "Troponin spike + ST elevation",
            SigningIntent: "CEC Chair Final Sign-Off",
            ExpectedVersionIndex: 1);

        CecDetermination determination = CecDecision.Sign(tenantId, dossierId, request, "chair-01", FakeClock.DefaultStart);

        determination.FinalClassification.Should().Be("MI");
        determination.FinalSubtype.Should().Be("Type 1");
        determination.SignerId.Should().Be("chair-01");
        determination.RecordDigest.Should().StartWith("sha256:");
        string hex = determination.RecordDigest["sha256:".Length..];
        hex.Should().HaveLength(64);
        hex.All(char.IsAsciiHexDigitLower).Should().BeTrue();
    }

    [Fact(DisplayName = "VigilEndpoints_CecSignatureAction_MatchesCanonicalCapability")]
    public void VigilEndpoints_CecSignatureAction_MatchesCanonicalCapability()
    {
        VigilEndpoints.CecSignatureAction.Should().Be("vigil.cec.chair_adjudicate");
    }

    [Fact(DisplayName = "VigilDbContext_SavingCecDossier_WritesMerkleChainedAuditLogEntries")]
    public async Task VigilDbContext_SavingCecDossier_WritesMerkleChainedAuditLogEntries()
    {
        var clock = new FakeClock();
        DbContextOptions<VigilDbContext> options = new DbContextOptionsBuilder<VigilDbContext>()
            .UseInMemoryDatabase($"VigilCecAudit_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "chair_user_1", clock))
            .Options;

        await using var context = new VigilDbContext(options);
        var tenantId = new ClinicalTenantId(Guid.Parse("55555555-6666-7777-8888-999999999999"));
        var dossier = new CecDossier
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            StudyKey = ClinicalStudyId.New(),
            SiteKey = ClinicalSiteId.New(),
            SafetyCaseId = Guid.NewGuid(),
            DossierCode = "CEC-001",
            MaskedSubjectCode = "SUBJ-MASKED-01",
            ReportedTerm = "Myocardial Infarction",
            ReportedOnsetDate = new DateOnly(2026, 1, 15),
            ReaderOneClassification = "MI",
            ReaderTwoClassification = "Non-MI",
            CreatedAt = clock.UtcNow.UtcDateTime,
            CreatedBy = "chair_user_1",
            ReasonForChange = "Stage CEC dossier for chair adjudication",
            VersionIndex = 1
        };

        context.CecDossiers.Add(dossier);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        dossier.DeterminationJson = "{\"classification\":\"ISCHEMIC_STROKE\"}";
        dossier.ReasonForChange = "Update determination for second audit link";
        dossier.VersionIndex++;
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        List<AuditLogEntry> logs = await context.AuditLogEntries.AsNoTracking()
            .Where(l => l.EntityName == nameof(CecDossier))
            .OrderBy(l => l.VersionIndex)
            .ToListAsync(TestContext.Current.CancellationToken);

        logs.Should().HaveCountGreaterThanOrEqualTo(2);
        logs.Should().OnlyContain(l => l.UserId == "chair_user_1");
        logs[0].BlockHash.Should().NotBeNullOrWhiteSpace();
        logs[1].PredecessorHash.Should().Be(logs[0].BlockHash);
    }
}
