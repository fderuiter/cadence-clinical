using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Tenancy;
using Cadence.Platform.Host;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Products.Beacon.Subjects;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Beacon;

/// <summary>
/// Unit qualification tests for <see cref="IGxPIdentityResidencyPort"/>, <see cref="KernelIdentityResidencyPort"/>,
/// and <see cref="BeaconSubjectService"/> demographics residency enforcement (<c>CORE-NFR-714</c> Assertion 4).
/// </summary>
[Trait("Category", "Unit")]
public sealed class BeaconResidencyPortTests
{
    [Fact(DisplayName = "UnavailableIdentityResidencyPort_FailsClosedByDefault")]
    public async Task UnavailableIdentityResidencyPortFailsClosedByDefault()
    {
        var services = new ServiceCollection();
        services.AddCadenceCoreGxP();
        using var provider = services.BuildServiceProvider();

        IGxPIdentityResidencyPort port = provider.GetRequiredService<IGxPIdentityResidencyPort>();
        GxPResidencyCheckResult result = await port.EnsureResidencyAsync(ClinicalTenantId.New(), TestContext.Current.CancellationToken);

        result.IsAllowed.Should().BeFalse();
        result.Reason.Should().Contain("fail-closed");
    }

    [Fact(DisplayName = "KernelIdentityResidencyPort_AllowsInRegionAndUnrestricted_DeniesMismatchAndMissing")]
    public async Task KernelIdentityResidencyPortAllowsInRegionAndUnrestrictedDeniesMismatchAndMissing()
    {
        var ct = TestContext.Current.CancellationToken;
        var euTenant = ClinicalTenantId.New();
        var usTenant = ClinicalTenantId.New();
        var unrestrictedTenant = ClinicalTenantId.New();
        var missingTenant = ClinicalTenantId.New();

        var reader = new StubTenantResidencyReader(new Dictionary<Guid, TenantResidency>
        {
            [euTenant.Value] = new TenantResidency("EU"),
            [usTenant.Value] = new TenantResidency("US"),
            [unrestrictedTenant.Value] = new TenantResidency(null),
        });
        var sealer = new IdentitySealer(new StubVaultKeyProvider("EU"));
        var port = new KernelIdentityResidencyPort(reader, sealer);

        (await port.EnsureResidencyAsync(euTenant, ct)).IsAllowed.Should().BeTrue();
        (await port.EnsureResidencyAsync(unrestrictedTenant, ct)).IsAllowed.Should().BeTrue();

        GxPResidencyCheckResult mismatch = await port.EnsureResidencyAsync(usTenant, ct);
        mismatch.IsAllowed.Should().BeFalse();
        mismatch.TenantResidency.Should().Be("US");
        mismatch.VaultRegion.Should().Be("EU");

        GxPResidencyCheckResult missing = await port.EnsureResidencyAsync(missingTenant, ct);
        missing.IsAllowed.Should().BeFalse();
    }

