using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Testing;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Blueprint.UnitTests;

/// <summary>
/// Pilot slice CAD-3263 ("Capture expected visits and visit windows from the protocol") Blueprint pipeline
/// verification against the unmodified synthetic USDM 4.0.0 fixture
/// <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> (<c>SCOPE1</c>).
/// Scope: mechanics only, not device evidence.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BlueprintScheduleExpectationsTests
{
    private const string ExpectedFixtureSha256 = "718965c91a369a56b5165766ea1272d57679f1b75d861ba8f98f7952a800714d"; // pragma: allowlist secret

    /// <summary>
    /// Compiles the unmodified <c>cdisc_usdm4_full_1.json</c> fixture through <see cref="BlueprintCompilerService"/>
    /// and verifies that the persisted canonical <see cref="ProtocolDesign"/> yields the exact expected visit order,
    /// study days, window bounds, assessment links, and unsupported schedule construct notes.
    /// </summary>
    [Fact]
    [KernelRule("K-TIME-7")]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CompileProtocol_CdiscUsdm4Full1_ProducesExpectedScheduleWindowsAssessmentLinksAndUnsupportedNotes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new SeededSdtmConceptRegistry();
        var (compiler, db) = CreateSut(registry);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        CodeSystemId systemId = CodeSystemId.New();
        CodeSystemVersionId versionId = CodeSystemVersionId.New();

        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(systemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open),
            new CodeSystemVersionView(
                versionId,
                systemId,
                KnownCodeSystems.SdtmCt,
                "2024-09-27",
                new DateOnly(2024, 9, 27),
                LicenseClass.Open,
                "sha256:sdtm-2024-09-27",
                4),
            [
                new CodeSystemEntryView(versionId, "C16576", "Female", "C66731", "F", null, []),
                new CodeSystemEntryView(versionId, "C17998", "Unknown", "C66731", "U", null, []),
                new CodeSystemEntryView(versionId, "C20197", "Male", "C66731", "M", null, []),
                new CodeSystemEntryView(versionId, "C45908", "Intersex", "C66731", "INTERSEX", null, []),
            ]);

        string fixturePath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "tests", "fixtures", "usdm", "cdisc_usdm4_full_1.json"));
        byte[] fixtureBytes = await File.ReadAllBytesAsync(fixturePath, ct);
        Convert.ToHexStringLower(SHA256.HashData(fixtureBytes)).Should().Be(ExpectedFixtureSha256);
        string rawFixtureJson = await File.ReadAllTextAsync(fixturePath, ct);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(
                tenant,
                study,
                "v1.0-cad-3263",
                rawFixtureJson,
                [],
                [],
                "CAD-3263 expected visits, windows, and assessment links verification",
                "usdm_json",
                "cdisc_usdm4_full_1.json"),
            ct);

        compiled.ScheduleOfActivitiesCount.Should().Be(6);
        compiled.ImportNotes.Should().NotBeNull();
        compiled.ImportNotes!.Should().OnlyHaveUniqueItems().And.Contain(
        [
            "Timing_2: the part of PT15M shorter than a day is not carried.",
            "Timing_2: the part of PT4H shorter than a day is not carried.",
            "ScheduledDecisionInstance_1: decisions and other non-activity instances are not carried.",
            "conditions: conditions and conditional collection rules are not carried by the protocol design.",
            "activities: USDM does not say why data is collected; items have no purpose until an author adds one (K-PROT-3).",
            "encounters: transition rules (3: Encounter_1 start and end, Encounter_3 start) are not carried by the protocol design.",
            "elements: transition rules (10: StudyElement_1 start and end, StudyElement_2 start and end, StudyElement_3 start and end, StudyElement_5 start and end, StudyElement_4 start and end) are not carried by the protocol design.",
            "Activity_2: definedProcedures (2: Stress procedure, 6MWT) are not carried by the protocol design; only Biomedical Concepts become items.",
            "ScheduleTimeline_1: entryCondition 'Potential subject identified' is not carried by the protocol design.",
            "ScheduleTimeline_1: timeline exits (1) are not carried by the protocol design.",
        ]);

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        ProtocolDesign design = ProtocolDesignDocument.Read(record.CanonicalUsdmJson).Design!;

        ExpectedSchedule.Plan(design).Should().Equal(
            new PlannedVisit("ScheduledActivityInstance_1", "E1", "StudyEpoch_1", 1, -2, 0, 0),
            new PlannedVisit("ScheduledActivityInstance_2", "E2", "StudyEpoch_2", 2, 1, 0, 0),
            new PlannedVisit("ScheduledActivityInstance_3", "E3", "StudyEpoch_3", 3, 1, 0, 0),
            new PlannedVisit("ScheduledActivityInstance_4", "E4", "StudyEpoch_3", 3, 15, 1, 1),
            new PlannedVisit("ScheduledActivityInstance_5", "E5", "StudyEpoch_3", 3, 29, 1, 1),
            new PlannedVisit("ScheduledActivityInstance_6", "E6", "StudyEpoch_4", 4, 43, 3, 3));

        var matrix = ScheduleOfActivities.Compile(design);
        matrix.Rows.Select(r => (r.CollectionSpecId, r.Name, Columns: string.Join(",", r.Columns), ItemCount: r.ItemIds.Count))
            .Should().Equal(
                ("Activity_1", "Demographics", "0", 4),
                ("Activity_2", "Procedures", "0,1,2,3,5", 0),
                ("Activity_3", "Optional Weight", "0,3", 1),
                ("Activity_4", "Optional", "4", 2));
    }

    private static (BlueprintCompilerService Compiler, BlueprintDbContext Db) CreateSut(IConceptRegistry conceptRegistry)
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BlueprintDbContext> dbOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseInMemoryDatabase($"blueprint-schedule-expectations-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new BlueprintDbContext(dbOptions);

        IGxPMerkleAuditService<BlueprintDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BlueprintDbContext>>();
        var compiler = new BlueprintCompilerService(
            db,
            clock,
            audit,
            AlwaysWritableClinicalLock.Instance,
            new ProtocolDesignImporterService(),
            new ProtocolFormCompiler(),
            conceptRegistry);
        return (compiler, db);
    }

    private static GxPCallerContext DesignerCaller(ClinicalTenantId tenantKey) =>
        new(
            "designer-cad-3263",
            tenantKey,
            new HashSet<string>(["sponsor_designer"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    private sealed class SeededSdtmConceptRegistry : IConceptRegistry
    {
        private readonly List<(TenantId Tenant, CodeSystemView System)> _systems = [];
        private readonly List<(TenantId Tenant, CodeSystemVersionView Version, IReadOnlyList<CodeSystemEntryView> Entries)> _versions = [];

        public void SeedVersion(
            TenantId tenant,
            CodeSystemView system,
            CodeSystemVersionView version,
            IReadOnlyList<CodeSystemEntryView> entries)
        {
            _systems.Add((tenant, system));
            _versions.Add((tenant, version, entries));
        }

        public Task<ConceptVersionView?> ResolveAsync(TenantId tenant, ConceptRef concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<ConceptVersionView?> GetCurrentAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<ConceptVersionView?> FindBiomedicalConceptAsync(TenantId tenant, string cdiscConceptCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<CodeSystemView?> FindCodeSystemAsync(TenantId tenant, string codeSystemUri, CancellationToken cancellationToken = default) =>
            Task.FromResult(_systems
                .Where(s => s.Tenant == tenant && string.Equals(s.System.Uri, codeSystemUri, StringComparison.Ordinal))
                .Select(static s => s.System)
                .FirstOrDefault());

        public Task<CodeSystemVersionView?> GetCodeSystemVersionAsync(TenantId tenant, CodeSystemVersionId versionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_versions
                .Where(v => v.Tenant == tenant && v.Version.Id == versionId)
                .Select(static v => v.Version)
                .FirstOrDefault());

        public Task<CodeSystemVersionView?> FindCodeSystemVersionAsync(TenantId tenant, string codeSystemUri, string version, CancellationToken cancellationToken = default) =>
            Task.FromResult(_versions
                .Where(v => v.Tenant == tenant
                    && string.Equals(v.Version.CodeSystemUri, codeSystemUri, StringComparison.Ordinal)
                    && string.Equals(v.Version.Version, version, StringComparison.Ordinal))
                .Select(static v => v.Version)
                .FirstOrDefault());

        public Task<IReadOnlyList<CodeSystemEntryView>> LookupAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default)
        {
            var match = _versions.FirstOrDefault(v => v.Tenant == tenant && v.Version.Id == coding.CodeSystemVersionId);
            return Task.FromResult<IReadOnlyList<CodeSystemEntryView>>(
                match.Entries is null
                    ? []
                    : match.Entries.Where(e => string.Equals(e.Code, coding.Code, StringComparison.Ordinal)).ToList());
        }

        public Task<IReadOnlyList<CodeSystemEntryView>> GetGroupAsync(TenantId tenant, CodeSystemVersionId version, string groupCode, CancellationToken cancellationToken = default)
        {
            var match = _versions.FirstOrDefault(v => v.Tenant == tenant && v.Version.Id == version);
            return Task.FromResult<IReadOnlyList<CodeSystemEntryView>>(
                match.Entries is null
                    ? []
                    : match.Entries.Where(e => string.Equals(e.GroupCode, groupCode, StringComparison.Ordinal)).ToList());
        }

        public Task<IReadOnlyList<ConceptMappingView>> ResolveCodingAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);

        public Task<IReadOnlyList<ConceptMappingView>> GetMappingsAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);
    }
}
