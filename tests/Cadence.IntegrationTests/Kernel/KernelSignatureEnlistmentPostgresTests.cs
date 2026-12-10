using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Security;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL integration tests verifying that <see cref="KernelCommandTransaction"/> enlists ambient
/// single-use <c>X-Sig-Token</c> consumption inside the active kernel PostgreSQL transaction: rolled-back commands
/// preserve the unused token for retry, and concurrent replays yield exactly one winner with zero partial writes.
/// Needs <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelSignatureEnlistmentPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private static readonly byte[] SigSecretBytes =
        Encoding.UTF8.GetBytes("kernel-sig-enlistment-postgres-test-secret-0123456789abcdef");

    private const string HmacKey = "kernel-gxp-esign-postgres-hmac-key-v1-0123456789abcdef012345"; // pragma: allowlist secret

    private static readonly FakeClock Clock = new(new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.Zero));
    private static readonly FakeGxPClock GxPClock = new(new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        if (fixture.ConnectionString is null)
        {
            return;
        }

        fixture.UnitOfWork.FaultInjector = null;
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [KernelRule("K-TX-2")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task KernelCommandRollback_PreservesUnusedSigToken_AndRetrySucceeds()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connection = fixture.ConnectionString!;
        await EnsureCoreSchemaMigratedAsync(fixture.AdminConnectionString!, fixture.AppRole!, ct);

        await using ServiceProvider provider = BuildTokenProvider(connection);
        var verifier = provider.GetRequiredService<SigTokenVerifier>();

        string token = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: "kernel-pi-rollback-1",
                Username: "Dr. Kernel Rollback",
                Roles: ["principal_investigator"],
                Action: "/api/v1/kernel/tenants/provision",
                SemanticAction: "kernel.tenant.provision"),
            Clock.UtcNow,
            SigSecretBytes);

        JwtSecurityToken verified = verifier.VerifyBound(
            token,
            "kernel-pi-rollback-1",
            new SigTokenBinding("/api/v1/kernel/tenants/provision", "kernel.tenant.provision"),
            SigSecretBytes);

        var tenantId = TenantId.New();
        var command = new ProvisionTenant(
            tenantId,
            $"TEN-RB-{tenantId.Value:N}"[..20],
            "Rollback Sig Token Tenant",
            $"idem-rb-{Guid.NewGuid():N}",
            "Verify kernel command rollback preserves X-Sig-Token");

        // 1. Inject fault at CommitStage.VaultWritten (after DB writes, right before token enlistment/commit).
        fixture.UnitOfWork.FaultInjector = stage =>
        {
            if (stage == CommitStage.VaultWritten)
            {
                throw new InvalidOperationException("Simulated kernel commit failure before token enlistment");
            }
        };

        var failedParticipant = new KernelTestTokenParticipant(verifier, verified);
        Func<Task> failedRun = async () =>
        {
            using IDisposable ambient = SigTokenTransactionAmbient.Push(failedParticipant);
            await fixture.Sender.SendAsync(command, cancellationToken: ct);
        };

        await failedRun.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Simulated kernel commit failure before token enlistment");
        failedParticipant.IsCommitted.Should().BeFalse();

        // Assert neither the kernel tenant nor core.consumed_signature_tokens was committed.
        await using (var adminDb = fixture.CreateAdminContext())
        {
            (await adminDb.Tenants.AsNoTracking().AnyAsync(t => t.Id == tenantId, ct))
                .Should().BeFalse("rolled-back kernel command must not persist tenant state");
        }

        using (IServiceScope checkScope = provider.CreateScope())
        {
            CoreSignatureTokenDbContext tokenDb = checkScope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
            (await tokenDb.ConsumedSignatureTokens.AnyAsync(t => t.TokenId == verified.Id, ct))
                .Should().BeFalse("rolled-back kernel command must not consume X-Sig-Token");
        }

        // 2. Clear fault and retry with the exact same X-Sig-Token -> commits atomically.
        fixture.UnitOfWork.FaultInjector = null;
        var retryParticipant = new KernelTestTokenParticipant(verifier, verified);
        using (SigTokenTransactionAmbient.Push(retryParticipant))
        {
            var retryResult = await fixture.Sender.SendAsync(command, cancellationToken: ct);
            retryResult.IsSuccess.Should().BeTrue(retryResult.Error?.Message);
        }

        retryParticipant.IsCommitted.Should().BeTrue();

        await using (var adminDb = fixture.CreateAdminContext())
        {
            (await adminDb.Tenants.AsNoTracking().CountAsync(t => t.Id == tenantId, ct)).Should().Be(1);
        }

        using (IServiceScope verifyScope = provider.CreateScope())
        {
            CoreSignatureTokenDbContext tokenDb = verifyScope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
            (await tokenDb.ConsumedSignatureTokens.CountAsync(t => t.TokenId == verified.Id, ct)).Should().Be(1);
        }
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [KernelRule("K-TX-2")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task KernelCommandConcurrentReplay_CommitsExactlyOnce_AndRejectsDuplicateWithZeroPartialWrites()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connection = fixture.ConnectionString!;
        await EnsureCoreSchemaMigratedAsync(fixture.AdminConnectionString!, fixture.AppRole!, ct);

        await using ServiceProvider provider = BuildTokenProvider(connection);
        var verifier = provider.GetRequiredService<SigTokenVerifier>();

        string token = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: "kernel-pi-race-1",
                Username: "Dr. Kernel Race",
                Roles: ["principal_investigator"],
                Action: "/api/v1/kernel/tenants/provision",
                SemanticAction: "kernel.tenant.provision"),
            Clock.UtcNow,
            SigSecretBytes);

        JwtSecurityToken verified = verifier.VerifyBound(
            token,
            "kernel-pi-race-1",
            new SigTokenBinding("/api/v1/kernel/tenants/provision", "kernel.tenant.provision"),
            SigSecretBytes);

        var tenant1 = TenantId.New();
        var tenant2 = TenantId.New();
        var cmd1 = new ProvisionTenant(
            tenant1,
            $"TEN-R1-{tenant1.Value:N}"[..20],
            "Race Winner Or Loser 1",
            $"idem-r1-{Guid.NewGuid():N}",
            "Concurrent kernel signature replay 1");
        var cmd2 = new ProvisionTenant(
            tenant2,
            $"TEN-R2-{tenant2.Value:N}"[..20],
            "Race Winner Or Loser 2",
            $"idem-r2-{Guid.NewGuid():N}",
            "Concurrent kernel signature replay 2");

        // Synchronize both transactions right after SaveChangesAsync so both race into token enlistment concurrently.
        using var barrier = new CountdownEvent(2);
        fixture.UnitOfWork.FaultInjector = stage =>
        {
            if (stage == CommitStage.Saved)
            {
                barrier.Signal();
                barrier.Wait(TimeSpan.FromSeconds(10));
            }
        };

        async Task RunCommandAsync(ProvisionTenant cmd)
        {
            var participant = new KernelTestTokenParticipant(verifier, verified);
            using IDisposable ambient = SigTokenTransactionAmbient.Push(participant);
            var res = await fixture.Sender.SendAsync(cmd, cancellationToken: ct);
            res.IsSuccess.Should().BeTrue(res.Error?.Message);
        }

        Task t1 = Task.Run(() => RunCommandAsync(cmd1), ct);
        Task t2 = Task.Run(() => RunCommandAsync(cmd2), ct);

        int succeeded = 0;
        int rejected = 0;
        foreach (Task task in new[] { t1, t2 })
        {
            try
            {
                await task;
                succeeded++;
            }
            catch (UnauthorizedAccessException ex) when (ex.Message == SigTokenVerifier.ReauthenticationRequired)
            {
                rejected++;
            }
        }

        succeeded.Should().Be(1, "exactly one concurrent kernel command may consume the single-use X-Sig-Token");
        rejected.Should().Be(1, "the losing concurrent kernel command must roll back and fail with REAUTHENTICATION_REQUIRED");

        await using (var adminDb = fixture.CreateAdminContext())
        {
            int committedTenants = await adminDb.Tenants.AsNoTracking()
                .CountAsync(t => t.Id == tenant1 || t.Id == tenant2, ct);
            committedTenants.Should().Be(1, "losing kernel command must leave zero partial writes");
        }

        using IServiceScope verifyScope = provider.CreateScope();
        CoreSignatureTokenDbContext tokenDb = verifyScope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
        (await tokenDb.ConsumedSignatureTokens.CountAsync(t => t.TokenId == verified.Id, ct)).Should().Be(1);
    }

    private static async Task EnsureCoreSchemaMigratedAsync(string adminConnection, string appRole, CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
            .UseNpgsql(adminConnection)
            .Options;

        await using var migrating = new CoreSignatureTokenDbContext(options);
#pragma warning disable EF1002, EF1003 // Schema and role names are test-controlled DDL identifiers; DDL cannot take parameters.
        await migrating.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS \"{CoreSignatureTokenDbContext.CoreSchemaName}\"", ct);
        await migrating.Database.MigrateAsync(ct);
        await migrating.Database.ExecuteSqlRawAsync(
            $"GRANT USAGE ON SCHEMA \"{CoreSignatureTokenDbContext.CoreSchemaName}\" TO \"{appRole}\"; " +
            $"GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA \"{CoreSignatureTokenDbContext.CoreSchemaName}\" TO \"{appRole}\";",
            ct);
#pragma warning restore EF1002, EF1003
    }

    private static ServiceProvider BuildTokenProvider(string connection)
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = connection,
                ["GXP_ESIGN_HMAC_KEY_ID"] = "kernel-v1",
                ["GXP_ESIGN_HMAC_KEY"] = HmacKey,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IClock>(Clock);
        services.AddSingleton<IGxPClock>(GxPClock);
        services.AddCadenceCoreGxP();
        services.AddCoreGxPDurableSignatureTokens(config);
        services.AddSingleton(sp => new SigTokenVerifier(sp.GetRequiredService<ISigTokenUseStore>(), Clock));
        return services.BuildServiceProvider();
    }

    private sealed class KernelTestTokenParticipant(SigTokenVerifier verifier, JwtSecurityToken verified)
        : ISigTokenTransactionParticipant
    {
        public string TokenId => verified.Id;

        public bool IsCommitted { get; private set; }

        public Task EnlistBeforeCommitAsync(
            System.Data.Common.DbConnection connection,
            System.Data.Common.DbTransaction transaction,
            CancellationToken cancellationToken) =>
            verifier.ConsumeInTransactionAsync(verified, connection, transaction, cancellationToken);

        public void MarkCommitted() => IsCommitted = true;
    }
}
