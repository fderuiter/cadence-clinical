using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Trust;
using Cadence.Security.DependencyInjection;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using NSubstitute;

using Xunit;

namespace Cadence.UnitTests.Core;

/// <summary>
/// Unit proofs for <see cref="KernelGxPEnrollmentService"/>, <see cref="InMemoryGxPEnrollmentService"/> write-lock
/// enforcement, <see cref="GxPEnrollmentRecordScopeFilter"/>, and Core <c>423 Locked</c> problem mapping.
/// </summary>
[Trait("Category", "Unit")]
public sealed class KernelGxPEnrollmentServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GxPCallerContext CoordinatorCaller(ClinicalTenantId tenantId, string actorId = "crc-01") =>
        new(
            actorId,
            tenantId,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    private static StudySiteDirectoryEntry CreateStudySite(StudyId studyId, SiteId siteId, StudySiteId studySiteId) =>
        new(
            studySiteId,
            VersionIndex: 1,
            studyId,
            siteId,
            SiteVersionIndex: 1,
            SiteCode: "SITE-101",
            SiteName: "Site 101",
            Country: "US",
            InstitutionId: OrganizationId.New(),
            InstitutionVersionIndex: 1,
            InstitutionCode: "INST-01",
            InstitutionName: "Test Hospital",
            Status: "Active",
            StudyCode: "STUDY-A");

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-XS-2")]
    public async Task ScreenAsync_DelegatesParticipantRegistrationForSiteScopedCaller_AndDispatchesScreenParticipant()
    {
        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId site = ClinicalSiteId.New();
        ClinicalParticipantId participant = ClinicalParticipantId.New();
        Guid enrollmentId = Guid.CreateVersion7();
        StudySiteId studySiteId = StudySiteId.New();

        IKernelCommandSender sender = Substitute.For<IKernelCommandSender>();
        IKernelEnrollmentReader reader = Substitute.For<IKernelEnrollmentReader>();
        IStudyDirectory directory = Substitute.For<IStudyDirectory>();
        IGxPClinicalWriteLock writeLock = Substitute.For<IGxPClinicalWriteLock>();
        IKernelParticipantRegistrationDelegator delegator = Substitute.For<IKernelParticipantRegistrationDelegator>();

        writeLock.IsWritableAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        directory.FindStudySiteBySiteAsync(new TenantId(tenant.Value), StudyId.FromGuid(study.Value), SiteId.FromGuid(site.Value), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<StudySiteDirectoryEntry?>(CreateStudySite(StudyId.FromGuid(study.Value), SiteId.FromGuid(site.Value), studySiteId)));

        sender.SendAsync(Arg.Any<RegisterParticipant>(), Arg.Any<CommandMetadata?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CommandResult<ParticipantId>.Failure(KernelErrors.AuthorizationDenied)));
        delegator.RegisterForSiteScreenAsync(Arg.Any<RegisterParticipant>(), studySiteId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CommandResult<ParticipantId>.Success(ParticipantId.FromGuid(participant.Value))));

        var expectedState = new EnrollmentState(
            EnrollmentId.FromGuid(enrollmentId),
            ParticipantId.FromGuid(participant.Value),
            StudyId.FromGuid(study.Value),
            studySiteId,
            SubjectCode.From("SUBJ-101"),
            EnrollmentStatus.Screening,
            Now,
            EnrollmentNumber: null,
            ContentHash: "sha256:screen-101");
        sender.SendAsync(Arg.Any<ScreenParticipant>(), Arg.Any<CommandMetadata?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CommandResult<EnrollmentState>.Success(expectedState)));

        var service = new KernelGxPEnrollmentService(sender, reader, directory, new FakeGxPClock(Now), writeLock, delegator);

        GxPEnrollmentRecord record = await service.ScreenAsync(
            CoordinatorCaller(tenant),
            new GxPScreenEnrollmentRequest(tenant, study, site, participant, "SUBJ-101", "Consented at Site 101", Now, enrollmentId),
            Ct);

        record.EnrollmentId.Should().Be(enrollmentId);
        record.StudyId.Should().Be(study);
        record.SiteId.Should().Be(site);
        record.SubjectCode.Should().Be("SUBJ-101");
        record.Status.Should().Be(GxPEnrollmentStatus.Screening);
        record.AuditBlockHash.Should().Be("sha256:screen-101");
        await delegator.Received(1).RegisterForSiteScreenAsync(Arg.Any<RegisterParticipant>(), studySiteId, Arg.Any<CancellationToken>());
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ChangeStatusAsync_RejectsWithdrawnWithWithdrawalRequiresCommand_AndMapsKernelErrors()
    {
        ClinicalTenantId tenant = ClinicalTenantId.New();
        Guid enrollmentId = Guid.CreateVersion7();
        StudyId studyId = StudyId.New();
        SiteId siteId = SiteId.New();
        StudySiteId studySiteId = StudySiteId.New();
        ParticipantId participantId = ParticipantId.New();

        IKernelCommandSender sender = Substitute.For<IKernelCommandSender>();
        IKernelEnrollmentReader reader = Substitute.For<IKernelEnrollmentReader>();
        IStudyDirectory directory = Substitute.For<IStudyDirectory>();
        IGxPClinicalWriteLock writeLock = Substitute.For<IGxPClinicalWriteLock>();
        writeLock.IsWritableAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        var readModel = new KernelEnrollmentReadModel(
            EnrollmentId.FromGuid(enrollmentId),
            new TenantId(tenant.Value),
            studyId,
            siteId,
            studySiteId,
            participantId,
            SubjectCode.From("SUBJ-01"),
            EnrollmentStatus.Screening,
            EnrollmentNumber: null,
            Now.AddMinutes(-10),
            "sha256:v1",
            VersionIndex: 1);
        reader.GetAsync(new TenantId(tenant.Value), EnrollmentId.FromGuid(enrollmentId), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<KernelEnrollmentReadModel?>(readModel));

        var service = new KernelGxPEnrollmentService(sender, reader, directory, new FakeGxPClock(Now), writeLock);
        GxPCallerContext caller = CoordinatorCaller(tenant);

        Func<Task> withdrawCall = () => service.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenant, enrollmentId, GxPEnrollmentStatus.Withdrawn, "Attempt generic withdraw"),
            Ct);
        await withdrawCall.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*{ExecutionErrors.WithdrawalRequiresCommand.Code}*");

        sender.SendAsync(Arg.Any<ChangeEnrollmentStatus>(), Arg.Any<CommandMetadata?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CommandResult<EnrollmentState>.Failure(ObservationErrors.Locked)));
        Func<Task> lockedCall = () => service.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenant, enrollmentId, GxPEnrollmentStatus.Enrolled, "Locked study"),
            Ct);
        await lockedCall.Should().ThrowAsync<GxPClinicalScopeLockedException>();

        sender.SendAsync(Arg.Any<ChangeEnrollmentStatus>(), Arg.Any<CommandMetadata?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CommandResult<EnrollmentState>.Failure(ExecutionErrors.InvalidTransition)));
        Func<Task> invalidTransitionCall = () => service.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenant, enrollmentId, GxPEnrollmentStatus.Completed, "Invalid jump"),
            Ct);
        await invalidTransitionCall.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*{ExecutionErrors.InvalidTransition.Code}*");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task InMemoryGxPEnrollmentService_EnforcesWriteLockOnScreenAndChangeStatus()
    {
        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId site = ClinicalSiteId.New();
        ClinicalParticipantId participant = ClinicalParticipantId.New();
        bool writable = true;

        IGxPClinicalWriteLock writeLock = Substitute.For<IGxPClinicalWriteLock>();
        writeLock.IsWritableAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(writable));

        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(new FakeGxPClock(Now));
        services.AddSingleton(writeLock);
        services.AddCadenceCoreGxP();
        using ServiceProvider sp = services.BuildServiceProvider();

        IGxPEnrollmentService enrollments = sp.GetRequiredService<IGxPEnrollmentService>();
        GxPCallerContext caller = CoordinatorCaller(tenant);

        GxPEnrollmentRecord screened = await enrollments.ScreenAsync(
            caller,
            new GxPScreenEnrollmentRequest(tenant, study, site, participant, "SUBJ-LOCK-1", "Screen unlocked"),
            Ct);

        writable = false;

        Func<Task> lockedScreen = () => enrollments.ScreenAsync(
            caller,
            new GxPScreenEnrollmentRequest(tenant, study, site, ClinicalParticipantId.New(), "SUBJ-LOCK-2", "Screen locked"),
            Ct);
        await lockedScreen.Should().ThrowAsync<GxPClinicalScopeLockedException>();

        Func<Task> lockedTransition = () => enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenant, screened.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Enroll locked"),
            Ct);
        await lockedTransition.Should().ThrowAsync<GxPClinicalScopeLockedException>();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task CoreEnrollmentStatusEndpoint_EnforcesRecordScopeAndMaps423Locked()
    {
        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId site101 = ClinicalSiteId.New();
        bool writable = true;
        var grants = new List<KernelGrantReadModel>();

        IKernelTrustReader trust = Substitute.For<IKernelTrustReader>();
        trust.ListGrantsAsync(Arg.Any<TenantId>(), Arg.Any<KernelGrantQuery>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                KernelGrantQuery query = ci.ArgAt<KernelGrantQuery>(1);
                IReadOnlyList<KernelGrantReadModel> filtered = grants
                    .Where(g => string.IsNullOrWhiteSpace(query.GranteeId)
                        || string.Equals(g.GranteeId, query.GranteeId, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                return Task.FromResult(filtered);
            });
        IGxPClinicalWriteLock writeLock = Substitute.For<IGxPClinicalWriteLock>();
        writeLock.IsWritableAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(writable));

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer().UseTestGatewaySecret().UseSetting("GXP_ESIGN_HMAC_KEY", new string('k', 32));
        builder.Services.AddSingleton<IGxPClock>(new FakeGxPClock(Now));
        builder.Services.AddCadenceCoreGxP();
        builder.Services.Replace(ServiceDescriptor.Singleton(writeLock));
        builder.Services.AddSingleton(trust);
        builder.Services.AddCadenceSecurity();
        await using WebApplication app = builder.Build();
        app.UseCadenceSecurity();
        app.MapCoreEnrollmentEndpoints();
        await app.StartAsync(Ct);

        IGxPEnrollmentService enrollments = app.Services.GetRequiredService<IGxPEnrollmentService>();
        GxPEnrollmentRecord site101Record = await enrollments.ScreenAsync(
            CoordinatorCaller(tenant),
            new GxPScreenEnrollmentRequest(tenant, study, site101, ClinicalParticipantId.New(), "SUBJ-101", "Seed"),
            Ct);

        StudySiteId site101StudySite = StudySiteId.New();
        grants.Add(new KernelGrantReadModel(
            GrantId.New(), 1, null, ActorKind.Person, "crc-site-101", "core.enrollments.write", null, null, null, ["core.enrollments.write"],
            ScopeLevel.StudySite, site101StudySite.Value, null,
            StudyId.FromGuid(study.Value), "STUDY-A",
            SiteId.FromGuid(site101.Value), "SITE-101", site101StudySite,
            WithGrantOption: false, "lead", InEffect: true, null, null, Revoked: false, []));

        // Caller from another site receives 404 Not Found (no existence oracle leak).
        var site202Identity = TestSecurityContext.Identity("crc-site-202", "site_coordinator") with { TenantId = tenant.ToString() };
        using HttpClient unauthorizedClient = app.GetTestServer().CreateClient();
        unauthorizedClient.DefaultRequestHeaders.Clear();
        using var site202Client = new HttpClient(new TestSecurityContext.GatewaySigningHandler(site202Identity)
        {
            InnerHandler = app.GetTestServer().CreateHandler(),
        })
        { BaseAddress = app.GetTestServer().BaseAddress };

        HttpResponseMessage crossSiteRes = await site202Client.PostAsJsonAsync(
            $"/api/v1/core/enrollments/{site101Record.EnrollmentId:D}/status",
            new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Enrolled, "Cross-site attempt"),
            Ct);
        crossSiteRes.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Authorized site-101 caller succeeds when unlocked.
        var site101Identity = TestSecurityContext.Identity("crc-site-101", "site_coordinator") with { TenantId = tenant.ToString() };
        using var site101Client = new HttpClient(new TestSecurityContext.GatewaySigningHandler(site101Identity)
        {
            InnerHandler = app.GetTestServer().CreateHandler(),
        })
        { BaseAddress = app.GetTestServer().BaseAddress };

        HttpResponseMessage okRes = await site101Client.PostAsJsonAsync(
            $"/api/v1/core/enrollments/{site101Record.EnrollmentId:D}/status",
            new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Enrolled, "Authorized site enrollment"),
            Ct);
        okRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // When locked, authorized caller receives 423 Locked with title LOCK_ACTIVE.
        writable = false;
        HttpResponseMessage lockedRes = await site101Client.PostAsJsonAsync(
            $"/api/v1/core/enrollments/{site101Record.EnrollmentId:D}/status",
            new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Active, "Attempt while locked"),
            Ct);
        lockedRes.StatusCode.Should().Be(HttpStatusCode.Locked);
        ProblemDetails? problem = await lockedRes.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        problem!.Title.Should().Be(GxPClinicalScopeLockedException.LockActiveCode);
    }
}
