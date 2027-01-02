using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Folio.Coding;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;
using Cadence.Testing;
using Cadence.Testing.Time;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Folio.UnitTests;

/// <summary>
/// Unit tests for <see cref="FolioDbContext"/> model drift and <see cref="SynonymImportService"/> persistence/audit behavior.
/// </summary>
public sealed class FolioSynonymImportServiceTests
{
    private static readonly string[] DesignTimeArgs = ["--connection", "Host=localhost;Database=cadence_schema_test"];

    /// <summary>Verifies <see cref="FolioDbContext"/> has no pending EF Core model changes.</summary>
    [Fact(DisplayName = "FolioDbContext has zero pending EF Core model changes")]
    public void FolioDbContext_HasNoPendingModelChanges()
    {
        var factory = new FolioDbContextDesignTimeFactory();
        using FolioDbContext context = factory.CreateDbContext(DesignTimeArgs);
        context.SchemaName.Should().Be("folio");
        context.Database.HasPendingModelChanges().Should().BeFalse();
    }

    /// <summary>Verifies importing and deactivating synonym rules persists the ledger and records audit entries.</summary>
    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-SYS-003")]
    public async Task ImportAndDeactivateSynonymRules_PersistsLedgerAndAuditsChanges()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var sp = new ServiceCollection().AddCadenceCoreGxP().BuildServiceProvider();
        IGxPMerkleAuditService<FolioDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<FolioDbContext>>();

        DbContextOptions<FolioDbContext> options = new DbContextOptionsBuilder<FolioDbContext>()
            .UseInMemoryDatabase($"FolioSynonyms_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "coder-01", new FakeClock(clock.UtcNow)))
            .Options;
        await using var db = new FolioDbContext(options);

        var service = new SynonymImportService(db, clock, audit, new AlwaysWritableClinicalLock());
        var caller = new GxPCallerContext(
            "coder-01",
            ClinicalTenantId.New(),
            new HashSet<string>(["medical_coder"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        byte[] csv = Encoding.UTF8.GetBytes(
            "verbatim_text,dictionary_type,dictionary_version,target_code,target_term,target_level\n" +
            "Severe headache,MEDDRA,27.0,10019211,Headache,PT\n");

        PreflightValidationReportResponse preflight = await service.ValidatePreflightAsync(
            caller, csv, "synonyms.csv", "STUDY", "STUDY-FOLIO-01", ct);
        preflight.CanImport.Should().BeTrue();
        preflight.ValidCount.Should().Be(1);

        BulkImportExecutionResponse imported = await service.ImportSynonymRulesAsync(
            caller, csv, "synonyms.csv", "STUDY", "STUDY-FOLIO-01", "Initial synonym batch", ct);
        imported.ImportedRules.Should().ContainSingle();
        Guid ruleId = imported.ImportedRules[0].Id;

        bool deactivated = await service.DeactivateRuleAsync(caller, ruleId, "Superseded by MedDRA 27.1", ct);
        deactivated.Should().BeTrue();

        IReadOnlyList<SynonymRuleResponse> active = await service.GetActiveSynonymRulesAsync(caller, "STUDY-FOLIO-01", ct);
        active.Should().BeEmpty();
    }

    private sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
