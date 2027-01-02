using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Platform.Host;
using Cadence.Testing;

using FluentAssertions;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using Xunit;

namespace Cadence.UnitTests.PlatformHost;

/// <summary>
/// Unit tests exercising the production <see cref="LocalKernelClinicalWriteLock"/> and
/// <see cref="KernelClinicalWriteLock"/> implementations, including the <c>requireStudyExists</c>
/// split between <c>IsWritableAsync</c> and <c>IsWritableOrUnregisteredAsync</c>.
/// </summary>
[Trait("Category", "Unit")]
public sealed class PlatformHostClinicalWriteLockTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(responder(request));
        }
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task LocalKernelClinicalWriteLock_IsWritableOrUnregisteredAsync_AllowsUnknownStudy_RefusesLockedStudyAndMissingTenant()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid tenantGuid = Guid.CreateVersion7();
        string studyCode = Guid.CreateVersion7().ToString("D");

        ILockRecords locks = Substitute.For<ILockRecords>();
        ICurrentTenantAccessor tenantAccessor = Substitute.For<ICurrentTenantAccessor>();
        tenantAccessor.GetCurrentTenantIdAsync(ct).Returns(tenantGuid);

        // 1. Unknown study (StudyExists: false, Locked: false) -> allowed by IsWritableOrUnregisteredAsync, refused by IsWritableAsync.
        locks.CheckScopeWriteLockAsync(
                new TenantId(tenantGuid),
                studyCode,
                siteCodeOrId: null,
                subjectCode: null,
                enrollmentId: null,
                ct)
            .Returns(new ScopeWriteLockCheck(StudyExists: false, Locked: false, LockKind: null, ScopeKind: null));

        var sut = new LocalKernelClinicalWriteLock(locks, tenantAccessor);

        (await sut.IsWritableOrUnregisteredAsync(studyCode, ct)).Should().BeTrue(
            "brand-new studies not yet registered in the kernel must be allowed to compile");
        (await sut.IsWritableAsync(studyCode, siteCode: null, subjectCode: null, ct)).Should().BeFalse(
            "standard clinical writes must fail closed when StudyExists is false");

        // 2. Registered unlocked study -> allowed by both.
        locks.CheckScopeWriteLockAsync(
                new TenantId(tenantGuid),
                studyCode,
                siteCodeOrId: null,
                subjectCode: null,
                enrollmentId: null,
                ct)
            .Returns(new ScopeWriteLockCheck(StudyExists: true, Locked: false, LockKind: null, ScopeKind: null));

        (await sut.IsWritableOrUnregisteredAsync(studyCode, ct)).Should().BeTrue();
        (await sut.IsWritableAsync(studyCode, siteCode: null, subjectCode: null, ct)).Should().BeTrue();

        // 3. Locked registered study -> refused by both.
        locks.CheckScopeWriteLockAsync(
                new TenantId(tenantGuid),
                studyCode,
                siteCodeOrId: null,
                subjectCode: null,
                enrollmentId: null,
                ct)
            .Returns(new ScopeWriteLockCheck(StudyExists: true, Locked: true, LockKind: LockKind.Frozen, ScopeKind: "Study"));

        (await sut.IsWritableOrUnregisteredAsync(studyCode, ct)).Should().BeFalse(
            "an active lock must refuse even unregistered-tolerant writes");
        (await sut.IsWritableAsync(studyCode, siteCode: null, subjectCode: null, ct)).Should().BeFalse();

        // 4. Missing tenant -> fails closed without querying ILockRecords.
        ICurrentTenantAccessor missingTenant = Substitute.For<ICurrentTenantAccessor>();
        missingTenant.GetCurrentTenantIdAsync(ct).Returns((Guid?)null);
        ILockRecords unusedLocks = Substitute.For<ILockRecords>();
        var sutNoTenant = new LocalKernelClinicalWriteLock(unusedLocks, missingTenant);

        (await sutNoTenant.IsWritableOrUnregisteredAsync(studyCode, ct)).Should().BeFalse();
        (await sutNoTenant.IsWritableAsync(studyCode, siteCode: null, subjectCode: null, ct)).Should().BeFalse();
        await unusedLocks.DidNotReceiveWithAnyArgs().CheckScopeWriteLockAsync(default, default!, default, default, default, ct);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task LocalKernelClinicalWriteLock_ForwardsEnrollmentIdAndFailsClosedOnKernelFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid tenantGuid = Guid.CreateVersion7();
        Guid enrollmentId = Guid.CreateVersion7();
        string studyCode = "STUDY-01";

        ILockRecords locks = Substitute.For<ILockRecords>();
        ICurrentTenantAccessor tenantAccessor = Substitute.For<ICurrentTenantAccessor>();
        tenantAccessor.GetCurrentTenantIdAsync(ct).Returns(tenantGuid);

        locks.CheckScopeWriteLockAsync(
                new TenantId(tenantGuid),
                studyCode,
                siteCodeOrId: "SITE-01",
                subjectCode: "SUBJ-01",
                enrollmentId: enrollmentId,
                ct)
            .Returns(new ScopeWriteLockCheck(StudyExists: true, Locked: true, LockKind: LockKind.Locked, ScopeKind: "Enrollment"));

        var sut = new LocalKernelClinicalWriteLock(locks, tenantAccessor);

        (await sut.IsWritableAsync(" STUDY-01 ", " SITE-01 ", " SUBJ-01 ", enrollmentId, ct)).Should().BeFalse();
        await locks.Received(1).CheckScopeWriteLockAsync(
            new TenantId(tenantGuid),
            studyCode,
            "SITE-01",
            "SUBJ-01",
            enrollmentId,
            ct);

        // Backend exception -> fails closed for both methods.
        locks.CheckScopeWriteLockAsync(default, default!, default, default, default, ct)
            .ThrowsAsyncForAnyArgs(new InvalidOperationException("kernel unavailable"));

        (await sut.IsWritableOrUnregisteredAsync(studyCode, ct)).Should().BeFalse();
        (await sut.IsWritableAsync(studyCode, siteCode: null, subjectCode: null, ct)).Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task KernelClinicalWriteLock_HandlesRequireStudyExistsSplitAndFailsClosedOnErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string studyCode = Guid.CreateVersion7().ToString("D");
        Guid enrollmentId = Guid.CreateVersion7();

        // 1. Unknown study -> IsWritableOrUnregisteredAsync returns true, IsWritableAsync returns false.
        var unknownHandler = new StubHttpHandler(_ => JsonResponse("""{"study_exists":false,"locked":false}"""));
        using (var http = new HttpClient(unknownHandler) { BaseAddress = new Uri("http://localhost:5000") })
        {
            var sut = new KernelClinicalWriteLock(http);
            (await sut.IsWritableOrUnregisteredAsync(studyCode, ct)).Should().BeTrue();
            (await sut.IsWritableAsync(studyCode, "SITE-A", "SUBJ-1", enrollmentId, ct)).Should().BeFalse();
            unknownHandler.LastRequest!.RequestUri!.Query.Should().Contain($"enrollment_id={enrollmentId:D}");
        }

        // 2. Locked study -> both return false.
        var lockedHandler = new StubHttpHandler(_ => JsonResponse("""{"study_exists":true,"locked":true}"""));
        using (var http = new HttpClient(lockedHandler) { BaseAddress = new Uri("http://localhost:5000") })
        {
            var sut = new KernelClinicalWriteLock(http);
            (await sut.IsWritableOrUnregisteredAsync(studyCode, ct)).Should().BeFalse();
            (await sut.IsWritableAsync(studyCode, siteCode: null, subjectCode: null, ct)).Should().BeFalse();
        }

        // 3. Non-2xx response -> both fail closed.
        var unavailableHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using (var http = new HttpClient(unavailableHandler) { BaseAddress = new Uri("http://localhost:5000") })
        {
            var sut = new KernelClinicalWriteLock(http);
            (await sut.IsWritableOrUnregisteredAsync(studyCode, ct)).Should().BeFalse();
            (await sut.IsWritableAsync(studyCode, siteCode: null, subjectCode: null, ct)).Should().BeFalse();
        }

        // 4. Transport failure (HttpRequestException) -> both fail closed.
        var faultHandler = new StubHttpHandler(_ => throw new HttpRequestException("connection refused"));
        using (var http = new HttpClient(faultHandler) { BaseAddress = new Uri("http://localhost:5000") })
        {
            var sut = new KernelClinicalWriteLock(http);
            (await sut.IsWritableOrUnregisteredAsync(studyCode, ct)).Should().BeFalse();
            (await sut.IsWritableAsync(studyCode, siteCode: null, subjectCode: null, ct)).Should().BeFalse();
        }
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
}
