using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Host.Onboarding;
using Cadence.Kernel.References;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Domain and role-catalog unit tests for <c>CORE-FEAT-706</c> (study withdrawal, legal-hold retention metadata,
/// deterministic signable content hashing, and <c>protocol.withdraw</c> capability wiring).
/// </summary>
public sealed class StudyWithdrawalTests
{
    [Fact(DisplayName = "Study_Withdraw_TransitionsToWithdrawnWithLegalHoldAndClockTimestamp")]
    public void StudyWithdrawTransitionsToWithdrawnWithLegalHoldAndClockTimestamp()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 10, 14, 30, 0, TimeSpan.Zero));
        var study = new Study(
            StudyId.New(),
            TenantId.New(),
            OrganizationId.New(),
            "CADENCE-706",
            "Cardiovascular Outcomes Trial",
            "Phase 3",
            "custodian@cadence.test",
            "Initial study registration");

        var initialHash = study.ContentHash;
        var attestationId = AttestationId.New();
        var retentionUntil = clock.UtcNow.AddYears(25);

        var error = study.Withdraw(
            attestationId,
            clock.UtcNow,
            "Sponsor regulatory termination",
            legalHoldActive: true,
            retentionPolicy: "EU-CTR-25Y",
            retentionUntil: retentionUntil);

        error.Should().BeNull();
        study.IsActive.Should().BeFalse();
        study.Status.Should().Be(StudyStatus.Withdrawn);
        study.WithdrawnAt.Should().Be(clock.UtcNow);
        study.WithdrawalReason.Should().Be("Sponsor regulatory termination");
        study.WithdrawalAttestationId.Should().Be(attestationId);
        study.LegalHoldActive.Should().BeTrue();
        study.RetentionPolicy.Should().Be("EU-CTR-25Y");
        study.RetentionUntil.Should().Be(retentionUntil);
        study.ContentHash.Should().NotBe(initialHash, "withdrawing a study changes its signable content hash");
        study.SignableTarget.Kind.Should().Be(NodeKinds.Study);
        study.SignableTarget.Id.Should().Be(study.Id.Value);
    }

    [Fact(DisplayName = "Study_Withdraw_AppliesDefaultRetentionPolicyAndRejectsInvalidInputs")]
    public void StudyWithdrawAppliesDefaultRetentionPolicyAndRejectsInvalidInputs()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero));
        var study = new Study(
            StudyId.New(),
            TenantId.New(),
            OrganizationId.New(),
            "CADENCE-706B",
            "Oncology Biomarker Trial",
            "Phase 2",
            "custodian@cadence.test",
            "Initial study registration");

        study.Withdraw(AttestationId.Empty, clock.UtcNow, "Valid reason")
            .Should().Be(StudyErrors.AttestationRejected);
        study.Withdraw(AttestationId.New(), clock.UtcNow, "   ")
            .Should().Be(KernelErrors.ReasonForChangeRequired);
        study.Withdraw(AttestationId.New(), clock.UtcNow, "Valid reason", retentionUntil: clock.UtcNow.AddDays(-1))
            .Should().Be(StudyErrors.RetentionPolicyInvalid);
        study.Withdraw(AttestationId.New(), clock.UtcNow, "Valid reason", retentionPolicy: new string('X', 129))
            .Should().Be(StudyErrors.RetentionPolicyInvalid);

        var attestationId = AttestationId.New();
        study.Withdraw(attestationId, clock.UtcNow, "Completed early")
            .Should().BeNull();
        study.RetentionPolicy.Should().Be(StudyContentHash.DefaultRetentionPolicy);
        study.LegalHoldActive.Should().BeTrue();

        study.Withdraw(AttestationId.New(), clock.UtcNow.AddMinutes(5), "Duplicate withdrawal")
            .Should().Be(StudyErrors.AlreadyWithdrawn);
    }

    [Fact(DisplayName = "RoleCatalogs_IncludeProtocolWithdrawInDemoDesignerAndSponsorAdmin")]
    public void RoleCatalogsIncludeProtocolWithdrawInDemoDesignerAndSponsorAdmin()
    {
        var sponsorAdminField = typeof(TrialOnboardingService)
            .GetField("SponsorAdminCapabilities", BindingFlags.NonPublic | BindingFlags.Static);
        sponsorAdminField.Should().NotBeNull();
        var sponsorAdminCaps = (string[])sponsorAdminField!.GetValue(null)!;
        sponsorAdminCaps.Should().Contain("protocol.withdraw");

        var repoRoot = LocateRepoRoot();
        var seedPath = Path.Combine(repoRoot, "packages", "demo-fixtures", "demo-seed.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(seedPath));
        var designer = doc.RootElement
            .GetProperty("roles")
            .EnumerateArray()
            .Single(r => r.GetProperty("code").GetString() == "DEMO_DESIGNER");
        var caps = designer
            .GetProperty("capabilities")
            .EnumerateArray()
            .Select(c => c.GetString())
            .ToList();

        caps.Should().Contain("protocol.withdraw");
    }

    private static string LocateRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Cadence.slnx")))
        {
            dir = dir.Parent;
        }

        dir.Should().NotBeNull("repository root containing Cadence.slnx must be reachable from test output");
        return dir!.FullName;
    }
}
