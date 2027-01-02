using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Database;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Trust;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Verifies BC-11 Cadence Workspace P0 access and accountability requirements:
/// <list type="bullet">
/// <item><c>WORK-FEAT-767</c>: Distinct <c>role.read</c> vs. <c>role.list</c> authorization on <c>GET /api/v1/kernel/roles/{roleRef}</c> and <c>GET /api/v1/kernel/roles</c>.</item>
/// <item><c>WORK-FEAT-768</c>: Atomic delegated account creation with privilege ceiling and privileged-role enforcement.</item>
/// <item><c>WORK-FEAT-769</c>: Deterministic timed account lockout evaluation against <see cref="Cadence.Kernel.Time.IClock"/> gated by <c>account.lockout.read</c>.</item>
/// <item><c>WORK-FEAT-772</c>: Automatic GxP creation and modification attribution (<c>CreatedBy</c>, <c>CreatedAt</c>, <c>ModifiedBy</c>, <c>ModifiedAt</c>) via <see cref="GxPAuditInterceptor"/> and <see cref="KernelAuditAndEventStager"/>.</item>
/// </list>
/// </summary>
[Trait("Category", "Unit")]
public sealed class Bc11AccessAndAccountabilityTests
{
    private static readonly DateTimeOffset T0 = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
    private readonly TenantId _tenant = TenantId.New();

    // ------------------------------------------------------------------
    // WORK-FEAT-767: Distinct role.read vs. role.list authorization
    // ------------------------------------------------------------------

    [Fact(DisplayName = "WORK-FEAT-767: MapKernelTrust mounts GET /roles/{roleRef} and /accounts stewardship routes")]
    [GxPRequirement("PRD-SYS-001")]
    public void WorkFeat767_MapKernelTrust_MountsSingleRoleAndAccountStewardshipRoutes()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<Cadence.Kernel.Time.IClock>(new FakeClock(T0));
        builder.Services.AddSingleton<ICurrentActor>(new FixedCurrentActor(Actor.Person("admin@site.test")));
        builder.Services.AddSingleton<IKernelChangeReason>(new StubChangeReason());
        builder.Services.AddSingleton<INodeVisibility>(new StubNodeVisibility());
        builder.Services.AddSingleton<IKernelCommandSender>(new StubCommandSender());
        using var app = builder.Build();

        var kernel = app.MapGroup("/api/v1/kernel");
        kernel.MapKernelTrust();

        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(e => $"{string.Join(",", e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])} {e.RoutePattern.RawText}")
            .ToHashSet(StringComparer.Ordinal);