    [Fact(DisplayName = "BeaconDemographics_UpdateRevealDelete_FailClosedWith409OnResidencyMismatch_ZeroDecryptionOrMutation")]
    public async Task BeaconDemographicsFailClosedWith409OnResidencyMismatchZeroDecryptionOrMutation()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);

        var options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(conn)
            .Options;
        await using var db = new BeaconDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var clock = new FixedClock(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        await using var sp = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();
        string keyBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var realEncryptor = new AesGcmDemographicsEncryptionService(
            new HkdfDemographicsKeyProvider(Options.Create(new DemographicsEncryptionOptions { KeyBase64 = keyBase64 })));
        var spyEncryptor = new SpyDemographicsEncryptionService(realEncryptor);

        var tenantId = ClinicalTenantId.New();
        var caller = new GxPCallerContext(
            "crc@beacon.test",
            tenantId,
            new HashSet<string>(["CRC"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-RES-1"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        // Seed a subject with encrypted demographics while in-region.
        var allowPort = new ToggleableResidencyPort(allow: true);
        var service = new BeaconSubjectService(db, clock, audit, spyEncryptor, residencyPort: allowPort);
        Result<SubjectResponse> created = await service.CreateAsync(
            caller,
            new SubjectCreateRequest(
                "SUBJ-RES-001",
                "STUDY-RES-1",
                "SITE-01",
                Demographics: new DemographicsPayload("Jane Doe", "1980-05-01", "F", null)),
            "Initial screening",
            ct);
        created.IsSuccess.Should().BeTrue();
        string originalCiphertext = (await db.ClinicalSubjects.AsNoTracking().SingleAsync(ct)).EncryptedDemographics!;

        // In-region reveal succeeds.
        Result<SubjectDemographicsRevealResponse> inRegionReveal = await service.RevealDemographicsAsync(
            caller, "SUBJ-RES-001", "In-region safety follow-up", ct);
        inRegionReveal.IsSuccess.Should().BeTrue();
        inRegionReveal.Value!.Demographics["name"]?.ToString().Should().Be("Jane Doe");

        // Now switch to out-of-region: Update, Reveal, and Delete must all fail closed with 409 BEACON.RESIDENCY_MISMATCH
        // and perform zero encrypt/decrypt calls or mutations.
        allowPort.Allow = false;
        int encryptBefore = spyEncryptor.EncryptCalls;
        int decryptBefore = spyEncryptor.DecryptCalls;

        Result<SubjectResponse> blockedUpdate = await service.UpdateDemographicsAsync(
            caller,
            "SUBJ-RES-001",
            new SubjectDemographicsUpdateRequest(new DemographicsPayload("Changed Name", null, null, null), null),
            "Out-of-region update attempt",
            ct);
        blockedUpdate.IsFailure.Should().BeTrue();
        blockedUpdate.Error!.Code.Should().Be("BEACON.RESIDENCY_MISMATCH");
        blockedUpdate.Error.Type.Should().Be(ErrorType.Conflict);

        Result<SubjectDemographicsRevealResponse> blockedReveal = await service.RevealDemographicsAsync(
            caller, "SUBJ-RES-001", "Out-of-region reveal attempt", ct);
        blockedReveal.IsFailure.Should().BeTrue();
        blockedReveal.Error!.Code.Should().Be("BEACON.RESIDENCY_MISMATCH");
        blockedReveal.Error.Type.Should().Be(ErrorType.Conflict);

        Result<SubjectResponse> blockedDelete = await service.DeleteDemographicsAsync(
            caller, "SUBJ-RES-001", "Out-of-region delete attempt", ct);
        blockedDelete.IsFailure.Should().BeTrue();
        blockedDelete.Error!.Code.Should().Be("BEACON.RESIDENCY_MISMATCH");
        blockedDelete.Error.Type.Should().Be(ErrorType.Conflict);

        spyEncryptor.EncryptCalls.Should().Be(encryptBefore, "out-of-region update must not encrypt");
        spyEncryptor.DecryptCalls.Should().Be(decryptBefore, "out-of-region reveal must not decrypt");
        (await db.ClinicalSubjects.AsNoTracking().SingleAsync(ct)).EncryptedDemographics.Should().Be(originalCiphertext);
    }

    private sealed class StubTenantResidencyReader(IReadOnlyDictionary<Guid, TenantResidency> map) : ITenantResidencyReader
    {
        public Task<TenantResidency?> FindAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult(map.TryGetValue(tenant.Value, out var residency) ? residency : null);
    }

    private sealed class StubVaultKeyProvider(string? region) : IVaultKeyProvider
    {
        private static readonly byte[] DummyKey = new byte[32];

        public string? Region => region;

        public VaultKey CurrentKey(TenantId tenant) => new("stub-k1", [.. DummyKey]);

        public VaultKey Key(TenantId tenant, string keyId) => new(keyId, [.. DummyKey]);

        public byte[] BlindIndexKey(TenantId tenant) => [.. DummyKey];
    }

    private sealed class ToggleableResidencyPort(bool allow) : IGxPIdentityResidencyPort
    {
        public bool Allow { get; set; } = allow;

        public Task<GxPResidencyCheckResult> EnsureResidencyAsync(ClinicalTenantId tenantId, CancellationToken cancellationToken) =>
            Task.FromResult(Allow
                ? GxPResidencyCheckResult.Allowed("EU", "EU")
                : GxPResidencyCheckResult.Denied("Tenant data residency 'US' does not match vault region 'EU'.", "US", "EU"));
    }

    private sealed class FixedClock(DateTimeOffset now) : IGxPClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class SpyDemographicsEncryptionService(IDemographicsEncryptionService inner) : IDemographicsEncryptionService
    {
        public int EncryptCalls { get; private set; }

        public int DecryptCalls { get; private set; }

        public string Encrypt(ClinicalTenantId tenantId, BeaconSubjectId subjectId, IReadOnlyDictionary<string, object?> payload)
        {
            EncryptCalls++;
            return inner.Encrypt(tenantId, subjectId, payload);
        }

        public Dictionary<string, object?> Decrypt(ClinicalTenantId tenantId, BeaconSubjectId subjectId, string ciphertextEnvelope)
        {
            DecryptCalls++;
            return inner.Decrypt(tenantId, subjectId, ciphertextEnvelope);
        }

        public bool RequiresEnvelopeUpgrade(string ciphertextEnvelope) => inner.RequiresEnvelopeUpgrade(ciphertextEnvelope);
    }
}
