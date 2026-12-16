using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Signatures;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Audit;

/// <summary>
/// Unit tests verifying bounded, tenant-scoped querying on <see cref="InMemoryGxPSignatureReceiptStore"/>
/// and <see cref="GxPSignatureReceiptQuery"/> (<c>WORK-NFR-710</c>).
/// </summary>
public sealed class GxPSignatureReceiptStoreListTests
{
    [Fact]
    public async Task ListAsync_FiltersByTenantEntitySignerAndTimeWindow_AndClampsLimitToMax200()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryGxPSignatureReceiptStore();
        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        DateTimeOffset t0 = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

        GxPSignatureReceipt r1 = MakeReceipt(tenantA, "pi.vance", "Observation", "OBS-100", 1, t0);
        GxPSignatureReceipt r2 = MakeReceipt(tenantA, "pi.vance", "Observation", "OBS-100", 2, t0.AddMinutes(5));
        GxPSignatureReceipt r3 = MakeReceipt(tenantA, "qa.chen", "InspectionBinder", "BND-01", 1, t0.AddMinutes(10));
        GxPSignatureReceipt otherTenant = MakeReceipt(tenantB, "pi.vance", "Observation", "OBS-100", 1, t0.AddMinutes(1));

        store.StageOrPersist(r1);
        store.StageOrPersist(r2);
        store.StageOrPersist(r3);
        store.StageOrPersist(otherTenant);

        IReadOnlyList<GxPSignatureReceipt> allTenantA = await store.ListAsync(
            tenantA,
            new GxPSignatureReceiptQuery(Limit: 500),
            ct);
        allTenantA.Should().HaveCount(3);
        allTenantA[0].SignatureId.Should().Be(r3.SignatureId);
        allTenantA[1].SignatureId.Should().Be(r2.SignatureId);
        allTenantA[2].SignatureId.Should().Be(r1.SignatureId);

        IReadOnlyList<GxPSignatureReceipt> byEntityAndKey = await store.ListAsync(
            tenantA,
            new GxPSignatureReceiptQuery(
                TargetEntity: "Observation",
                TargetEntityKey: "OBS-100",
                SignerId: "pi.vance",
                FromUtc: t0.AddMinutes(1),
                ToUtc: t0.AddMinutes(6),
                Limit: 10),
            ct);
        byEntityAndKey.Should().ContainSingle(r => r.SignatureId == r2.SignatureId);

        IReadOnlyList<GxPSignatureReceipt> bounded = await store.ListAsync(
            tenantA,
            new GxPSignatureReceiptQuery(Limit: 1),
            ct);
        bounded.Should().ContainSingle(r => r.SignatureId == r3.SignatureId);

        new GxPSignatureReceiptQuery(Limit: 999).EffectiveLimit.Should().Be(GxPSignatureReceiptQuery.MaxLimit);
        new GxPSignatureReceiptQuery(Limit: 0).EffectiveLimit.Should().Be(1);
    }

    private static GxPSignatureReceipt MakeReceipt(
        ClinicalTenantId tenantId,
        string signerId,
        string targetEntity,
        string targetEntityKey,
        int targetRevision,
        DateTimeOffset signedAtUtc) =>
        new(
            SignatureId: Guid.CreateVersion7(),
            TenantId: tenantId,
            SignerId: signerId,
            Intent: "APPROVE",
            TargetEntity: targetEntity,
            TargetEntityKey: targetEntityKey,
            TargetRevision: targetRevision,
            RecordDigest: $"sha256:digest-{targetEntityKey}-{targetRevision}",
            SignatureHash: $"hmac-{targetEntityKey}-{targetRevision}",
            SignedAtUtc: signedAtUtc,
            SignerDisplayName: signerId,
            ReasonForChange: "Unit test signature receipt");
}