        routes.Should().Contain("GET /api/v1/kernel/roles");
        routes.Should().Contain("GET /api/v1/kernel/roles/{roleRef}");
        routes.Should().Contain("POST /api/v1/kernel/accounts");
        routes.Should().Contain("GET /api/v1/kernel/accounts/{accountId:guid}/lockout");
        routes.Should().Contain("POST /api/v1/kernel/accounts/{accountId:guid}/lockout");
        routes.Should().Contain("POST /api/v1/kernel/accounts/{accountId:guid}/unlock");
    }

    [Fact(DisplayName = "WORK-FEAT-767: role.read permits GET /roles/{roleRef} but denies GET /roles; missing grant denies both; role.list permits both")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat767_RoleReadAndRoleList_EnforceDistinctCapabilitiesWithoutDisclosure()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(T0);
        var roleId = RoleId.New();
        var roleModel = new KernelRoleReadModel(roleId, 1, "SITE_CRC", "Clinical Research Coordinator", ["observation.record"]);
        var reader = new StubTrustReader([roleModel]);

        // 1. Caller with role.read ONLY -> GET /roles/{roleRef} succeeds (200), GET /roles denied (403)
        var readOnlyAuthorizer = new CapabilitySetAuthorizer(RoleCapabilities.Read);
        var readOnlyContext = CreateHttpContext(_tenant, reader, readOnlyAuthorizer);
        var readOnlyActor = new FixedCurrentActor(Actor.Person("role-reader@site.test"));

        var singleRead = await KernelTrustEndpoints.GetRoleAsync(NodeRef.For(roleId).ToString(), readOnlyContext, readOnlyActor, clock, ct);
        singleRead.Result.Should().BeOfType<Ok<KernelRoleResponse>>()
            .Which.Value!.Code.Should().Be("SITE_CRC");

        var singleByCode = await KernelTrustEndpoints.GetRoleAsync("SITE_CRC", readOnlyContext, readOnlyActor, clock, ct);
        singleByCode.Result.Should().BeOfType<Ok<KernelRoleResponse>>()
            .Which.Value!.RoleId.Should().Be(roleId);

        var listAsReadOnly = await KernelTrustEndpoints.ListRolesAsync(readOnlyContext, readOnlyActor, clock, ct);
        var listDenied = listAsReadOnly.Result.Should().BeOfType<ProblemHttpResult>().Subject;
        listDenied.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        listDenied.ProblemDetails.Detail.Should().NotContain("SITE_CRC");

        // 2. Caller with NO grants -> both GET /roles/{roleRef} and GET /roles denied (403) with zero disclosure
        var noGrantAuthorizer = new CapabilitySetAuthorizer();
        var noGrantContext = CreateHttpContext(_tenant, reader, noGrantAuthorizer);
        var noGrantActor = new FixedCurrentActor(Actor.Person("unprivileged@site.test"));

        var singleDenied = await KernelTrustEndpoints.GetRoleAsync(NodeRef.For(roleId).ToString(), noGrantContext, noGrantActor, clock, ct);
        singleDenied.Result.Should().BeOfType<ProblemHttpResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var listNoGrant = await KernelTrustEndpoints.ListRolesAsync(noGrantContext, noGrantActor, clock, ct);
        listNoGrant.Result.Should().BeOfType<ProblemHttpResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        // 3. Caller with role.list -> both GET /roles and GET /roles/{roleRef} succeed (200)
        var listAuthorizer = new CapabilitySetAuthorizer(RoleCapabilities.List);
        var listContext = CreateHttpContext(_tenant, reader, listAuthorizer);
        var listActor = new FixedCurrentActor(Actor.Person("role-lister@site.test"));

        var listAllowed = await KernelTrustEndpoints.ListRolesAsync(listContext, listActor, clock, ct);
        listAllowed.Result.Should().BeOfType<Ok<IReadOnlyList<KernelRoleResponse>>>()
            .Which.Value.Should().ContainSingle(r => r.Code == "SITE_CRC");

        var singleViaList = await KernelTrustEndpoints.GetRoleAsync(NodeRef.For(roleId).ToString(), listContext, listActor, clock, ct);
        singleViaList.Result.Should().BeOfType<Ok<KernelRoleResponse>>()
            .Which.Value!.Code.Should().Be("SITE_CRC");
    }

    // ------------------------------------------------------------------
    // WORK-FEAT-768: Delegated account creation with privilege ceiling
    // ------------------------------------------------------------------

    [Fact(DisplayName = "WORK-FEAT-768: Delegated account creation enforces privilege ceiling, privileged-role guard, and atomicity")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat768_CreateDelegatedAccount_EnforcesPrivilegeCeilingAndAtomicity()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(T0);
        var store = new InMemoryAccountSecurityStore();
        var service = new AccountSecurityStewardshipService(store, clock);

        var delegatedAdmin = new DelegatedSecurityAuthority(
            "site-admin@site.test",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.CreateAccount },
            new HashSet<string>(StringComparer.Ordinal) { "SITE_CRC", "SITE_DATA_ENTRY" });

        var privilegedAdmin = new DelegatedSecurityAuthority(
            "tenant-sec-admin@sponsor.test",
            new HashSet<string>(StringComparer.Ordinal)
            {
                AccountSecurityCapabilities.CreateAccount,
                AccountSecurityCapabilities.AssignPrivilegedRole,
            },
            new HashSet<string>(StringComparer.Ordinal) { "SITE_CRC", "SYSTEM_ADMIN" });

        var unauthorizedCaller = new DelegatedSecurityAuthority(
            "viewer@site.test",
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal) { "SITE_CRC" });

        // 1. Authorized delegated admin creates account within delegable role ceiling
        var validId = Guid.CreateVersion7();
        var created = await service.CreateDelegatedAccountAsync(
            _tenant,
            new CreateDelegatedAccountRequest(validId, "SITE_CRC", "crc.jane", "jane@site.test"),
            delegatedAdmin,
            ct);
        created.IsSuccess.Should().BeTrue();
        created.Value!.AccountId.Should().Be(validId);
        created.Value.StoredRole.Should().Be("SITE_CRC");
        created.Value.CreatedBy.Should().Be("site-admin@site.test");
        created.Value.CreatedAtUtc.Should().Be(T0);
        (await store.FindAsync(_tenant, validId, ct)).Should().NotBeNull();

        // 2. Boundary: role exceeds delegated admin's privilege ceiling -> rejected & account absent
        var excessId = Guid.CreateVersion7();
        var excess = await service.CreateDelegatedAccountAsync(
            _tenant,
            new CreateDelegatedAccountRequest(excessId, "SPONSOR_MONITOR", "mon.bob", "bob@sponsor.test"),
            delegatedAdmin,
            ct);
        excess.IsSuccess.Should().BeFalse();
        excess.Error.Should().Be(AccountSecurityErrors.ExcessiveRolePrivilege);
        (await store.FindAsync(_tenant, excessId, ct)).Should().BeNull();

        // 3. Boundary: privileged role without account.assign_privileged_role -> rejected & account absent
        var privDeniedId = Guid.CreateVersion7();
        var privDenied = await service.CreateDelegatedAccountAsync(
            _tenant,
            new CreateDelegatedAccountRequest(privDeniedId, "SITE_CRC", "priv.user", "priv@site.test", TargetRoleIsPrivileged: true),
            delegatedAdmin,
            ct);
        privDenied.IsSuccess.Should().BeFalse();
        privDenied.Error.Should().Be(AccountSecurityErrors.PrivilegedRoleAuthorityRequired);
        (await store.FindAsync(_tenant, privDeniedId, ct)).Should().BeNull();

        // 3b. Privileged admin WITH account.assign_privileged_role succeeds
        var privAllowedId = Guid.CreateVersion7();
        var privAllowed = await service.CreateDelegatedAccountAsync(
            _tenant,
            new CreateDelegatedAccountRequest(privAllowedId, "SYSTEM_ADMIN", "sys.admin", "sys@sponsor.test", TargetRoleIsPrivileged: true),
            privilegedAdmin,
            ct);
        privAllowed.IsSuccess.Should().BeTrue();
        (await store.FindAsync(_tenant, privAllowedId, ct)).Should().NotBeNull();

        // 4. Unauthorized caller lacking account.create -> denied & zero state change
        var unauthId = Guid.CreateVersion7();
        var unauth = await service.CreateDelegatedAccountAsync(
            _tenant,
            new CreateDelegatedAccountRequest(unauthId, "SITE_CRC", "unauth.user", "unauth@site.test"),
            unauthorizedCaller,
            ct);
        unauth.IsSuccess.Should().BeFalse();
        unauth.Error.Should().Be(AccountSecurityErrors.Unauthorized);
        (await store.FindAsync(_tenant, unauthId, ct)).Should().BeNull();
    }

    // ------------------------------------------------------------------
    // WORK-FEAT-769: Deterministic timed account lockout evaluation
    // ------------------------------------------------------------------

    [Fact(DisplayName = "WORK-FEAT-769: Timed lockout evaluates deterministically against IClock and denies unauthorized readers")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat769_EvaluateLockout_IsDeterministicAgainstIClockAndEnforcesLockoutReadCapability()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(T0);
        var store = new InMemoryAccountSecurityStore();
        var service = new AccountSecurityStewardshipService(store, clock);

        var accountId = Guid.CreateVersion7();
        var record = new AccountSecurityRecord(accountId, _tenant, "SITE_CRC", isLocked: false, failedAttemptCount: 0);
        store.Add(record);

        var securityWorker = new DelegatedSecurityAuthority(
            "identity-security-worker",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.UpdateSecurityState },
            new HashSet<string>(StringComparer.Ordinal),
            HasExplicitSecurityServiceAuthority: true);

        var lockoutReader = new DelegatedSecurityAuthority(
            "ops-support@site.test",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.ReadLockout },
            new HashSet<string>(StringComparer.Ordinal));

        var noGrantCaller = new DelegatedSecurityAuthority(
            "viewer@site.test",
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal));

        // Record a 15-minute (900s) lockout at T0
        var locked = await service.RecordLockoutAsync(_tenant, accountId, failedAttemptCount: 5, lockoutWindowSeconds: 900, securityWorker, ct);
        locked.IsSuccess.Should().BeTrue();
        locked.Value!.IsLocked.Should().BeTrue();
        locked.Value.LockedUntilUtc.Should().Be(T0.AddSeconds(900));
        locked.Value.RemainingWindowSeconds.Should().Be(900);

        // 1. Authorized caller before window expiry (T0 + 5 min) -> IsLocked: true, RemainingWindowSeconds: 600
        clock.Advance(TimeSpan.FromMinutes(5));
        var active = await service.EvaluateLockoutAsync(_tenant, accountId, lockoutReader, ct);
        active.IsSuccess.Should().BeTrue();
        active.Value!.IsLocked.Should().BeTrue();
        active.Value.RemainingWindowSeconds.Should().Be(600);
        active.Value.LockedUntilUtc.Should().Be(T0.AddMinutes(15));

        // 2. Boundary: clock advances past LockedUntilUtc (T0 + 15 min + 1s) -> IsLocked: false, RemainingWindowSeconds: 0
        clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        var expired = await service.EvaluateLockoutAsync(_tenant, accountId, lockoutReader, ct);
        expired.IsSuccess.Should().BeTrue();
        expired.Value!.IsLocked.Should().BeFalse();
        expired.Value.RemainingWindowSeconds.Should().Be(0);
        expired.Value.LockedUntilUtc.Should().BeNull();

        // 3. Unauthorized caller lacking account.lockout.read -> denied with zero status disclosure
        var denied = await service.EvaluateLockoutAsync(_tenant, accountId, noGrantCaller, ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(AccountSecurityErrors.Unauthorized);
        denied.Value.Should().BeNull();
    }

    // ------------------------------------------------------------------
    // WORK-FEAT-772: Automatic GxP creation and modification attribution
    // ------------------------------------------------------------------

    [Fact(DisplayName = "WORK-FEAT-772: GxPAuditInterceptor stamps CreatedBy/CreatedAt and ModifiedBy/ModifiedAt on AggregateRootBase and IGxPAuditable, and rejects missing actor")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat772_GxPAuditInterceptor_StampsCreationAndModificationAttributionAndRejectsUnauthenticated()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(T0);
        string? currentActor = "creator.alice@cadence.test";

        var dbName = $"work-feat-772-{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AttributionTestDbContext>()
            .UseInMemoryDatabase(dbName)
            .AddInterceptors(new GxPAuditInterceptor(() => currentActor, clock))
            .Options;

        await using var db = new AttributionTestDbContext(options);

        // 1. Creation populates authoritative CreatedBy/CreatedAt (overriding spoofed caller value), ModifiedBy/ModifiedAt remain null
        var aggregate = new AttributionAggregate
        {
            Id = Guid.CreateVersion7(),
            Name = "Initial Aggregate",
            CreatedBy = "spoofed-actor@evil.test",
            ReasonForChange = "Initial record creation",
        };
        var plainAuditable = new AttributionPlainEntity
        {
            Id = Guid.CreateVersion7(),
            Label = "Initial Plain",
            CreatedBy = "spoofed-plain@evil.test",
            ReasonForChange = "Initial plain creation",
        };

        db.Aggregates.Add(aggregate);
        db.PlainEntities.Add(plainAuditable);
        await db.SaveChangesAsync(ct);

        aggregate.CreatedBy.Should().Be("creator.alice@cadence.test");
        aggregate.CreatedAt.Should().Be(T0.UtcDateTime);
        aggregate.ModifiedBy.Should().BeNull();
        aggregate.ModifiedAt.Should().BeNull();
        aggregate.VersionIndex.Should().Be(1);

        plainAuditable.CreatedBy.Should().Be("creator.alice@cadence.test");
        plainAuditable.CreatedAt.Should().Be(T0.UtcDateTime);
        plainAuditable.ModifiedBy.Should().BeNull();
        plainAuditable.ModifiedAt.Should().BeNull();
        plainAuditable.VersionIndex.Should().Be(1);

        // 2. Subsequent modification by a different authenticated actor updates ModifiedBy/ModifiedAt and preserves CreatedBy/CreatedAt
        clock.Advance(TimeSpan.FromHours(2));
        var t1 = clock.UtcNow;
        currentActor = "modifier.bob@cadence.test";

        aggregate.Name = "Updated Aggregate";
        aggregate.ReasonForChange = "Updated after review";
        plainAuditable.Label = "Updated Plain";
        plainAuditable.ReasonForChange = "Updated plain after review";
        await db.SaveChangesAsync(ct);

        aggregate.CreatedBy.Should().Be("creator.alice@cadence.test");
        aggregate.CreatedAt.Should().Be(T0.UtcDateTime);
        aggregate.ModifiedBy.Should().Be("modifier.bob@cadence.test");
        aggregate.ModifiedAt.Should().Be(t1.UtcDateTime);
        aggregate.VersionIndex.Should().Be(2);

        plainAuditable.CreatedBy.Should().Be("creator.alice@cadence.test");
        plainAuditable.CreatedAt.Should().Be(T0.UtcDateTime);
        plainAuditable.ModifiedBy.Should().Be("modifier.bob@cadence.test");
        plainAuditable.ModifiedAt.Should().Be(t1.UtcDateTime);
        plainAuditable.VersionIndex.Should().Be(2);

        var auditEntries = await db.AuditLogEntries.OrderBy(a => a.Timestamp).ThenBy(a => a.VersionIndex).ToListAsync(ct);
        auditEntries.Should().HaveCount(4);
        auditEntries.Where(a => a.Action == "Modified").Should().OnlyContain(a => a.UserId == "modifier.bob@cadence.test");

        // 3. Unauthenticated / missing actor rejects mutation before commit and preserves persisted state
        currentActor = null;
        aggregate.Name = "Unauthorized Mutation";
        aggregate.ReasonForChange = "Should fail";

        var act = async () => await db.SaveChangesAsync(ct);
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*authenticated caller*");

        await using var verifyDb = new AttributionTestDbContext(options);
        var persisted = await verifyDb.Aggregates.SingleAsync(a => a.Id == aggregate.Id, ct);
        persisted.Name.Should().Be("Updated Aggregate");
        persisted.ModifiedBy.Should().Be("modifier.bob@cadence.test");
        persisted.VersionIndex.Should().Be(2);
    }

    [Fact(DisplayName = "WORK-FEAT-772: KernelAuditAndEventStager.Stamp populates ModifiedBy and ModifiedAt before serializing after snapshot")]
    [GxPRequirement("PRD-SYS-001")]
    public void WorkFeat772_KernelAuditAndEventStager_StampsModifiedByAndModifiedAtIntoAfterSnapshot()
    {
        var dbName = $"kernel-stager-772-{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<KernelDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        using var db = new KernelDbContext(options);
        var role = Role.Define(RoleId.New(), _tenant, "CRC", "Initial CRC", ["observation.record"]).Value!;
        role.CreatedBy = "creator@cadence.test";
        role.CreatedAt = T0.UtcDateTime;
        role.VersionIndex = 1;

        db.Attach(role);
        var entry = db.Entry<AggregateRootBase>(role);
        entry.State = EntityState.Modified;

        var modifiedAt = T0.AddMinutes(30);
        var execution = new CommandExecution(
            new DefineRole(_tenant, role.Id, "CRC", "Initial CRC", ["observation.record"], "idem-1", "Modify role attribution"),
            nameof(DefineRole),
            Actor.Person("editor@cadence.test"),
            modifiedAt,
            Guid.CreateVersion7(),
            new CommandMetadata(Guid.CreateVersion7(), null, null),
            "test-digest");

        var changed = KernelAuditAndEventStager.Stamp(execution, entry, module: null);

        role.ModifiedBy.Should().Be("editor@cadence.test");
        role.ModifiedAt.Should().Be(modifiedAt.UtcDateTime);
        role.VersionIndex.Should().Be(2);
        changed.Action.Should().Be("Updated");
        changed.Changes.Should().Contain("\"ModifiedBy\":\"editor@cadence.test\"");
        changed.Changes.Should().Contain("\"ModifiedAt\":");
    }

    // ------------------------------------------------------------------
    // Test helpers
    // ------------------------------------------------------------------

    private static DefaultHttpContext CreateHttpContext(
        TenantId tenant,
        IKernelTrustReader reader,
        IAuthorizationEvaluator evaluator)
    {
        var services = new ServiceCollection();
        services.AddSingleton(reader);
        services.AddSingleton(evaluator);
        var provider = services.BuildServiceProvider();

        var context = new DefaultHttpContext
        {
            RequestServices = provider,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user")], "Test")),
        };
        KernelRequestTenant.Set(context, tenant);
        return context;
    }

    private sealed class CapabilitySetAuthorizer(params string[] permittedCapabilities) : IAuthorizationEvaluator
    {
        private readonly HashSet<string> _capabilities = new(permittedCapabilities, StringComparer.Ordinal);

        public ValueTask<AuthorizationDecision> EvaluateAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_capabilities.Contains(request.Capability.Token)
                ? AuthorizationDecision.Permit("Permitted by test capability set.")
                : AuthorizationDecision.Deny("Denied by test capability set."));
    }

    private sealed class InMemoryAccountSecurityStore : IAccountSecurityStore
    {
        private readonly Dictionary<Guid, AccountSecurityRecord> _records = [];

        public void Add(AccountSecurityRecord record) => _records[record.AccountId] = record;

        public Task<AccountSecurityRecord?> FindAsync(TenantId tenantId, Guid accountId, CancellationToken ct) =>
            Task.FromResult(_records.TryGetValue(accountId, out var r) && r.TenantId == tenantId ? r : null);

        public Task SaveAsync(AccountSecurityRecord record, CancellationToken ct)
        {
            _records[record.AccountId] = record;
            return Task.CompletedTask;
        }
    }

    private sealed class StubTrustReader(IReadOnlyList<KernelRoleReadModel> roles) : IKernelTrustReader
    {
        public Task<IReadOnlyList<KernelRoleReadModel>> ListRolesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult(roles);

        public Task<KernelRoleReadModel?> FindRoleByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult(roles.FirstOrDefault(r => string.Equals(r.Code, code, StringComparison.OrdinalIgnoreCase)));

        public Task<KernelRoleReadModel?> FindRoleByIdAsync(TenantId tenant, RoleId roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(roles.FirstOrDefault(r => r.RoleId == roleId));

        public Task<IReadOnlyList<KernelGrantReadModel>> ListGrantsAsync(TenantId tenant, KernelGrantQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelGrantReadModel>>([]);

        public Task<IReadOnlyList<KernelQualificationReadModel>> ListQualificationsAsync(TenantId tenant, KernelQualificationQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelQualificationReadModel>>([]);

        public Task<IReadOnlyList<KernelQualificationRequirementReadModel>> ListQualificationRequirementsAsync(TenantId tenant, KernelQualificationRequirementQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelQualificationRequirementReadModel>>([]);
    }

    private sealed class FixedCurrentActor(Actor? actor) : ICurrentActor
    {
        public Actor? Actor { get; } = actor;
    }

    private sealed class StubChangeReason : IKernelChangeReason
    {
        public string? Read(HttpContext context) => "test";
    }

    private sealed class StubNodeVisibility : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
    }

    private sealed class StubCommandSender : IKernelCommandSender
    {
        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class AttributionTestDbContext(DbContextOptions<AttributionTestDbContext> options) : DbContext(options)
    {
        public DbSet<AttributionAggregate> Aggregates => Set<AttributionAggregate>();
        public DbSet<AttributionPlainEntity> PlainEntities => Set<AttributionPlainEntity>();
        public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<AttributionAggregate>(b =>
            {
                b.HasKey(x => x.Id);
                b.Property(x => x.ModifiedAt);
                b.Property(x => x.ModifiedBy).HasMaxLength(255);
            });
            modelBuilder.Entity<AttributionPlainEntity>(b =>
            {
                b.HasKey(x => x.Id);
                b.Property(x => x.ModifiedAt);
                b.Property(x => x.ModifiedBy).HasMaxLength(255);
            });
            modelBuilder.Entity<AuditLogEntry>().HasKey(x => x.Id);
        }
    }

    private sealed class AttributionAggregate : AggregateRootBase
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class AttributionPlainEntity : IGxPAuditable
    {
        public Guid Id { get; set; }
        public string Label { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public DateTime? ModifiedAt { get; set; }
        public string? ModifiedBy { get; set; }
        public long VersionIndex { get; set; }
        public string ReasonForChange { get; set; } = string.Empty;
    }
}
