using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Trust;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 RLS integration tests for BC-11 Cadence Workspace access and accountability requirements:
/// <c>WORK-FEAT-767</c> (<c>role.read</c> vs. <c>role.list</c>), <c>WORK-FEAT-768</c> (atomic delegated account
/// creation under forced PostgreSQL Tenant RLS), <c>WORK-FEAT-769</c> (persisted timed lockout window evaluated
/// deterministically via <see cref="Cadence.Kernel.Time.IClock"/>), and <c>WORK-FEAT-772</c> (persisted
/// <c>modified_by</c>/<c>modified_at</c> columns on modified Kernel aggregates).
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelAccountStewardshipAndAttributionPostgresTests : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private static readonly Actor Platform = Actor.ServiceAccount("platform");
    private static readonly Actor RoleReader = Actor.Person("role-reader@site.test");
    private static readonly Actor RoleLister = Actor.Person("role-lister@site.test");
    private static readonly Actor Unprivileged = Actor.Person("unprivileged@site.test");
    private static readonly Actor Editor = Actor.Person("grant-editor@sponsor.test");

    private readonly KernelPostgresFixture _fixture;
    private readonly AuthorityEvaluator _evaluator;

    public KernelAccountStewardshipAndAttributionPostgresTests(KernelPostgresFixture fixture)
    {
        _fixture = fixture;
        if (fixture.ConnectionString is null)
        {
            _evaluator = null!;
            return;
        }

        _evaluator = new AuthorityEvaluator(fixture.AuthorityStore, new KernelAuthorityOptions(new HashSet<string>([Platform.Id])));
    }

    public void Dispose()
    {
        if (_fixture.ConnectionString is not null)
        {
            _fixture.Authorizer.Inner = null;
            _fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
        }
    }

    [Fact(DisplayName = "WORK-FEAT-768: kernel.account_security_records enforces forced PostgreSQL Tenant RLS and atomic delegated creation")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat768_AccountSecurityRecords_EnforceForcedPostgresTenantRlsAndAtomicCreation()
    {
        _fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        // 1. Verify forced PostgreSQL RLS is enabled on kernel.account_security_records
        await using (var adminConn = new NpgsqlConnection(_fixture.AdminConnectionString))
        {
            await adminConn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                """
                SELECT c.relrowsecurity, c.relforcerowsecurity
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'kernel' AND c.relname = 'account_security_records'
                """,
                adminConn);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            (await reader.ReadAsync(ct)).Should().BeTrue("kernel.account_security_records must exist in kernel schema");
            reader.GetBoolean(0).Should().BeTrue("RLS must be enabled on kernel.account_security_records");
            reader.GetBoolean(1).Should().BeTrue("FORCE ROW LEVEL SECURITY must be enabled on kernel.account_security_records");
        }

        var tenantA = await ProvisionTenantAsync("T768A", ct);
        var tenantB = await ProvisionTenantAsync("T768B", ct);

        // Define roles in Tenant A: delegable CRC, non-privileged excess Monitor, and privileged Sponsor Admin
        var crcRoleId = RoleId.New();
        var monitorRoleId = RoleId.New();
        var adminRoleId = RoleId.New();
        await SendAsAsync(Platform, new DefineRole(tenantA, crcRoleId, "SITE_CRC", "Site CRC", ["observation.record"], Key(), "Seed CRC role"), ct);
        await SendAsAsync(Platform, new DefineRole(tenantA, monitorRoleId, "SITE_MONITOR", "Site Monitor", ["observation.verify"], Key(), "Seed Monitor role"), ct);
        await SendAsAsync(Platform, new DefineRole(tenantA, adminRoleId, "SPONSOR_ADMIN", "Sponsor Admin", ["grant.issue", "role.define"], Key(), "Seed Admin role"), ct);

        var service = _fixture.AccountSecurityStewardship;
        var delegatedAdmin = new DelegatedSecurityAuthority(
            "site-admin@site.test",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.CreateAccount },
            new HashSet<string>(StringComparer.Ordinal) { "SITE_CRC" },
            DelegableCapabilities: new HashSet<string>(StringComparer.Ordinal) { "observation.record" });

        // 2. Authorized delegated creation persists atomically in PostgreSQL
        var accountId = Guid.CreateVersion7();
        var created = await service.CreateDelegatedAccountAsync(
            tenantA,
            new CreateDelegatedAccountRequest(accountId, "SITE_CRC", "crc.alice", "alice@site.test"),
            delegatedAdmin,
            ct);
        created.IsSuccess.Should().BeTrue(created.Error?.Message);
        created.Value!.RoleId.Should().Be(crcRoleId);
        created.Value.StoredRole.Should().Be("SITE_CRC");

        var loadedA = await _fixture.AccountSecurityStore.FindAsync(tenantA, accountId, ct);
        loadedA.Should().NotBeNull();
        loadedA!.Username.Should().Be("crc.alice");

        // 3a. Excess non-privileged capability rejected before persistence -> account absent in PostgreSQL
        var excessId = Guid.CreateVersion7();
        var excess = await service.CreateDelegatedAccountAsync(
            tenantA,
            new CreateDelegatedAccountRequest(excessId, "SITE_MONITOR", "evil.monitor", "monitor@site.test"),
            delegatedAdmin,
            ct);
        excess.IsSuccess.Should().BeFalse();
        excess.Error.Should().Be(AccountSecurityErrors.ExcessiveRolePrivilege);
        (await _fixture.AccountSecurityStore.FindAsync(tenantA, excessId, ct)).Should().BeNull();

        // 3b. Privileged role without account.assign_privileged_role rejected before persistence -> account absent in PostgreSQL
        var rejectedId = Guid.CreateVersion7();
        var rejected = await service.CreateDelegatedAccountAsync(
            tenantA,
            new CreateDelegatedAccountRequest(rejectedId, "SPONSOR_ADMIN", "evil.admin", "evil@site.test"),
            delegatedAdmin,
            ct);
        rejected.IsSuccess.Should().BeFalse();
        rejected.Error.Should().Be(AccountSecurityErrors.PrivilegedRoleAuthorityRequired);
        (await _fixture.AccountSecurityStore.FindAsync(tenantA, rejectedId, ct)).Should().BeNull();

        // 4. Cross-tenant RLS isolation: Tenant B cannot see Tenant A's account security record
        (await _fixture.AccountSecurityStore.FindAsync(tenantB, accountId, ct)).Should().BeNull();
        await using var tenantBDb = _fixture.CreateContext(tenantB);
        var visibleInB = await tenantBDb.AccountSecurityRecords.ToListAsync(ct);
        visibleInB.Should().BeEmpty("PostgreSQL Tenant RLS must hide Tenant A account_security_records from Tenant B");
    }

    [Fact(DisplayName = "WORK-FEAT-769: Timed lockout persists in PostgreSQL and expires deterministically via IClock")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat769_TimedLockout_PersistsInPostgresAndExpiresDeterministicallyViaIClock()
    {
        _fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenant = await ProvisionTenantAsync("T769", ct);
        await SendAsAsync(Platform, new DefineRole(tenant, RoleId.New(), "SITE_CRC", "Site CRC", ["observation.record"], Key(), "Seed CRC role"), ct);

        var service = _fixture.AccountSecurityStewardship;
        var admin = new DelegatedSecurityAuthority(
            "site-admin@site.test",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.CreateAccount },
            new HashSet<string>(StringComparer.Ordinal) { "SITE_CRC" },
            DelegableCapabilities: new HashSet<string>(StringComparer.Ordinal) { "observation.record" });
        var worker = new DelegatedSecurityAuthority(
            "identity-security-worker",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.UpdateSecurityState },
            new HashSet<string>(StringComparer.Ordinal),
            HasExplicitSecurityServiceAuthority: true);
        var lockoutReader = new DelegatedSecurityAuthority(
            "ops@site.test",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.ReadLockout },
            new HashSet<string>(StringComparer.Ordinal));

        var accountId = Guid.CreateVersion7();
        var created = await service.CreateDelegatedAccountAsync(
            tenant,
            new CreateDelegatedAccountRequest(accountId, "SITE_CRC", "locked.user", "locked@site.test"),
            admin,
            ct);
        created.IsSuccess.Should().BeTrue(created.Error?.Message);

        var lockedAt = _fixture.Clock.UtcNow;
        var locked = await service.RecordLockoutAsync(tenant, accountId, failedAttemptCount: 5, lockoutWindowSeconds: 900, worker, ct);
        locked.IsSuccess.Should().BeTrue(locked.Error?.Message);
        locked.Value!.LockedUntilUtc.Should().Be(lockedAt.AddSeconds(900));

        // 5 minutes later -> still locked with 600s remaining
        _fixture.Clock.Advance(TimeSpan.FromMinutes(5));
        var active = await service.EvaluateLockoutAsync(tenant, accountId, lockoutReader, ct);
        active.IsSuccess.Should().BeTrue();
        active.Value!.IsLocked.Should().BeTrue();
        active.Value.RemainingWindowSeconds.Should().Be(600);

        // Advance past window expiry -> deterministically unlocked
        _fixture.Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        var expired = await service.EvaluateLockoutAsync(tenant, accountId, lockoutReader, ct);
        expired.IsSuccess.Should().BeTrue();
        expired.Value!.IsLocked.Should().BeFalse();
        expired.Value.RemainingWindowSeconds.Should().Be(0);
    }

    [Fact(DisplayName = "WORK-FEAT-767: Live AuthorityEvaluator enforces role.read vs role.list against PostgreSQL")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat767_LiveAuthorityEvaluator_EnforcesRoleReadVsRoleListAgainstPostgres()
    {
        _fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenant = await ProvisionTenantAsync("T767", ct);
        var targetRoleId = RoleId.New();
        await SendAsAsync(Platform, new DefineRole(tenant, targetRoleId, "CLINICAL_MON", "Clinical Monitor", ["observation.read"], Key(), "Seed target role"), ct);

        // Grant role.read ONLY to RoleReader, and role.list to RoleLister
        await SendAsAsync(Platform, new IssueGrant(tenant, GrantId.New(), RoleReader, RoleCapabilities.Read, null, AuthorityScope.Tenant(), _fixture.Clock.UtcNow, null, false, Key(), "Grant role.read"), ct);
        await SendAsAsync(Platform, new IssueGrant(tenant, GrantId.New(), RoleLister, RoleCapabilities.List, null, AuthorityScope.Tenant(), _fixture.Clock.UtcNow, null, false, Key(), "Grant role.list"), ct);
        _fixture.Clock.Advance(TimeSpan.FromSeconds(1));

        // RoleReader -> permitted for role.read, denied for role.list
        var readReq = new AuthorizationRequest(RoleReader, tenant, new Capability(RoleCapabilities.Read, VerbClass.Read), NodeRef.For(targetRoleId), _fixture.Clock.UtcNow, _fixture.Clock.UtcNow);
        var listReq = new AuthorizationRequest(RoleReader, tenant, new Capability(RoleCapabilities.List, VerbClass.Read), NodeRef.For(tenant), _fixture.Clock.UtcNow, _fixture.Clock.UtcNow);
        (await _evaluator.EvaluateAsync(readReq, ct)).Permitted.Should().BeTrue();
        (await _evaluator.EvaluateAsync(listReq, ct)).Permitted.Should().BeFalse();

        var foundById = await _fixture.TrustReader.FindRoleByIdAsync(tenant, targetRoleId, ct);
        foundById.Should().NotBeNull();
        foundById!.Code.Should().Be("CLINICAL_MON");

        // Unprivileged -> denied for both role.read and role.list
        var unprivRead = new AuthorizationRequest(Unprivileged, tenant, new Capability(RoleCapabilities.Read, VerbClass.Read), NodeRef.For(targetRoleId), _fixture.Clock.UtcNow, _fixture.Clock.UtcNow);
        var unprivList = new AuthorizationRequest(Unprivileged, tenant, new Capability(RoleCapabilities.List, VerbClass.Read), NodeRef.For(tenant), _fixture.Clock.UtcNow, _fixture.Clock.UtcNow);
        (await _evaluator.EvaluateAsync(unprivRead, ct)).Permitted.Should().BeFalse();
        (await _evaluator.EvaluateAsync(unprivList, ct)).Permitted.Should().BeFalse();

        // RoleLister -> permitted for role.list and can list roles from PostgreSQL
        var listerList = new AuthorizationRequest(RoleLister, tenant, new Capability(RoleCapabilities.List, VerbClass.Read), NodeRef.For(tenant), _fixture.Clock.UtcNow, _fixture.Clock.UtcNow);
        (await _evaluator.EvaluateAsync(listerList, ct)).Permitted.Should().BeTrue();
        var roles = await _fixture.TrustReader.ListRolesAsync(tenant, ct);
        roles.Should().Contain(r => r.RoleId == targetRoleId && r.Code == "CLINICAL_MON");
    }

    [Fact(DisplayName = "WORK-FEAT-772: KernelCommandPipeline persists modified_by and modified_at on modified aggregates in PostgreSQL")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat772_KernelCommandPipeline_PersistsModifiedByAndModifiedAtInPostgres()
    {
        _fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var observations = new KernelObservationScenario(_fixture);
        var (tenant, _, _, enrollment) = await observations.NewEnrollmentAsync(ct);

        var recorded = await SendAsAsync(Platform, observations.Record(tenant, enrollment, KernelObservationScenario.Mmhg(182)), ct);

        await using (var dbBefore = _fixture.CreateContext(tenant))
        {
            var beforeRow = await dbBefore.Observations.AsNoTracking().SingleAsync(o => o.Id == recorded.ObservationId, ct);
            beforeRow.CreatedBy.Should().Be(Platform.Id);
            beforeRow.ModifiedBy.Should().BeNull();
            beforeRow.ModifiedAt.Should().BeNull();
            beforeRow.VersionIndex.Should().Be(1);
        }

        _fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        var modifiedAt = _fixture.Clock.UtcNow;

        await SendAsAsync(Editor, KernelObservationScenario.Correct(tenant, recorded, KernelObservationScenario.Mmhg(128)), ct);

        await using var dbAfter = _fixture.CreateContext(tenant);
        var afterRow = await dbAfter.Observations.AsNoTracking().SingleAsync(o => o.Id == recorded.ObservationId, ct);
        afterRow.CreatedBy.Should().Be(Platform.Id);
        afterRow.ModifiedBy.Should().Be(Editor.Id);
        afterRow.ModifiedAt.Should().BeCloseTo(modifiedAt.UtcDateTime, TimeSpan.FromMilliseconds(1));
        afterRow.VersionIndex.Should().Be(2);
    }

    private async Task<TenantId> ProvisionTenantAsync(string codePrefix, CancellationToken ct)
    {
        var tenantId = TenantId.New();
        var code = $"{codePrefix}-{Guid.NewGuid().ToString("N")[..6]}".ToUpperInvariant();
        await SendAsAsync(Platform, new ProvisionTenant(tenantId, code, $"Tenant {code}", Key(), "Provision test tenant"), ct);
        return tenantId;
    }

    private async Task<TResult> SendAsAsync<TResult>(Actor actor, ICommand<TResult> command, CancellationToken ct)
    {
        _fixture.CurrentActor.Actor = actor;
        var result = await _fixture.Sender.SendAsync(command, cancellationToken: ct);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        return result.Value!;
    }

    private static string Key() => Guid.CreateVersion7().ToString("N");
}
