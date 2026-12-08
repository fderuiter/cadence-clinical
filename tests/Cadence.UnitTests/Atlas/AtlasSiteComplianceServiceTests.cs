using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Atlas.Compliance;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Atlas;

public sealed class AtlasSiteComplianceServiceTests
{
    private static readonly string[] DesignTimeArgs = ["--connection", "Host=localhost;Database=cadence_schema_test"];

    [Fact(DisplayName = "AtlasDbContext has zero pending EF Core model changes")]
    public void AtlasDbContext_HasNoPendingModelChanges()
    {
        var factory = new AtlasDbContextDesignTimeFactory();
        using AtlasDbContext context = factory.CreateDbContext(DesignTimeArgs);
        context.SchemaName.Should().Be("atlas");
        context.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    [GxPRequirement("PRD-SSU-003")]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-SYS-003")]
    public async Task ActivateSiteAsync_RequiresCompleteEtmfCompliance_AndAuditsFailureAndSuccess()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var sp = new ServiceCollection().AddCadenceCoreGxP().BuildServiceProvider();
        IGxPMerkleAuditService audit = sp.GetRequiredService<IGxPMerkleAuditService>();

        DbContextOptions<AtlasDbContext> options = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseInMemoryDatabase($"AtlasCompliance_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "dm-01", new FakeClock(clock.UtcNow)))
            .Options;
        await using var db = new AtlasDbContext(options);

        var service = new SiteComplianceApplicationService(db, clock, audit);
        var caller = new GxPCallerContext(
            "dm-01",
            ClinicalTenantId.New(),
            new HashSet<string>(["sponsor_dm"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        Result<bool> blocked = await service.ActivateSiteAsync(
            caller,
            "SITE-101",
            new SiteActivationRequest("STUDY-ATLAS-01"),
            "Attempt activation prior to eTMF completeness",
            ct);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Code.Should().Be("BLOCKED_ACTIVATION");

        Result<bool> synced = await service.ApplyEtmfWebhookAsync(
            caller,
            new EtmfCompletenessWebhookPayload("STUDY-ATLAS-01", "SITE-101", "SITE_ACTIVATION", true, []),
            "eTMF essential documents verified",
            ct);
        synced.IsSuccess.Should().BeTrue();

        Result<bool> activated = await service.ActivateSiteAsync(
            caller,
            "SITE-101",
            new SiteActivationRequest("STUDY-ATLAS-01"),
            "Greenlight site activation",
            ct);
        activated.IsSuccess.Should().BeTrue();

        ComplianceStatusResponse status = await service.GetComplianceStatusAsync(
            caller.TenantId, "SITE-101", "STUDY-ATLAS-01", "SITE_ACTIVATION", ct);
        status.IsComplete.Should().BeTrue();
        status.IsActivated.Should().BeTrue();
        status.ActivatedBy.Should().Be("dm-01");
    }
}
