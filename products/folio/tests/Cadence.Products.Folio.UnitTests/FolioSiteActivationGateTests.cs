using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel.Execution;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Subjects;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Folio.UnitTests;

public sealed class FolioSiteActivationGateTests
{
    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-XS-2")]
    public async Task GxPEnrollmentAndFolioSync_RefuseInactiveSite_AndSucceedOnceActivated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var gate = new ToggleableSiteActivationGate { IsActivated = false };
        using ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddScoped<ISiteActivationGate>(_ => gate)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        IGxPEnrollmentService coreEnrollment = sp.GetRequiredService<IGxPEnrollmentService>();
        var folioSync = new FolioEnrollmentSyncService(coreEnrollment);

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        GxPCallerContext caller = new(
            "crc-site-01",
            tenantKey,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        // 1. Screening through FolioEnrollmentSyncService is refused while site is inactive.
        Func<Task> screenInactive = () => folioSync.ScreenSubjectAsync(
            caller,
            new FolioScreenSubjectRequest(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), "SUBJ-001", "Screen before activation"),
            ct);
        GxPSiteNotActiveException screenEx = (await screenInactive.Should().ThrowAsync<GxPSiteNotActiveException>()).Which;
        GxPSiteNotActiveException.SiteNotActiveCode.Should().Be("K.Execution.StudySiteNotActive");
        screenEx.Message.Should().Contain("is not active");

        // 2. Activate site -> screening succeeds.
        gate.IsActivated = true;
        GxPEnrollmentRecord screened = await folioSync.ScreenSubjectAsync(
            caller,
            new FolioScreenSubjectRequest(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), "SUBJ-001", "Screen after activation"),
            ct);
        screened.Status.Should().Be(GxPEnrollmentStatus.Screening);

        // 3. Deactivate site before enrollment transition -> Enrolled transition is refused.
        gate.IsActivated = false;
        Func<Task> enrollInactive = () => folioSync.TransitionSubjectStatusAsync(
            caller,
            new FolioTransitionSubjectStatusRequest(tenantKey, screened.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Attempt enrollment after site suspended"),
            ct);
        (await enrollInactive.Should().ThrowAsync<GxPSiteNotActiveException>())
            .Which.Message.Should().Contain("is not active");

        // 4. Non-enrolling transition (e.g., Withdrawn) remains permitted even while site is suspended.
        GxPEnrollmentRecord withdrawn = await folioSync.TransitionSubjectStatusAsync(
            caller,
            new FolioTransitionSubjectStatusRequest(tenantKey, screened.EnrollmentId, GxPEnrollmentStatus.Withdrawn, "Participant withdrew"),
            ct);
        withdrawn.Status.Should().Be(GxPEnrollmentStatus.Withdrawn);

        // 5. Re-activate site -> screening + enrolling succeeds.
        gate.IsActivated = true;
        GxPEnrollmentRecord screened2 = await folioSync.ScreenSubjectAsync(
            caller,
            new FolioScreenSubjectRequest(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), "SUBJ-002", "Screen active site"),
            ct);
        GxPEnrollmentRecord enrolled2 = await folioSync.TransitionSubjectStatusAsync(
            caller,
            new FolioTransitionSubjectStatusRequest(tenantKey, screened2.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Enroll active site"),
            ct);
        enrolled2.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
        enrolled2.EnrollmentNumber.Should().Be(1);
    }

    private sealed class ToggleableSiteActivationGate : ISiteActivationGate
    {
        public bool IsActivated { get; set; }

        public Task<SiteActivationStatus> IsSiteActivatedAsync(
            Cadence.Kernel.TenantId tenantId,
            string studyKey,
            string siteKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(IsActivated
                ? SiteActivationStatus.Activated(new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero))
                : SiteActivationStatus.NotActivated($"Site {siteKey} is not active.", etmfComplete: true));
    }
}
