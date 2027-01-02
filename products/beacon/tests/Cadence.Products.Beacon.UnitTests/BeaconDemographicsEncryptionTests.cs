using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Products.Beacon.Subjects;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

/// <summary>
/// Unit tests proving per-tenant HKDF-SHA256 envelope encryption, per-record random DEKs,
/// tenant+subject AAD binding, fail-closed tamper handling without PII leakage, and zero decryption
/// during standard pseudonymous subject reads.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BeaconDemographicsEncryptionTests
{
    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public void HkdfKeyProvider_DerivesDistinctPerTenantKeks_FromSameMasterKey()
    {
        byte[] masterKey = RandomNumberGenerator.GetBytes(32);
        var provider = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions { KeyBase64 = Convert.ToBase64String(masterKey) }));

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();

        DemographicsKey keyA = provider.CurrentKey(tenantA);
        DemographicsKey keyB = provider.CurrentKey(tenantB);

        keyA.Id.Should().StartWith("local-v2-");
        keyA.Id.Should().Be(keyB.Id);
        keyA.Material.Should().HaveCount(32);
        keyB.Material.Should().HaveCount(32);
        keyA.Material.Should().NotEqual(keyB.Material);
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public void EncryptDecrypt_RoundTripsPayload_UsesFreshDekPerCall_AndEnforcesTenantAndSubjectAadIsolation()
    {
        byte[] masterKey = RandomNumberGenerator.GetBytes(32);
        var keyProvider = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions { KeyBase64 = Convert.ToBase64String(masterKey) }));
        var service = new AesGcmDemographicsEncryptionService(keyProvider);

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        BeaconSubjectId subject1 = BeaconSubjectId.New();
        BeaconSubjectId subject2 = BeaconSubjectId.New();

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["name"] = "Alice Synthetic",
            ["birthdate"] = "1985-04-12",
            ["gender"] = "F",
            ["race"] = "White",
        };

        string envelopeA1 = service.Encrypt(tenantA, subject1, payload);
        string envelopeA1Second = service.Encrypt(tenantA, subject1, payload);
        string envelopeB1 = service.Encrypt(tenantB, subject1, payload);

        envelopeA1.Should().NotBe(envelopeA1Second);
        envelopeA1.Should().NotBe(envelopeB1);
        envelopeA1.Should().NotContain("Alice Synthetic");
        envelopeA1.Should().NotContain("1985-04-12");

        using (JsonDocument doc = JsonDocument.Parse(envelopeA1))
        {
            doc.RootElement.GetProperty("v").GetInt32().Should().Be(2);
            doc.RootElement.GetProperty("key_id").GetString().Should().StartWith("local-v2-");
            doc.RootElement.GetProperty("wrapped_dek").GetString().Should().NotBeNullOrWhiteSpace();
            doc.RootElement.GetProperty("ciphertext").GetString().Should().NotBeNullOrWhiteSpace();
        }

        Dictionary<string, object?> decrypted = service.Decrypt(tenantA, subject1, envelopeA1);
        decrypted["name"].Should().Be("Alice Synthetic");
        decrypted["birthdate"].Should().Be("1985-04-12");
        decrypted["gender"].Should().Be("F");
        decrypted["race"].Should().Be("White");

        // Cross-tenant ciphertext swap must fail deterministically without leaking PII or ciphertext.
        Action crossTenantDecrypt = () => service.Decrypt(tenantB, subject1, envelopeA1);
        DemographicsDecryptionFailedException tenantEx = crossTenantDecrypt.Should()
            .Throw<DemographicsDecryptionFailedException>().Which;
        tenantEx.Message.Should().NotContain("Alice Synthetic");
        tenantEx.Message.Should().NotContain(envelopeA1);

        // Cross-subject ciphertext swap within the same tenant must fail deterministically.
        Action crossSubjectDecrypt = () => service.Decrypt(tenantA, subject2, envelopeA1);
        DemographicsDecryptionFailedException subjectEx = crossSubjectDecrypt.Should()
            .Throw<DemographicsDecryptionFailedException>().Which;
        subjectEx.Message.Should().NotContain("Alice Synthetic");
        subjectEx.Message.Should().NotContain(envelopeA1);
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public void Decrypt_RejectsTamperedCiphertext_UnknownKeyId_AndCorruptedBase64Blob()
    {
        byte[] masterKey = RandomNumberGenerator.GetBytes(32);
        var service = new AesGcmDemographicsEncryptionService(
            new HkdfDemographicsKeyProvider(
                Options.Create(new DemographicsEncryptionOptions { KeyBase64 = Convert.ToBase64String(masterKey) })));

        ClinicalTenantId tenant = ClinicalTenantId.New();
        BeaconSubjectId subject = BeaconSubjectId.New();
        string envelope = service.Encrypt(tenant, subject, new Dictionary<string, object?> { ["name"] = "Bob Test" });

        using JsonDocument doc = JsonDocument.Parse(envelope);
        string keyId = doc.RootElement.GetProperty("key_id").GetString()!;
        byte[] wrappedDek = Convert.FromBase64String(doc.RootElement.GetProperty("wrapped_dek").GetString()!);
        byte[] ciphertext = Convert.FromBase64String(doc.RootElement.GetProperty("ciphertext").GetString()!);

        byte[] tamperedCt = [.. ciphertext];
        tamperedCt[^1] ^= 0xFF;
        string tamperedEnvelope = JsonSerializer.Serialize(new
        {
            v = 2,
            key_id = keyId,
            wrapped_dek = Convert.ToBase64String(wrappedDek),
            ciphertext = Convert.ToBase64String(tamperedCt),
        });

        Action decryptTampered = () => service.Decrypt(tenant, subject, tamperedEnvelope);
        decryptTampered.Should().Throw<DemographicsDecryptionFailedException>();

        string unknownKeyEnvelope = JsonSerializer.Serialize(new
        {
            v = 2,
            key_id = "local-v2-0000000000000000",
            wrapped_dek = Convert.ToBase64String(wrappedDek),
            ciphertext = Convert.ToBase64String(ciphertext),
        });
        Action decryptUnknownKey = () => service.Decrypt(tenant, subject, unknownKeyEnvelope);
        decryptUnknownKey.Should().Throw<DemographicsDecryptionFailedException>();

        string corruptedBase64Blob = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        Action decryptCorrupted = () => service.Decrypt(tenant, subject, corruptedBase64Blob);
        decryptCorrupted.Should().Throw<DemographicsDecryptionFailedException>();
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public void Decrypt_ReadsLegacyV1Blob_AndFlagsEnvelopeUpgrade()
    {
        byte[] masterKey = RandomNumberGenerator.GetBytes(32);
        var service = new AesGcmDemographicsEncryptionService(
            new HkdfDemographicsKeyProvider(
                Options.Create(new DemographicsEncryptionOptions { KeyBase64 = Convert.ToBase64String(masterKey) })));

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["name"] = "Legacy Participant",
            ["birthdate"] = "1979-03-14",
            ["gender"] = "M",
        };
        string legacyV1Blob = EncryptLegacyV1(masterKey, payload);

        service.RequiresEnvelopeUpgrade(legacyV1Blob).Should().BeTrue();

        ClinicalTenantId tenant = ClinicalTenantId.New();
        BeaconSubjectId subject = BeaconSubjectId.New();
        Dictionary<string, object?> decrypted = service.Decrypt(tenant, subject, legacyV1Blob);
        decrypted["name"].Should().Be("Legacy Participant");
        decrypted["birthdate"].Should().Be("1979-03-14");
        decrypted["gender"].Should().Be("M");

        string upgradedV2 = service.Encrypt(tenant, subject, decrypted);
        service.RequiresEnvelopeUpgrade(upgradedV2).Should().BeFalse();
        service.Decrypt(tenant, subject, upgradedV2)["name"].Should().Be("Legacy Participant");
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public void KeyRotation_RevealsOldRecordsUnderRetiredKey_AndWritesNewRecordsUnderCurrentKey()
    {
        string keyABase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyBBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        ClinicalTenantId tenant = ClinicalTenantId.New();
        BeaconSubjectId subjectA = BeaconSubjectId.New();
        BeaconSubjectId subjectB = BeaconSubjectId.New();

        var providerA = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions { KeyBase64 = keyABase64 }));
        var serviceA = new AesGcmDemographicsEncryptionService(providerA);

        string keyAId = providerA.CurrentKey(tenant).Id;
        string envelopeFromA = serviceA.Encrypt(tenant, subjectA, new Dictionary<string, object?>
        {
            ["name"] = "Pre-Rotation Subject",
            ["birthdate"] = "1982-11-05",
        });

        // Rotate active key to B while retaining key A in RetiredKeysBase64 for decryption only.
        var providerB = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions
            {
                KeyBase64 = keyBBase64,
                RetiredKeysBase64 = [keyABase64],
            }));
        var serviceB = new AesGcmDemographicsEncryptionService(providerB);
        string keyBId = providerB.CurrentKey(tenant).Id;
        keyBId.Should().NotBe(keyAId);

        // Old record wrapped under key A still decrypts cleanly and is flagged for lazy re-encryption.
        serviceB.RequiresEnvelopeUpgrade(envelopeFromA).Should().BeTrue();
        Dictionary<string, object?> revealedOld = serviceB.Decrypt(tenant, subjectA, envelopeFromA);
        revealedOld["name"].Should().Be("Pre-Rotation Subject");
        revealedOld["birthdate"].Should().Be("1982-11-05");

        // New records are written with key B's id and do not require upgrade.
        string envelopeFromB = serviceB.Encrypt(tenant, subjectB, new Dictionary<string, object?>
        {
            ["name"] = "Post-Rotation Subject",
        });
        serviceB.RequiresEnvelopeUpgrade(envelopeFromB).Should().BeFalse();
        using (JsonDocument doc = JsonDocument.Parse(envelopeFromB))
        {
            doc.RootElement.GetProperty("key_id").GetString().Should().Be(keyBId);
        }

        serviceB.Decrypt(tenant, subjectB, envelopeFromB)["name"].Should().Be("Post-Rotation Subject");

        // Once key A is removed from retired keys, records wrapped under A fail closed.
        var providerBOnly = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions { KeyBase64 = keyBBase64 }));
        var serviceBOnly = new AesGcmDemographicsEncryptionService(providerBOnly);
        Action decryptWithoutRetired = () => serviceBOnly.Decrypt(tenant, subjectA, envelopeFromA);
        decryptWithoutRetired.Should().Throw<DemographicsDecryptionFailedException>();
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public async Task RevealDemographics_LazilyReEncryptsRetiredKeyV2Envelope_UnderCurrentKeyInSameTransaction()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string keyABase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyBBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        ClinicalTenantId tenant = ClinicalTenantId.New();

        var providerA = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions { KeyBase64 = keyABase64 }));
        var encryptorA = new AesGcmDemographicsEncryptionService(providerA);
        string keyAId = providerA.CurrentKey(tenant).Id;

        var providerB = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions
            {
                KeyBase64 = keyBBase64,
                RetiredKeysBase64 = [keyABase64],
            }));
        var encryptorB = new AesGcmDemographicsEncryptionService(providerB);
        string keyBId = providerB.CurrentKey(tenant).Id;

        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 13, 18, 0, 0, TimeSpan.Zero));
        var sp = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();

        await using var sqlite = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
        await sqlite.OpenAsync(ct);

        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(sqlite)
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.Sqlite)
            .AddInterceptors(new GxPAuditInterceptor(() => "crc-01", new FakeClock(clock.UtcNow)))
            .Options;
        await using var db = new BeaconDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var caller = new GxPCallerContext(
            "crc-01",
            tenant,
            new HashSet<string>(["CRC"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-01"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        // Enroll under key A.
        var serviceUnderA = new BeaconSubjectService(db, clock, audit, encryptorA, AlwaysWritableClinicalLock.Instance);
        Result<SubjectResponse> created = await serviceUnderA.CreateAsync(
            caller,
            new SubjectCreateRequest(
                "SUBJ-ROTATE-01",
                "STUDY-01",
                "SITE-01",
                new DemographicsPayload("Rotated Subject", "1986-07-19", "F", "White"),
                StratFactors: null),
            "Initial enrollment under key A",
            ct);
        created.IsSuccess.Should().BeTrue();

        ClinicalSubject beforeReveal = await db.ClinicalSubjects.AsNoTracking()
            .SingleAsync(s => s.Id == new BeaconSubjectId(created.Value!.Id), ct);
        using (JsonDocument envA = JsonDocument.Parse(beforeReveal.EncryptedDemographics!))
        {
            envA.RootElement.GetProperty("key_id").GetString().Should().Be(keyAId);
        }

        // Rotate to key B (with key A retired) and reveal: must decrypt and lazily re-encrypt under key B.
        var serviceUnderB = new BeaconSubjectService(db, clock, audit, encryptorB, AlwaysWritableClinicalLock.Instance);
        Result<SubjectDemographicsRevealResponse> revealed = await serviceUnderB.RevealDemographicsAsync(
            caller,
            "SUBJ-ROTATE-01",
            "Verify identity post key rotation",
            ct);
        revealed.IsSuccess.Should().BeTrue();
        revealed.Value!.Demographics["name"].Should().Be("Rotated Subject");
        revealed.Value.Demographics["birthdate"].Should().Be("1986-07-19");

        ClinicalSubject afterReveal = await db.ClinicalSubjects.AsNoTracking()
            .SingleAsync(s => s.Id == new BeaconSubjectId(created.Value!.Id), ct);
        using (JsonDocument envB = JsonDocument.Parse(afterReveal.EncryptedDemographics!))
        {
            envB.RootElement.GetProperty("key_id").GetString().Should().Be(keyBId);
        }

        // After removing key A completely, the lazily re-encrypted row still decrypts under key B alone.
        var encryptorBOnly = new AesGcmDemographicsEncryptionService(
            new HkdfDemographicsKeyProvider(
                Options.Create(new DemographicsEncryptionOptions { KeyBase64 = keyBBase64 })));
        encryptorBOnly.Decrypt(tenant, afterReveal.Id, afterReveal.EncryptedDemographics!)["name"]
            .Should().Be("Rotated Subject");
    }

    private static string EncryptLegacyV1(byte[] rawKey, IReadOnlyDictionary<string, object?> payload)
    {
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(payload); // deid-ignore
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[16];
        using var aes = new AesGcm(rawKey, 16);
        aes.Encrypt(nonce, plaintext, ciphertext, tag);
        byte[] output = new byte[12 + ciphertext.Length + 16];
        nonce.CopyTo(output, 0);
        ciphertext.CopyTo(output, 12);
        tag.CopyTo(output, 12 + ciphertext.Length);
        return Convert.ToBase64String(output);
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public async Task StandardSubjectReads_NeverInvokeDemographicsDecrypt()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        var sp = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();

        var spyEncryptor = Substitute.For<IDemographicsEncryptionService>();
        spyEncryptor.Encrypt(
                Arg.Any<ClinicalTenantId>(),
                Arg.Any<BeaconSubjectId>(),
                Arg.Any<IReadOnlyDictionary<string, object?>>())
            .Returns("{\"v\":2,\"key_id\":\"k\",\"wrapped_dek\":\"d\",\"ciphertext\":\"c\"}");

        await using var sqlite = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
        await sqlite.OpenAsync(ct);

        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(sqlite)
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.Sqlite)
            .AddInterceptors(new GxPAuditInterceptor(() => "crc-01", new FakeClock(clock.UtcNow)))
            .Options;
        await using var db = new BeaconDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var service = new BeaconSubjectService(db, clock, audit, spyEncryptor, AlwaysWritableClinicalLock.Instance);
        var caller = new GxPCallerContext(
            "crc-01",
            ClinicalTenantId.New(),
            new HashSet<string>(["CRC"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-01"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        Result<SubjectResponse> created = await service.CreateAsync(
            caller,
            new SubjectCreateRequest(
                "SUBJ-NO-DECRYPT-01",
                "STUDY-01",
                "SITE-01",
                new DemographicsPayload("Confidential Name", "1992-08-01", "F", "Asian"),
                StratFactors: new Dictionary<string, object?> { ["age_group"] = "18-64" }),
            "Screen subject",
            ct);
        created.IsSuccess.Should().BeTrue();
        created.Value!.Demographics.Should().BeNull();
        created.Value.StratFactors.Should().ContainKey("age_group");

        Result<SubjectListResponse> listed = await service.ListAsync(caller, "STUDY-01", "SITE-01", null, 50, 0, null, ct);
        listed.IsSuccess.Should().BeTrue();
        listed.Value!.Items.Should().ContainSingle().Which.Demographics.Should().BeNull();

        Result<SubjectDetailResponse> detail = await service.GetDetailAsync(caller, "SUBJ-NO-DECRYPT-01", ct);
        detail.IsSuccess.Should().BeTrue();
        detail.Value!.Demographics.Should().BeNull();

        spyEncryptor.DidNotReceiveWithAnyArgs().Decrypt(default, default, default!);
    }
}
