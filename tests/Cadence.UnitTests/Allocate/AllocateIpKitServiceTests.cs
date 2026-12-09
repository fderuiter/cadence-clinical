using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.SupplyCustody;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.UnitTests.Allocate;

public sealed class AllocateIpKitServiceTests
{
    [Fact]
    [GxPRequirement("PRD-SCM-006")]
    public async Task ValidateAndReconcile_DetectsLotMismatch_QuarantinesKit_AndIssuesSignedCertificate()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        var service = new AllocateIpKitService(db, AllocateTestHelper.CreateProtector(), new PermissiveScopeGuard(), clock, new AllowAllWriteLock());
        var caller = AllocateTestHelper.Caller("pharmacist-01");

        await service.SeedSiteInventoryAsync(
            caller,
            "STUDY-KIT-01",
            "SITE-01",
            [
                new IpKitSeedItem("KIT-1001", "LOT-A1", FakeClock.DefaultStart.AddDays(90)),
                new IpKitSeedItem("KIT-1002", "LOT-A2", FakeClock.DefaultStart.AddDays(90)),
            ],
            "Seed initial site inventory",
            TestContext.Current.CancellationToken);

        IpKitScanValidateResponse validScan = await service.ValidateScannedBarcodeAsync(
            caller,
            new IpKitScanValidateRequest("KIT-1001", "STUDY-KIT-01", "SITE-01", "LOT-A1"),
            TestContext.Current.CancellationToken);
        validScan.IsValid.Should().BeTrue();
        validScan.IsLotMatch.Should().BeTrue();

        IpKitScanValidateResponse mismatchScan = await service.ValidateScannedBarcodeAsync(
            caller,
            new IpKitScanValidateRequest("KIT-1001", "STUDY-KIT-01", "SITE-01", "LOT-WRONG"),
            TestContext.Current.CancellationToken);
        mismatchScan.IsValid.Should().BeFalse();
        mismatchScan.Status.Should().Be("LOT_MISMATCH");

        IpKitReconciliationBatchResponse batch = await service.ProcessBatchReconciliationAsync(
            caller,
            new IpKitBatchReconciliationRequest(
                "STUDY-KIT-01",
                "SITE-01",
                [
                    new IpKitItemReconcileRequest("KIT-1001", "LOT-A1", "LOT-A1", 0.0, 0.0, "RETURNED_USED", "Completed dosing"),
                    new IpKitItemReconcileRequest("KIT-1002", "LOT-BAD", "LOT-A2", 5.0, 50.0, "RETURNED_UNUSED", "Lot discrepancy on return"),
                ]),
            TestContext.Current.CancellationToken);

        batch.TotalKits.Should().Be(2);
        batch.QuarantinedKits.Should().Be(1);
        batch.Certificate.DigitalSignature.Should().NotBeNullOrWhiteSpace();

        IpKitCertificateResponse? cert = await service.GetCertificateAsync(caller, batch.CertificateId, TestContext.Current.CancellationToken);
        cert.Should().NotBeNull();
        cert!.KitNumbers.Should().BeEquivalentTo("KIT-1001", "KIT-1002");
    }

    [Fact]
    [GxPRequirement("PRD-SUB-003")]
    public async Task SeedSiteInventoryAsync_StoresEncryptedTreatmentArmForArmMatchedDispensation()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        var protector = AllocateTestHelper.CreateProtector();
        var service = new AllocateIpKitService(db, protector, new PermissiveScopeGuard(), clock, new AllowAllWriteLock());
        var caller = AllocateTestHelper.Caller("supply-mgr-01");

        IReadOnlyList<IpKitInventoryResponse> seeded = await service.SeedSiteInventoryAsync(
            caller,
            "STUDY-KIT-02",
            "SITE-02",
            [new IpKitSeedItem("KIT-2001", "LOT-B1", FakeClock.DefaultStart.AddDays(60), "AVAILABLE", null, null, "Active")],
            "Seed blinded arm kit",
            TestContext.Current.CancellationToken);

        seeded.Should().ContainSingle(k => k.KitNumber == "KIT-2001" && k.Status == "AVAILABLE");

        AllocateIpKitItem stored = await db.IpKitInventoryItems.AsNoTracking()
            .SingleAsync(k => k.KitNumber == "KIT-2001", TestContext.Current.CancellationToken);
        stored.TreatmentArm.Should().NotBeNullOrWhiteSpace();
        stored.TreatmentArm.Should().StartWith("enc:v1:");
        stored.TreatmentArm.Should().NotContain("Active");
        AllocateIpKitService.RevealKitArm(protector, caller.TenantId, "STUDY-KIT-02", "SITE-02", "KIT-2001", stored.TreatmentArm!)
            .Should().Be("Active");

        IReadOnlyList<string> sites = await service.GetExistingKitSitesAsync(
            caller, "STUDY-KIT-02", ["KIT-2001"], TestContext.Current.CancellationToken);
        sites.Should().Equal("SITE-02");
    }
}
