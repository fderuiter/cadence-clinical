using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Ddf;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Blueprint.UnitTests;

/// <summary>
/// Verifies CAD-3281 post-lock write refusal (<c>423 Locked</c> / <see cref="GxPClinicalScopeLockedException"/>)
/// with zero persisted mutations in <see cref="BlueprintCompilerService.CompileProtocolAsync"/>.
/// </summary>
public sealed class BlueprintWriteLockEnforcementTests
{
    private static readonly DateTimeOffset FixedNow = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CompileProtocolAsync_WhenScopeIsLocked_ThrowsScopeLockedAndPersistsZeroMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(FixedNow);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        using ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BlueprintDbContext> options = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseInMemoryDatabase($"blueprint-lock-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        await using var db = new BlueprintDbContext(options);

        IGxPMerkleAuditService<BlueprintDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BlueprintDbContext>>();
        var compiler = new BlueprintCompilerService(
            db,
            clock,
            audit,
            new AlwaysLockedClinicalWriteLock(),
            new ProtocolDesignImporterService(),
            new ProtocolFormCompiler());

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        var caller = new GxPCallerContext(
            "designer-lock-01",
            tenantId,
            new HashSet<string>(["sponsor_designer"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        Func<Task> act = () => compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(
                tenantId,
                studyId,
                "v1.0",
                """{"study":{"version":"1.0","name":"Locked Study"},"armCount":2}""",
                ["VISIT-SCREEN"],
                ["EC-001"],
                "Attempt compile while study is locked"),
            ct);

        await act.Should().ThrowAsync<GxPClinicalScopeLockedException>();
        (await db.ProtocolBuilds.CountAsync(ct)).Should().Be(0);
        (await db.CompilationArtifacts.CountAsync(ct)).Should().Be(0);
        (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task CompileProtocolAsync_WhenLockedBetweenPreCheckAndBeforeWrite_ThrowsScopeLockedAndPersistsZeroMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(FixedNow);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        using ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BlueprintDbContext> options = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseInMemoryDatabase($"blueprint-lock-race-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        await using var db = new BlueprintDbContext(options);

        var raceLock = new LockAfterFirstCallWriteLock();
        IGxPMerkleAuditService<BlueprintDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BlueprintDbContext>>();
        var compiler = new BlueprintCompilerService(
            db,
            clock,
            audit,
            raceLock,
            new ProtocolDesignImporterService(),
            new ProtocolFormCompiler());

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        var caller = new GxPCallerContext(
            "designer-lock-02",
            tenantId,
            new HashSet<string>(["sponsor_designer"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        Func<Task> act = () => compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(
                tenantId,
                studyId,
                "v1.0",
                """{"study":{"version":"1.0","name":"Race Locked Study"},"armCount":2}""",
                ["VISIT-SCREEN"],
                ["EC-001"],
                "Attempt compile when lock engages before write"),
            ct);

        await act.Should().ThrowAsync<GxPClinicalScopeLockedException>();
        raceLock.Calls.Should().Be(2);
        (await db.ProtocolBuilds.CountAsync(ct)).Should().Be(0);
        (await db.CompilationArtifacts.CountAsync(ct)).Should().Be(0);
        (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();
    }

    private sealed class AlwaysLockedClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class LockAfterFirstCallWriteLock : IGxPClinicalWriteLock
    {
        public int Calls { get; private set; }

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(++Calls == 1);
    }
}
