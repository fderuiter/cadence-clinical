using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Security;
using Cadence.Testing.Time;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Cadence.UnitTests.Allocate;

internal sealed class TestGxPClock(DateTimeOffset? start = null) : IGxPClock
{
    public FakeClock Inner { get; } = new(start ?? FakeClock.DefaultStart);

    public DateTimeOffset UtcNow => Inner.UtcNow;
}

internal sealed class AllowAllWriteLock(bool isWritable = true) : IGxPClinicalWriteLock
{
    public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
        Task.FromResult(isWritable);
}

internal sealed class PermissiveScopeGuard : IGxPScopeGuard
{
    public GxPCallerContext ResolveCaller(HttpContext httpContext) =>
        throw new NotSupportedException();

    public bool CanAccessStudy(GxPCallerContext caller, string studyCode) =>
        caller.AssignedStudies.Contains("*") || caller.AssignedStudies.Contains(studyCode);

    public bool CanAccessSite(GxPCallerContext caller, string siteCode) =>
        caller.AssignedSites.Contains("*") || caller.AssignedSites.Contains(siteCode);

    public bool CanAccessParticipant(GxPCallerContext caller, string participantSubject) =>
        !caller.IsParticipant || string.Equals(caller.ParticipantSubject, participantSubject, StringComparison.OrdinalIgnoreCase);
}

internal static class AllocateTestHelper
{
    internal static readonly ClinicalTenantId DefaultTenant = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));
    internal const string TestGatewaySecret = "cadence-test-gateway-secret-for-unit-tests-0001"; // pragma: allowlist secret
    internal static readonly string TestRandomizationKeyBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("0123456789ABCDEF0123456789ABCDEF")); // pragma: allowlist secret
    internal static readonly string TestCgtBarcodeKeyBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("FEDCBA9876543210FEDCBA9876543210")); // pragma: allowlist secret

    internal static GxPCallerContext Caller(
        string actorId = "user-01",
        string role = "Clinical Lead",
        string study = "*",
        string site = "*") =>
        new(
            ActorId: actorId,
            TenantId: DefaultTenant,
            Roles: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { role },
            AssignedSites: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { site },
            AssignedStudies: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { study },
            IsParticipant: false,
            ParticipantSubject: null);

    internal static AllocateDbContext CreateInMemoryDb(FakeClock? clock = null, string actor = "user-01")
    {
        FakeClock effectiveClock = clock ?? new FakeClock();
        DbContextOptions<AllocateDbContext> options = new DbContextOptionsBuilder<AllocateDbContext>()
            .UseInMemoryDatabase($"AllocateTest_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => actor, effectiveClock))
            .Options;
        return new AllocateDbContext(options);
    }

    internal static IAllocationProtector CreateProtector(string? keyBase64 = null) =>
        new AesGcmAllocationProtector(Options.Create(new AllocationProtectionOptions
        {
            KeyBase64 = keyBase64 ?? TestRandomizationKeyBase64
        }));

    internal static IConfiguration CreateConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GATEWAY_SECRET"] = TestGatewaySecret,
                [AllocationProtectionOptions.ConfigurationKey] = TestRandomizationKeyBase64,
                [CgtBarcodeProtectionOptions.ConfigurationKey] = TestCgtBarcodeKeyBase64,
            })
            .Build();

    internal static string CreateStepUpToken(
        string userId,
        string action,
        string semanticAction,
        string? batchId = null,
        string role = "Site CRC",
        DateTimeOffset? issuedAt = null)
    {
        DateTimeOffset iat = issuedAt ?? FakeClock.DefaultStart;
        var header = new Dictionary<string, string> { ["alg"] = "HS256", ["typ"] = "JWT" };
        var payload = new Dictionary<string, object?>
        {
            ["typ"] = "sig",
            ["sig_ver"] = "v3",
            ["sub"] = userId,
            ["jti"] = Guid.NewGuid().ToString("N"),
            ["action"] = action,
            ["semantic_action"] = semanticAction,
            ["iat"] = iat.ToUnixTimeSeconds(),
            ["exp"] = iat.AddSeconds(60).ToUnixTimeSeconds(),
            ["roles"] = new[] { role },
            ["batch_id"] = batchId ?? string.Empty
        };

        string headerB64 = Base64Url(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(header)));
        string payloadB64 = Base64Url(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)));
        string signingInput = $"{headerB64}.{payloadB64}";
        byte[] sig = HMACSHA256.HashData(Encoding.UTF8.GetBytes(TestGatewaySecret), Encoding.UTF8.GetBytes(signingInput));
        return $"{signingInput}.{Base64Url(sig)}";
    }

    internal static string SignCgtBarcode(
        string studyCode,
        string siteCode,
        string subjectCode,
        string din,
        string? batchId = null,
        byte[]? secretKey = null)
    {
        byte[] key = secretKey ?? Convert.FromBase64String(TestCgtBarcodeKeyBase64);
        string barcodeId = $"BC-{Guid.NewGuid():N}"[..14];
        string createdAt = FakeClock.DefaultStart.ToString("O");
        string canonical = $"BARCODE_ID:{barcodeId}|STUDY:{studyCode}|SITE:{siteCode}|SUBJ:{subjectCode}|DIN:{din}|BATCH:{batchId ?? ""}|TIME:{createdAt}";
        string hash = Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(canonical)));

        var dict = new Dictionary<string, string?>
        {
            ["barcode_id"] = barcodeId,
            ["study_id"] = studyCode,
            ["site_id"] = siteCode,
            ["subject_id"] = subjectCode,
            ["din"] = din,
            ["batch_id"] = batchId ?? string.Empty,
            ["created_at"] = createdAt,
            ["crypto_hash"] = hash,
        };
        return Base64Url(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(dict)));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
