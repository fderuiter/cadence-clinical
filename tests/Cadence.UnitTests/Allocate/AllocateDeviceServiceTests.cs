using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Devices;
using Cadence.Products.Allocate.Persistence;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Allocate;

public sealed class AllocateDeviceServiceTests
{
    private const string ValidGs1Udi = "(01)00850006789016(17)281231(10)LOTDEV1(21)SN-001";

    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public async Task RegisterInventoryAsync_WithGs1Barcode_ParsesUdiAndPersistsInventory()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        var service = CreateService(db, clock);

        IReadOnlyList<DeviceInventoryResponse> created = await service.RegisterInventoryAsync(
            AllocateTestHelper.Caller("supply-01"),
            new DeviceInventoryCreateRequest("STUDY-DEV-01", "SITE-01", "CardioPump", "00850006789016", "LOTDEV1", RawBarcode: ValidGs1Udi),
            TestContext.Current.CancellationToken);

        created.Should().ContainSingle();
        created[0].UdiDi.Should().Be("00850006789016");
        created[0].SerialNumber.Should().Be("SN-001");
        created[0].Status.Should().Be("AVAILABLE");
    }

    [Fact]
    [GxPRequirement("PRD-DEV-003")]
    public async Task DispenseDeviceAsync_AvailableUnit_Succeeds_AndBlocksQuarantinedUnit()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        var service = CreateService(db, clock);
        var caller = AllocateTestHelper.Caller("crc-01");

        IReadOnlyList<DeviceInventoryResponse> units = await service.RegisterInventoryAsync(
            caller,
            new DeviceInventoryCreateRequest("STUDY-DEV-02", "SITE-01", "InfusionPump", "00850006789012", "LOT-Q1", SerialNumber: "SER-Q", Quantity: 2),
            TestContext.Current.CancellationToken);

        DeviceDispensationResponse dispensed = await service.DispenseDeviceAsync(
            caller,
            new DeviceDispensationRequest("STUDY-DEV-02", "SITE-01", "SUBJ-01", DeviceInventoryId: units[0].Id),
            TestContext.Current.CancellationToken);
        dispensed.Status.Should().Be("DISPENSED");

        await service.InitiateQuarantineAsync(
            caller,
            new DeviceQuarantineCreateRequest("STUDY-DEV-02", "SITE-01", "Recalled seal batch", "DEVICE_SERIAL", DeviceInventoryId: units[1].Id, SerialNumber: "SER-Q-2"),
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DispenseDeviceAsync(
            caller,
            new DeviceDispensationRequest("STUDY-DEV-02", "SITE-01", "SUBJ-02", DeviceInventoryId: units[1].Id),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    [GxPRequirement("PRD-DEV-002")]
    public async Task LogDeficiencyAsync_CouldLeadToSade_AutoQuarantinesAndAssignsSafetyCaseCode()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        var service = CreateService(db, clock);
        var caller = AllocateTestHelper.Caller("pi-01");

        IReadOnlyList<DeviceInventoryResponse> units = await service.RegisterInventoryAsync(
            caller,
            new DeviceInventoryCreateRequest("STUDY-DEV-03", "SITE-01", "PumpX", "00850006789012", "LOT-SADE", SerialNumber: "SN-SADE"),
            TestContext.Current.CancellationToken);

        DeviceDeficiencyResponse deficiency = await service.LogDeficiencyAsync(
            caller,
            new DeviceDeficiencyCreateRequest(
                "STUDY-DEV-03", "SITE-01", "00850006789012", "LOT-SADE",
                "Unexpected occlusion alarm failure", FakeClock.DefaultStart, FakeClock.DefaultStart,
                SubjectCode: "SUBJ-99", DeviceInventoryId: units[0].Id, SerialNumber: "SN-SADE",
                CouldLeadToSade: true, QuarantineScope: "LOT_AT_SITE"),
            TestContext.Current.CancellationToken);

        deficiency.QuarantineTriggered.Should().BeTrue();
        deficiency.SafetyCaseCode.Should().StartWith("SADE-");

        DeviceInvestigationSummaryResponse summary = await service.GetInvestigationSummaryAsync(
            caller, "STUDY-DEV-03", ct: TestContext.Current.CancellationToken);
        summary.QuarantinedDevices.Should().Be(1);
        summary.OpenSafetyCases.Should().Be(1);
        summary.SadeCount.Should().Be(1);
        summary.ActiveQuarantines.Should().Be(1);
    }

    [Fact]
    [GxPRequirement("PRD-DEV-003")]
    public async Task ReleaseQuarantineAsync_RestoresDeviceAvailability()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        var service = CreateService(db, clock);
        var caller = AllocateTestHelper.Caller("qa-01");

        IReadOnlyList<DeviceInventoryResponse> units = await service.RegisterInventoryAsync(
            caller,
            new DeviceInventoryCreateRequest("STUDY-DEV-04", "SITE-01", "PumpY", "00850006789012", "LOT-REL", SerialNumber: "SN-REL"),
            TestContext.Current.CancellationToken);

        DeviceQuarantineResponse q = await service.InitiateQuarantineAsync(
            caller,
            new DeviceQuarantineCreateRequest("STUDY-DEV-04", "SITE-01", "Inspection hold", "DEVICE_SERIAL", DeviceInventoryId: units[0].Id, SerialNumber: "SN-REL"),
            TestContext.Current.CancellationToken);

        DeviceQuarantineResponse released = await service.ReleaseQuarantineAsync(
            caller,
            new DeviceQuarantineReleaseRequest(q.Id, "Calibration verified", "sig-token"),
            TestContext.Current.CancellationToken);

        released.Status.Should().Be("RELEASED");
        IReadOnlyList<DeviceInventoryResponse> available = await service.ListInventoryAsync(
            caller, "STUDY-DEV-04", "SITE-01", "AVAILABLE", null, null, null, TestContext.Current.CancellationToken);
        available.Should().ContainSingle(d => d.Id == units[0].Id);
    }

    private static AllocateDeviceService CreateService(AllocateDbContext db, TestGxPClock clock) =>
        new(db, new PermissiveScopeGuard(), clock, new AllowAllWriteLock(), new NullAllocateDeviceEventPublisher());
}
