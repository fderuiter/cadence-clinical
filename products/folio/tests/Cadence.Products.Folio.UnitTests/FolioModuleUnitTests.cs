using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Folio.Persistence.Migrations;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.Products.Folio.UnitTests;

/// <summary>
/// Unit proofs for Cadence Folio module registration (canonical EDC consolidated onto <c>Cadence.Products.Folio.Ecrf</c>,
/// scoped durable eSource/form-reader services, zero volatile EDC singletons), Core enrollment transition rules,
/// FolioDbContext RLS DDL, and zero Allocate coupling.
/// </summary>
public sealed class FolioModuleUnitTests
{
    private static ServiceProvider CreateServiceProvider(FakeGxPClock? clock = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock ?? new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        services.AddCadenceCoreGxP();
        services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, UnlockedClinicalWriteLock>());
        return services.BuildServiceProvider();
    }

    private sealed class UnlockedClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private static GxPCallerContext SiteCoordinatorCaller(ClinicalTenantId tenantKey, string actorId = "crc-site-01") =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    /// <summary>Verifies Folio registers scoped eSource/form-reader services and contains no retired in-memory EDC singletons.</summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-TX-1")]
    public void FolioModule_RegistersScopedESourceAndFormReader_AndRetiresInMemoryEdcSingletons()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = "Host=localhost;Database=cadence_unit_test;Username=postgres;Password=postgres",
            })
            .Build();
        new FolioModule().RegisterServices(services, config);

        services.Should().ContainSingle(d =>
            d.ServiceType == typeof(IFolioESourceService) && d.Lifetime == ServiceLifetime.Scoped);
        services.Should().ContainSingle(d =>
            d.ServiceType == typeof(IFolioFormReader) && d.Lifetime == ServiceLifetime.Scoped);
        services.Should().ContainSingle(d =>
            d.ServiceType == typeof(IFolioEnrollmentSyncService) && d.Lifetime == ServiceLifetime.Scoped);

        Assembly folioAssembly = typeof(FolioModule).Assembly;
        string[] retiredTypes = ["FolioFormService", "FolioEditCheckService", "FolioQueryService", "FolioSdvService"];
        folioAssembly.GetTypes()
            .Select(static t => t.Name)
            .Should().NotContain(name => retiredTypes.Contains(name, StringComparer.Ordinal));
    }

    /// <summary>Verifies Core enrollment status transitions enforce the state machine and assign gap-free enrollment numbers.</summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-TX-1")]
    public async Task CoreEnrollmentStatusTransitions_EnforceStateMachineAndAssignGapFreeEnrollmentNumbers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider sp = CreateServiceProvider();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        GxPCallerContext caller = SiteCoordinatorCaller(tenantKey);

        IGxPEnrollmentService enrollments = sp.GetRequiredService<IGxPEnrollmentService>();

        GxPEnrollmentRecord subjA = await enrollments.ScreenAsync(
            caller,
            new GxPScreenEnrollmentRequest(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), "SUBJ-001", "Initial screening"),
            ct);
        GxPEnrollmentRecord subjB = await enrollments.ScreenAsync(
            caller,
            new GxPScreenEnrollmentRequest(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), "SUBJ-002", "Initial screening"),
            ct);

        subjA.Status.Should().Be(GxPEnrollmentStatus.Screening);
        subjA.EnrollmentNumber.Should().BeNull();

        GxPEnrollmentRecord enrolledA = await enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, subjA.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Eligibility confirmed"),
            ct);
        GxPEnrollmentRecord enrolledB = await enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, subjB.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Eligibility confirmed"),
            ct);

        enrolledA.EnrollmentNumber.Should().Be(1);
        enrolledB.EnrollmentNumber.Should().Be(2);

        // Terminal transition blocks any subsequent move.
        GxPEnrollmentRecord activeA = await enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, subjA.EnrollmentId, GxPEnrollmentStatus.Active, "Treatment started"),
            ct);
        GxPEnrollmentRecord completedA = await enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, activeA.EnrollmentId, GxPEnrollmentStatus.Completed, "Study finished"),
            ct);
        completedA.Status.Should().Be(GxPEnrollmentStatus.Completed);

        Func<Task> illegalMove = () => enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, completedA.EnrollmentId, GxPEnrollmentStatus.Active, "Illegal reopen"),
            ct);
        await illegalMove.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>Verifies InitialFolioSchema enables forced tenant RLS on all Folio tables.</summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void FolioDbContext_InitialMigration_EnablesForcedTenantRlsOnAllTables()
    {
        var migration = new InitialFolioSchema();
        List<string> upSql = migration.UpOperations
            .OfType<SqlOperation>()
            .Select(static op => op.Sql)
            .ToList();

        string[] expectedTables =
        [
            "audit_log_entries",
            "folio_form_records",
            "folio_edit_check_results",
            "folio_query_records",
            "folio_sdv_verifications",
            "folio_esource_attestations",
        ];

        foreach (string table in expectedTables)
        {
            upSql.Should().Contain(GxPTenantRlsSql.EnableForTenantColumn(FolioDbContext.FolioSchemaName, table));
        }
    }

    /// <summary>Verifies Folio and Folio.Contracts assemblies have zero references to Allocate.</summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void FolioAssembly_HasZeroReferenceToAllocate()
    {
        Assembly folioAssembly = typeof(FolioModule).Assembly;
        Assembly contractsAssembly = typeof(IFolioESourceService).Assembly;

        folioAssembly.GetReferencedAssemblies()
            .Select(static a => a.Name)
            .Should().NotContain(name => name != null && name.Contains("Allocate", StringComparison.OrdinalIgnoreCase));
        contractsAssembly.GetReferencedAssemblies()
            .Select(static a => a.Name)
            .Should().NotContain(name => name != null && name.Contains("Allocate", StringComparison.OrdinalIgnoreCase));
    }
}
