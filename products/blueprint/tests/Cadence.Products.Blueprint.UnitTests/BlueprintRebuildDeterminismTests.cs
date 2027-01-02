using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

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
/// Pilot slice CAD-3266 ("Rebuild the same synthetic protocol and compare outputs") Blueprint pipeline rebuild
/// determinism verification against the unmodified synthetic USDM 4.0.0 fixture
/// <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> (<c>SCOPE1</c>).
/// Scope: mechanics only, not device evidence.
/// Builds the fixture twice from clean state through <see cref="BlueprintCompilerService.CompileProtocolAsync"/>,
/// compares semantic schedule, compiled forms/fields, import notes, and edit-check outputs, and separates expected
/// run-scoped unstable fields from genuine semantic drift.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BlueprintRebuildDeterminismTests
{
    /// <summary>Expected SHA-256 hex digest of the unmodified <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> fixture.</summary>
    public const string ExpectedFixtureSha256 = "718965c91a369a56b5165766ea1272d57679f1b75d861ba8f98f7952a800714d"; // pragma: allowlist secret

    private static readonly DateTimeOffset Run1TimestampUtc = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Run2TimestampUtc = new(2026, 12, 23, 11, 30, 0, TimeSpan.Zero);

    /// <summary>
    /// Executes two clean-state <see cref="BlueprintCompilerService.CompileProtocolAsync"/> builds of
    /// <c>cdisc_usdm4_full_1.json</c> with fresh in-memory databases, fresh service/compiler/importer instances,
    /// fresh concept registries, and distinct <see cref="FakeGxPClock"/> timestamps for the same logical tenant/study.
    /// Proves that only run-scoped metadata (<c>BuildId</c>, <c>CompiledAtUtc</c>/<c>CreatedAt</c>, <c>AuditBlockHash</c>)
    /// differs, while every compiled artifact, checksum, semantic schedule, and import note is byte-for-byte identical.
    /// </summary>
    [Fact]
    [KernelRule("K-TIME-7")]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CleanStateDoubleRebuild_SameTenantAndStudy_SeparatesRunScopedMetadataFromZeroArtifactDrift()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string rawFixtureJson = await LoadAndVerifyPinnedFixtureAsync(ct);

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        CodeSystemId systemId = CodeSystemId.New();
        CodeSystemVersionId versionId = CodeSystemVersionId.New();

        BlueprintRebuildSnapshot run1 = await ExecuteCleanBlueprintBuildAsync(
            rawFixtureJson, tenant, study, systemId, versionId, Run1TimestampUtc, ct);
        BlueprintRebuildSnapshot run2 = await ExecuteCleanBlueprintBuildAsync(
            rawFixtureJson, tenant, study, systemId, versionId, Run2TimestampUtc, ct);

        // 1. Cataloged expected unstable fields MUST differ across independent clean builds.
        run2.Artifact.BuildId.Should().NotBe(run1.Artifact.BuildId, "BuildId is a run-scoped UUIDv7");
        run2.Artifact.CompiledAtUtc.Should().Be(Run2TimestampUtc);
        run1.Artifact.CompiledAtUtc.Should().Be(Run1TimestampUtc);
        run2.BuildRow.CreatedAt.Should().NotBe(run1.BuildRow.CreatedAt);
        run2.Record.CreatedAt.Should().NotBe(run1.Record.CreatedAt);
        run2.Artifact.AuditBlockHash.Should().NotBe(
            run1.Artifact.AuditBlockHash,
            "AuditBlockHash commits to run-scoped build_id and audit timestamp");

        // 2. Zero genuine drift: all fingerprints, checksums, and serialized artifacts are byte-for-byte identical.
        run2.Artifact.BuildFingerprint.Should().Be(run1.Artifact.BuildFingerprint);
        run2.Artifact.ScheduleOfActivitiesCount.Should().Be(6);
        run1.Artifact.ScheduleOfActivitiesCount.Should().Be(6);
        run2.Artifact.EditCheckCount.Should().Be(0);
        run1.Artifact.EditCheckCount.Should().Be(0);
        run2.Artifact.CompiledFormId.Should().Be(run1.Artifact.CompiledFormId);
        run2.Artifact.CompiledFormHash.Should().Be(run1.Artifact.CompiledFormHash);
        run2.Artifact.CanonicalUsdmSha256.Should().Be(run1.Artifact.CanonicalUsdmSha256);

        run2.BuildRow.CanonicalUsdmSha256.Should().Be(run1.BuildRow.CanonicalUsdmSha256);
        run2.BuildRow.OpenRosaSha256.Should().Be(run1.BuildRow.OpenRosaSha256);
        run2.BuildRow.DdfIrSha256.Should().Be(run1.BuildRow.DdfIrSha256);
        run2.BuildRow.OdmXmlSha256.Should().Be(run1.BuildRow.OdmXmlSha256);
        run2.BuildRow.StagedTerminologySha256.Should().Be(run1.BuildRow.StagedTerminologySha256);

        run2.Record.CanonicalUsdmJson.Should().Be(run1.Record.CanonicalUsdmJson);
        run2.Record.DdfIrJson.Should().Be(run1.Record.DdfIrJson);
        run2.Record.OpenRosaXml.Should().Be(run1.Record.OpenRosaXml);
        run2.Record.OdmXml.Should().Be(run1.Record.OdmXml);
        run2.Record.ImportNotesJson.Should().Be(run1.Record.ImportNotesJson);
        run2.Record.StagedConceptsJson.Should().Be(run1.Record.StagedConceptsJson);
        run2.Record.StagedTerminologyJson.Should().Be(run1.Record.StagedTerminologyJson);

        // 3. Semantic schedule & edit-check parity.
        AssertSemanticScheduleParity(run1.Design, run2.Design);
        AssertEditCheckParityAndDocumentScope1Gap(run1.Artifact, run1.Record);
        AssertEditCheckParityAndDocumentScope1Gap(run2.Artifact, run2.Record);
    }

    /// <summary>
    /// Executes two completely isolated clean-state builds with fresh surrogate IDs (<see cref="ClinicalTenantId"/>,
    /// <see cref="ClinicalStudyId"/>, <see cref="CodeSystemId"/>, <see cref="CodeSystemVersionId"/>) and distinct
    /// <see cref="FakeGxPClock"/> timestamps. Proves zero genuine semantic drift after exact-value replacement of
    /// only those cataloged surrogate IDs, while <c>ImportNotesJson</c> and the semantic schedule require zero masking.
    /// </summary>
    [Fact]
    [KernelRule("K-TIME-7")]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CleanStateDoubleRebuild_FreshSurrogateIds_ZeroSemanticDriftAfterExactSurrogateNormalization()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string rawFixtureJson = await LoadAndVerifyPinnedFixtureAsync(ct);

        ClinicalTenantId tenant1 = ClinicalTenantId.New();
        ClinicalStudyId study1 = ClinicalStudyId.New();
        CodeSystemId system1 = CodeSystemId.New();
        CodeSystemVersionId version1 = CodeSystemVersionId.New();

        ClinicalTenantId tenant2 = ClinicalTenantId.New();
        ClinicalStudyId study2 = ClinicalStudyId.New();
        CodeSystemId system2 = CodeSystemId.New();
        CodeSystemVersionId version2 = CodeSystemVersionId.New();

        BlueprintRebuildSnapshot run1 = await ExecuteCleanBlueprintBuildAsync(
            rawFixtureJson, tenant1, study1, system1, version1, Run1TimestampUtc, ct);
        BlueprintRebuildSnapshot run2 = await ExecuteCleanBlueprintBuildAsync(
            rawFixtureJson, tenant2, study2, system2, version2, Run2TimestampUtc, ct);

        // 1. Expected unstable environment-scoped IDs and hashes derived from them MUST differ in raw outputs.
        run2.Artifact.BuildId.Should().NotBe(run1.Artifact.BuildId);
        run2.Artifact.CompiledFormId.Should().NotBe(run1.Artifact.CompiledFormId);
        run2.Artifact.CompiledFormHash.Should().NotBe(run1.Artifact.CompiledFormHash);
        run2.Artifact.BuildFingerprint.Should().NotBe(run1.Artifact.BuildFingerprint);
        run2.Record.CanonicalUsdmJson.Should().NotBe(run1.Record.CanonicalUsdmJson);
        run2.Record.DdfIrJson.Should().NotBe(run1.Record.DdfIrJson);
        run2.Record.OpenRosaXml.Should().NotBe(run1.Record.OpenRosaXml);
        run2.Record.OdmXml.Should().NotBe(run1.Record.OdmXml);

        // 2. Unmasked byte-for-byte identity for ImportNotesJson and full semantic schedule.
        run2.Record.ImportNotesJson.Should().Be(run1.Record.ImportNotesJson);
        AssertSemanticScheduleParity(run1.Design, run2.Design);
        AssertEditCheckParityAndDocumentScope1Gap(run1.Artifact, run1.Record);
        AssertEditCheckParityAndDocumentScope1Gap(run2.Artifact, run2.Record);

        // 3. Exact-value surrogate normalization proves zero genuine drift in all compiled form & design artifacts.
        NormalizeExactStudyId(run2.Record.DdfIrJson!, study2)
            .Should().Be(NormalizeExactStudyId(run1.Record.DdfIrJson!, study1));
        NormalizeExactStudyId(run2.Record.OpenRosaXml!, study2)
            .Should().Be(NormalizeExactStudyId(run1.Record.OpenRosaXml!, study1));
        NormalizeExactStudyId(run2.Record.OdmXml!, study2)
            .Should().Be(NormalizeExactStudyId(run1.Record.OdmXml!, study1));
        NormalizeExactCanonicalSurrogates(run2.Record.CanonicalUsdmJson, run2.Design, version2)
            .Should().Be(NormalizeExactCanonicalSurrogates(run1.Record.CanonicalUsdmJson, run1.Design, version1));
        NormalizeExactTerminologySurrogates(run2.Record.StagedTerminologyJson, system2, version2)
            .Should().Be(NormalizeExactTerminologySurrogates(run1.Record.StagedTerminologyJson, system1, version1));

        // 4. StagedConcepts semantic parity: BlueprintDesignCompilationPipeline orders StagedConcepts by tenant-scoped ConceptId
        //    (UUIDv5), so cross-tenant array order is a hash permutation; semantic entries excluding ConceptId are identical.
        ExtractCanonicalStagedConcepts(run2.Record.StagedConceptsJson)
            .Should().Equal(ExtractCanonicalStagedConcepts(run1.Record.StagedConceptsJson));
    }

    private static async Task<string> LoadAndVerifyPinnedFixtureAsync(CancellationToken ct)
    {
        string fixturePath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "tests", "fixtures", "usdm", "cdisc_usdm4_full_1.json"));
        byte[] fixtureBytes = await File.ReadAllBytesAsync(fixturePath, ct);
        Convert.ToHexStringLower(SHA256.HashData(fixtureBytes)).Should().Be(ExpectedFixtureSha256);
        return await File.ReadAllTextAsync(fixturePath, ct);
    }

    private static async Task<BlueprintRebuildSnapshot> ExecuteCleanBlueprintBuildAsync(
        string rawFixtureJson,
        ClinicalTenantId tenant,
        ClinicalStudyId study,
        CodeSystemId systemId,
        CodeSystemVersionId versionId,
        DateTimeOffset compileTimestampUtc,
        CancellationToken ct)
    {
        var registry = new SeededSdtmConceptRegistry();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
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

        var (compiler, db) = CreateSut(registry, compileTimestampUtc);
        await using var dbScope = db;

        BlueprintCompilationArtifact artifact = await compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(
                tenant,
                study,
                "v1.0-cad-3266",
                rawFixtureJson,
                [],
                [],
                "CAD-3266 clean-state rebuild determinism verification",
                "usdm_json",
                "cdisc_usdm4_full_1.json"),
            ct);

        BlueprintProtocolBuild buildRow = await db.ProtocolBuilds.AsNoTracking().SingleAsync(x => x.Id == artifact.BuildId, ct);
        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.AsNoTracking().SingleAsync(x => x.BuildId == artifact.BuildId, ct);
        ProtocolDesign design = ProtocolDesignDocument.Read(record.CanonicalUsdmJson).Design!;

        return new BlueprintRebuildSnapshot(artifact, buildRow, record, design);
    }

    private static void AssertSemanticScheduleParity(ProtocolDesign first, ProtocolDesign second)
    {
        second.Epochs.Should().Equal(first.Epochs);

        var plan1 = ExpectedSchedule.Plan(first);
        var plan2 = ExpectedSchedule.Plan(second);
        plan1.Should().HaveCount(6);
        plan2.Should().Equal(plan1);

        second.PlannedActivities.Should().HaveCount(first.PlannedActivities.Count);
        for (int i = 0; i < first.PlannedActivities.Count; i++)
        {
            var a1 = first.PlannedActivities[i];
            var a2 = second.PlannedActivities[i];
            a2.Id.Should().Be(a1.Id);
            a2.Name.Should().Be(a1.Name);
            a2.EpochId.Should().Be(a1.EpochId);
            a2.Timing.Should().Be(a1.Timing);
            a2.Locations.Should().Equal(a1.Locations);
            a2.CollectionSpecIds.Should().Equal(a1.CollectionSpecIds);
        }

        var matrix1 = ScheduleOfActivities.Compile(first);
        var matrix2 = ScheduleOfActivities.Compile(second);
        matrix2.Columns.Should().HaveCount(matrix1.Columns.Count);
        for (int i = 0; i < matrix1.Columns.Count; i++)
        {
            var c1 = matrix1.Columns[i];
            var c2 = matrix2.Columns[i];
            c2.ActivityId.Should().Be(c1.ActivityId);
            c2.Name.Should().Be(c1.Name);
            c2.EpochId.Should().Be(c1.EpochId);
            c2.StudyDay.Should().Be(c1.StudyDay);
            c2.WindowBefore.Should().Be(c1.WindowBefore);
            c2.WindowAfter.Should().Be(c1.WindowAfter);
            c2.Repeating.Should().Be(c1.Repeating);
            c2.Locations.Should().Equal(c1.Locations);
            c2.Footnotes.Should().Equal(c1.Footnotes);
        }

        matrix2.Footnotes.Should().Equal(matrix1.Footnotes);
        matrix2.Rows.Should().HaveCount(matrix1.Rows.Count);
        for (int i = 0; i < matrix1.Rows.Count; i++)
        {
            var r1 = matrix1.Rows[i];
            var r2 = matrix2.Rows[i];
            r2.CollectionSpecId.Should().Be(r1.CollectionSpecId);
            r2.Name.Should().Be(r1.Name);
            r2.Frequency.Should().Be(r1.Frequency);
            r2.Columns.Should().Equal(r1.Columns);
            r2.ItemIds.Should().Equal(r1.ItemIds);
        }
    }

    private static void AssertEditCheckParityAndDocumentScope1Gap(
        BlueprintCompilationArtifact artifact,
        BlueprintCompilationArtifactRecord record)
    {
        // Known gap: SCOPE1 USDM JSON emits zero edit checks (device checks EC01-EC07 remain gated on CAD-3265).
        artifact.EditCheckCount.Should().Be(0, "known gap: SCOPE1 USDM compilation emits zero edit checks");

        var xformsDoc = XDocument.Parse(record.OpenRosaXml!);
        XNamespace xf = "http://www.w3.org/2002/xforms";
        XNamespace jr = "http://openrosa.org/javarosa";
        XNamespace or = "http://openrosa.org/xforms";
        var binds = xformsDoc.Descendants(xf + "bind").ToList();
        binds.Should().HaveCount(7);
        binds.Should().OnlyContain(b =>
            b.Attribute("relevant") == null
            && b.Attribute("constraint") == null
            && b.Attribute(jr + "constraintMsg") == null
            && b.Attribute(or + "severity") == null
            && b.Attribute(or + "code") == null);

        var odmDoc = XDocument.Parse(record.OdmXml!);
        XNamespace odm = "http://www.cdisc.org/ns/odm/v1.3";
        odmDoc.Descendants(odm + "Alias")
            .Where(a => a.Attribute("Context")?.Value is "relevant" or "constraint")
            .Should().BeEmpty();

        artifact.ImportNotes.Should().NotBeNull();
        artifact.ImportNotes!.Should().Contain(
            "conditions: conditions and conditional collection rules are not carried by the protocol design.");
    }

    private static string NormalizeExactStudyId(string content, ClinicalStudyId studyId) =>
        content.Replace(studyId.Value.ToString("D"), "<STUDY_ID>", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeExactCanonicalSurrogates(
        string canonicalUsdmJson,
        ProtocolDesign design,
        CodeSystemVersionId versionId)
    {
        string normalized = canonicalUsdmJson.Replace(
            versionId.Value.ToString("D"),
            "<CODE_SYSTEM_VERSION_ID>",
            StringComparison.OrdinalIgnoreCase);

        var distinctConcepts = design.CollectionSpecs
            .SelectMany(static s => s.Items)
            .Select(static i => (ItemId: i.Id, ConceptGuid: i.Concept.ConceptId.Value.ToString("D")))
            .GroupBy(static x => x.ConceptGuid, StringComparer.OrdinalIgnoreCase)
            .OrderBy(static g => g.Min(x => x.ItemId), StringComparer.Ordinal)
            .ToList();

        for (int i = 0; i < distinctConcepts.Count; i++)
        {
            normalized = normalized.Replace(
                distinctConcepts[i].Key,
                $"<CONCEPT_ID_{i + 1}>",
                StringComparison.OrdinalIgnoreCase);
        }

        return normalized;
    }

    private static string NormalizeExactTerminologySurrogates(
        string stagedTerminologyJson,
        CodeSystemId systemId,
        CodeSystemVersionId versionId) =>
        stagedTerminologyJson
            .Replace(systemId.Value.ToString("D"), "<CODE_SYSTEM_ID>", StringComparison.OrdinalIgnoreCase)
            .Replace(versionId.Value.ToString("D"), "<CODE_SYSTEM_VERSION_ID>", StringComparison.OrdinalIgnoreCase);

    private static List<CanonicalStagedConcept> ExtractCanonicalStagedConcepts(string stagedConceptsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(stagedConceptsJson);
        return [.. doc.RootElement
            .EnumerateArray()
            .Select(static e => new CanonicalStagedConcept(
                Origin: e.GetProperty("Origin").GetString()!,
                ExternalCode: e.GetProperty("ExternalCode").ValueKind == JsonValueKind.Null ? null : e.GetProperty("ExternalCode").GetString(),
                Kind: e.GetProperty("Kind").GetString()!,
                PreferredLabel: e.GetProperty("PreferredLabel").GetString()!,
                Definition: e.GetProperty("Definition").GetString()!))
            .OrderBy(static c => c.PreferredLabel, StringComparer.Ordinal)
            .ThenBy(static c => c.Definition, StringComparer.Ordinal)];
    }

    private static (BlueprintCompilerService Compiler, BlueprintDbContext Db) CreateSut(
        IConceptRegistry conceptRegistry,
        DateTimeOffset compileTimestampUtc)
    {
        var clock = new FakeGxPClock(compileTimestampUtc);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BlueprintDbContext> dbOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseInMemoryDatabase($"blueprint-rebuild-determinism-{Guid.NewGuid():N}")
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
            "designer-cad-3266",
            tenantKey,
            new HashSet<string>(["sponsor_designer"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    private sealed record BlueprintRebuildSnapshot(
        BlueprintCompilationArtifact Artifact,
        BlueprintProtocolBuild BuildRow,
        BlueprintCompilationArtifactRecord Record,
        ProtocolDesign Design);

    private sealed record CanonicalStagedConcept(
        string Origin,
        string? ExternalCode,
        string Kind,
        string PreferredLabel,
        string Definition);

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
