using System;
using System.Collections.Generic;
using System.Text.Json;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Vigil.CecAdjudication;
using Cadence.Products.Vigil.Contracts;
using Cadence.Products.Vigil.SaeReconciliation;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Vigil;

public sealed class VigilClinicalEvidenceTests
{
    [Fact]
    [KernelRule("K-AUTH-4")]
    public void CecDecision_BindsVerifiedSignerRevisionIntentAndTime()
    {
        ClinicalTenantId tenant = ClinicalTenantId.New();
        Guid dossier = Guid.CreateVersion7();
        DateTimeOffset signedAt = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        var request = new ChairAdjudication("Confirmed", null, new DateOnly(2026, 11, 29), "Tie-breaker review", "I finalize this determination", 1);
        CecDetermination decision = CecDecision.Sign(tenant, dossier, request, "verified-chair", signedAt);

        decision.SignerId.Should().Be("verified-chair");
        decision.SigningIntent.Should().Be(request.SigningIntent);
        decision.SignedAtUtc.Should().Be(signedAt);
        decision.RecordDigest.Should().StartWith("sha256:").And.HaveLength(71);
        CecDecision.Sign(tenant, dossier, request, "verified-chair", signedAt).Should().Be(decision);
        CecDecision.Sign(tenant, dossier, request with { ExpectedVersionIndex = 2 }, "verified-chair", signedAt)
            .RecordDigest.Should().NotBe(decision.RecordDigest);
        CecDecision.Sign(tenant, dossier, request with { SigningIntent = "Other" }, "verified-chair", signedAt)
            .RecordDigest.Should().NotBe(decision.RecordDigest);
        CecDecision.Sign(tenant, dossier, request, "another-chair", signedAt).RecordDigest.Should().NotBe(decision.RecordDigest);
        CecDecision.Sign(tenant, dossier, request, "verified-chair", signedAt.AddSeconds(1)).RecordDigest.Should().NotBe(decision.RecordDigest);
        string json = JsonSerializer.Serialize(new CecDossierSummary("dossier", "mask", "term", request.FinalOnsetDate,
            "FINALIZED_BY_CHAIR", 2, decision));
        json.Should().NotContain("TreatmentArm").And.NotContain("ParticipantKey").And.NotContain("SiteKey");
    }

    [Fact]
    [KernelRule("K-PROV-2")]
    public void SaeComparison_UsesOnlyFolioContractAndReturnsDiscrepantFieldIdentifiers()
    {
        Guid caseId = Guid.CreateVersion7();
        var safetyCase = new SafetyCaseSummary(caseId, "EVT-1", "Observed term", new DateOnly(2026, 11, 30), true);
        var observations = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AE_TERM"] = " observed term ",
            ["AE_ONSET_DATE"] = "2026-11-29",
            ["AE_SERIOUS"] = "true",
            ["UNRELATED_FIELD"] = "must not leak",
        };
        var form = new FolioFormSummary(Guid.CreateVersion7(), ClinicalTenantId.New(), ClinicalStudyId.New(),
            ClinicalSiteId.New(), ClinicalParticipantId.New(), "VISIT-1", "SAE", "Signed", observations, "signature",
            "audit-hash", 3, DateTimeOffset.UnixEpoch);

        SaeFieldComparison.Compare(form, safetyCase).Should().Equal(new SaeDiscrepancy("AE_ONSET_DATE"));
        SaeFieldComparison.Version.Should().Be("sae-field-compare/v1");
    }
}
