using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Validation;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Testing;
using Cadence.TestSupport.Kernel.Rules;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel.Rules;

/// <summary>
/// Rule packs as data (spec §10.1): the pack format is strict and cites public sources (K-RULE-2), the evaluator
/// applies only the rules that fit the context, and evaluation is deterministic (K-RULE-4).
/// </summary>
public class RulePackTests
{
    private static readonly DateOnly AsOf = new(2026, 9, 30);

    private static readonly RuleEvaluationContext Standardization = new(ValidationStage.Standardization, AsOf)
    {
        Standard = "SDTMIG",
        StandardVersion = "3.4",
    };

    [Fact(DisplayName = "RulePack_Json_RoundTripsThroughTheLibraryContentFormat")]
    [Trait("Category", "Unit")]
    public void RulePackJsonRoundTripsThroughTheLibraryContentFormat()
    {
        var pack = SampleRulePacks.Sample();

        var json = RulePackJson.ToJson(pack);
        var read = RulePackJson.Parse(json);

        RulePackJson.ToJson(read).GetRawText().Should().Be(json.GetRawText());
        read.Rules.Select(r => r.Id).Should().Equal("R1", "R2", "R3", "R4");
        read.Rules[0].Citation.Should().Be(pack.Rules[0].Citation);
        read.Rules[2].Effective.Should().Be(pack.Rules[2].Effective);
        new RulePackContentValidator().Validate(json).Should().BeEmpty();
    }

    [Theory(DisplayName = "RulePack_InvalidContent_ReportsEveryProblem")]
    [Trait("Category", "Unit")]
    [KernelRule("K-RULE-2")]
    [InlineData("citation", "null", "citation: required. Every rule cites the public document it implements (K-RULE-2).")]
    [InlineData("citation", """{"document":"Pinnacle 21 Community validator rules"}""", "cites a vendor's validator")]
    [InlineData("citation", """{"document":"FDA Validator Rules","uri":"ftp://x"}""", "is not an http(s) URI")]
    [InlineData("severity", "\"Fatal\"", "\"Fatal\" is not one of Error, Warning, Notice")]
    [InlineData("applicability", """{"stage":"Lock"}""", "\"Lock\" is not one of Design, Collection")]
    [InlineData("applicability", """{"stage":"Design","standardVersion":"3.4"}""", "standardVersion: needs a standard")]
    [InlineData("condition", """{"op":"??","args":[]}""", "rules[0].condition: unknown operator")]
    [InlineData("version", "0", "version: required, a whole number from 1")]
    [InlineData("id", "\" R1\"", "must be non-blank text")]
    [InlineData("effective", """{"from":"2025-01-01","until":"2024-01-01"}""", "\"until\" must be after \"from\"")]
    [InlineData("colour", "\"red\"", "unknown property \"colour\"")]
    public void RulePackInvalidContentReportsEveryProblem(string property, string value, string expected)
    {
        var rule = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(RulePackJson.ToJson(SampleRulePacks.Sample()).GetProperty("rules")[0].GetRawText())!;
        rule[property] = JsonDocument.Parse(value).RootElement;
        var json = JsonDocument.Parse($$"""{"authority":"CDISC","title":"T","rules":[{{JsonSerializer.Serialize(rule)}}]}""").RootElement;

        var (pack, problems) = RulePackJson.Read(json);

        pack.Should().BeNull();
        problems.Should().Contain(p => p.Contains(expected, StringComparison.Ordinal));
        new RulePackContentValidator().Validate(json).Should().Equal(problems);
    }

    [Fact(DisplayName = "RulePack_DuplicateRuleIds_AreRejected")]
    [Trait("Category", "Unit")]
    public void RulePackDuplicateRuleIdsAreRejected()
    {
        var pack = SampleRulePacks.Sample();
        var json = RulePackJson.ToJson(pack with { Rules = [pack.Rules[0], pack.Rules[0] with { Version = 2 }] });

        RulePackJson.Read(json).Problems.Should().ContainSingle().Which.Should().Contain("rule \"R1\" appears 2 times");
    }

    [Fact(DisplayName = "RulePackContentValidator_IsTheRulePackKind")]
    [Trait("Category", "Unit")]
    public void RulePackContentValidatorIsTheRulePackKind() =>
        new RulePackContentValidator().Kind.Should().Be(LibraryItemKind.RulePack);

    [Fact(DisplayName = "Evaluator_AppliesOnlyRulesThatFitTheContext_InRecordThenRuleOrder")]
    [Trait("Category", "Unit")]
    public void EvaluatorAppliesOnlyRulesThatFitTheContextInRecordThenRuleOrder()
    {
        var records = new[]
        {
            Record("VITALS", "row-1", ("SYS", 90m), ("DIA", 100m)),
            Record("VITALS", "row-2", ("SYS", 120m), ("DIA", 80m)),
            Record("OTHER", "row-3", ("SYS", 50m), ("DIA", 60m)),
        };

        var violations = new DotNetRuleEvaluator().Evaluate(SampleRulePacks.Sample(), Standardization, records);

        // R1 (VITALS only) flags row-1; R2 (any dataset) flags row-1 and row-3; R3 is not yet effective; R4 is a
        // design-stage rule.
        violations.Select(v => (v.RecordKey, v.RuleId)).Should().Equal(("row-1", "R1"), ("row-1", "R2"), ("row-3", "R2"));
        violations[0].Observed.Should().Equal(new ObservedValue("SYS", RuleValue.FromNumber(90m)), new ObservedValue("DIA", RuleValue.FromNumber(100m)));
        violations[0].Severity.Should().Be(ValidationSeverity.Error);
        violations[0].Explanation.Should().Be("Systolic below diastolic.");
        violations[0].RuleVersion.Should().Be(3);

        new DotNetRuleEvaluator().Evaluate(SampleRulePacks.Sample(), Standardization with { AsOf = new DateOnly(2027, 1, 1) }, records)
            .Select(v => v.RuleId).Should().Contain("R3", "R3 is effective from 2027");
        new DotNetRuleEvaluator().Evaluate(SampleRulePacks.Sample(), Standardization with { Standard = "SENDIG" }, records)
            .Select(v => v.RuleId).Should().NotContain("R1", "R1 applies to SDTMIG only");
        new DotNetRuleEvaluator().Evaluate(SampleRulePacks.Sample(), new RuleEvaluationContext(ValidationStage.Design, AsOf), records)
            .Select(v => v.RuleId).Distinct().Should().Equal("R4");
    }

    /// <summary>
    /// K-RULE-4 as a property over generated packs and records: the same rule versions over the same records give the
    /// same violations, whether evaluated twice, record by record, under another culture, by a fresh evaluator, or
    /// after the pack is written to its stored JSON form and read back.
    /// @req:PRD-CRF-004
    /// </summary>
    [Fact(DisplayName = "Evaluator_IsDeterministic_OverGeneratedPacksAndRecords")]
    [GxPRequirement("PRD-CRF-004")]
    [Trait("Category", "Unit")]
    [KernelRule("K-RULE-4")]
    public void EvaluatorIsDeterministicOverGeneratedPacksAndRecords()
    {
        for (var seed = 1; seed <= 200; seed++)
        {
            var random = new Random(seed);
            var pack = RandomRuleGenerator.Pack(random, rules: 8);
            var records = RandomRuleGenerator.Records(random, count: 40);
            var evaluator = new DotNetRuleEvaluator();
            var context = new RuleEvaluationContext(ValidationStage.Collection, AsOf);

            var expected = Describe(evaluator.Evaluate(pack, context, records));

            Describe(evaluator.Evaluate(pack, context, records)).Should().Equal(expected, $"seed {seed}: a second run");
            Describe(records.SelectMany(r => evaluator.Evaluate(pack, context, [r]))).Should().Equal(expected, $"seed {seed}: record by record");
            Describe(new DotNetRuleEvaluator().Evaluate(RulePackJson.Parse(RulePackJson.ToJson(pack)), context, records))
                .Should().Equal(expected, $"seed {seed}: the stored form");
            foreach (var culture in new[] { "tr-TR", "de-DE", "ar-SA", "ja-JP" })
            {
                Describe(UnderCulture(culture, () => new DotNetRuleEvaluator().Evaluate(pack, context, records)))
                    .Should().Equal(expected, $"seed {seed}: culture {culture}");
            }
        }
    }

    [Fact(DisplayName = "RandomRuleGenerator_ProducesViolations_SoTheDeterminismPropertyIsNotVacuous")]
    [Trait("Category", "Unit")]
    public void RandomRuleGeneratorProducesViolationsSoTheDeterminismPropertyIsNotVacuous()
    {
        var total = Enumerable.Range(1, 50).Sum(seed =>
        {
            var random = new Random(seed);
            return new DotNetRuleEvaluator()
                .Evaluate(RandomRuleGenerator.Pack(random, 8), new RuleEvaluationContext(ValidationStage.Collection, AsOf), RandomRuleGenerator.Records(random, 40))
                .Count;
        });

        total.Should().BeGreaterThan(500);
    }

    [Fact(DisplayName = "Evaluator_AllocatesZeroPerRecordBytes_WhenNoRulesFire")]
    [Trait("Category", "Unit")]
    public void EvaluatorAllocatesZeroPerRecordBytesWhenNoRulesFire()
    {
        var pack = SampleRulePacks.Sample();
        var evaluator = new DotNetRuleEvaluator();
        var vitals = Record("VITALS", "v-1", ("SYS", 120m), ("DIA", 80m));
        var labs = Record("LABS", "l-1", ("SYS", 120m), ("DIA", 80m));

        var small = new RuleRecord[1_000];
        for (var i = 0; i < small.Length; i++)
        {
            small[i] = (i & 3) == 0 ? labs : vitals;
        }

        var million = new RuleRecord[1_000_000];
        for (var i = 0; i < million.Length; i++)
        {
            million[i] = (i & 3) == 0 ? labs : vitals;
        }

        // Warm up compilation, iterator state machine, and tiered JIT / OSR (>1,000 backedges) before measuring thread-local heap allocations.
        evaluator.Evaluate(pack, Standardization, million).Should().BeEmpty();
        evaluator.Evaluate(pack, Standardization, StreamRecords(small)).Should().BeEmpty();

        var beforeSmall = GC.GetAllocatedBytesForCurrentThread();
        var smallViolations = evaluator.Evaluate(pack, Standardization, small);
        var smallAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeSmall;

        var beforeMillion = GC.GetAllocatedBytesForCurrentThread();
        var millionViolations = evaluator.Evaluate(pack, Standardization, million);
        var millionAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeMillion;

        var beforeEnumerable = GC.GetAllocatedBytesForCurrentThread();
        var enumerableViolations = evaluator.Evaluate(pack, Standardization, StreamRecords(small));
        var enumerableAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeEnumerable;

        smallViolations.Should().BeEmpty();
        millionViolations.Should().BeEmpty();
        enumerableViolations.Should().BeEmpty();
        millionAllocated.Should().Be(smallAllocated, "zero per-record heap objects may be allocated when no rules fire");
        millionAllocated.Should().BeLessThan(4 * 1024);
        enumerableAllocated.Should().BeLessThan(4 * 1024);
    }

    private static IEnumerable<RuleRecord> StreamRecords(RuleRecord[] records)
    {
        for (var i = 0; i < records.Length; i++)
        {
            yield return records[i];
        }
    }

    [Fact(DisplayName = "RulePackLoader_LoadForStudyAsync_BatchesPinnedLibraryItemsInOneLookup")]
    [Trait("Category", "Unit")]
    public async Task RulePackLoaderLoadForStudyAsyncBatchesPinnedLibraryItemsInOneLookup()
    {
        var tenant = TenantId.New();
        var study = StudyId.New();
        var packBId = LibraryItemId.New();
        var packAId = LibraryItemId.New();
        var nonRulePackId = LibraryItemId.New();
        var packJson = RulePackJson.ToJson(SampleRulePacks.Sample());
        var otherJson = JsonDocument.Parse("""{"name":"form-template"}""").RootElement;

        var items = new Dictionary<LibraryItemId, LibraryItemView>
        {
            [packBId] = new(
                packBId, LibraryItemKind.RulePack, "z.pack", 2, "Z Pack", packJson, "hash-z",
                GovernanceStatus.Approved, [], AttestationId.New(), null),
            [packAId] = new(
                packAId, LibraryItemKind.RulePack, "a.pack", 1, "A Pack", packJson, "hash-a",
                GovernanceStatus.Approved, [], AttestationId.New(), null),
            [nonRulePackId] = new(
                nonRulePackId, LibraryItemKind.CollectionSpecification, "tmpl.vitals", 1, "Vitals Template", otherJson, "hash-t",
                GovernanceStatus.Approved, [], AttestationId.New(), null),
        };
        var profile = new StudyStandardsProfileView(
            StudyStandardsProfileId.New(), study, 1, [], [], [packBId, nonRulePackId, packAId]);
        var registry = new BatchCountingStandardsRegistry(profile, items);

        var loaded = await new RulePackLoader(registry).LoadForStudyAsync(tenant, study, TestContext.Current.CancellationToken);

        registry.FindLibraryItemsCalls.Should().Be(1);
        registry.FindSingleLibraryItemCalls.Should().Be(0);
        loaded.Select(p => p.Key).Should().Equal("a.pack", "z.pack");
    }

    [Fact(DisplayName = "RulePackLoader_CachesByTenantItemAndHash_HitsEvaluatorDelegateCache_AndEvictsLru")]
    [Trait("Category", "Unit")]
    [KernelRule("K-ID-2")]
    public async Task RulePackLoaderCachesByTenantItemAndHashHitsEvaluatorDelegateCacheAndEvictsLru()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenantA = TenantId.New();
        var tenantB = TenantId.New();
        var study = StudyId.New();
        var packAId = LibraryItemId.New();
        var packBId = LibraryItemId.New();
        var packCId = LibraryItemId.New();
        var packJson = RulePackJson.ToJson(SampleRulePacks.Sample());

        var registry = new HeaderSeparatingStandardsRegistry(study);
        registry.Upsert(packAId, "a.pack", 1, packJson, "hash-a", GovernanceStatus.Approved);
        registry.Upsert(packBId, "b.pack", 1, packJson, "hash-b", GovernanceStatus.Approved);
        registry.SetPins(packAId, packBId);

        var loader = new RulePackLoader(registry, maxCachedPacks: 2);
        var evaluator = new DotNetRuleEvaluator();
        var records = new[] { Record("VITALS", "row-1", ("SYS", 90m), ("DIA", 100m)) };

        IReadOnlyList<LoadedRulePack> cold;
        using (var reads = RulePackJson.MeasureReads())
        {
            cold = await loader.LoadForStudyAsync(tenantA, study, ct);
            reads.Count.Should().Be(2);
        }

        registry.FindHeadersCalls.Should().Be(1);
        registry.FindItemsCalls.Should().Be(1);
        foreach (var loadedPack in cold)
        {
            evaluator.Evaluate(loadedPack.Pack, Standardization, records).Should().HaveCount(2);
        }

        evaluator.CompiledPackCount.Should().Be(2);

        // Consecutive warm load on same tenant + hashes skips content fetch, skips RulePackJson.Read, and hits ConditionalWeakTable.
        IReadOnlyList<LoadedRulePack> warm;
        using (var reads = RulePackJson.MeasureReads())
        {
            warm = await loader.LoadForStudyAsync(tenantA, study, ct);
            reads.Count.Should().Be(0);
        }

        registry.FindHeadersCalls.Should().Be(2);
        registry.FindItemsCalls.Should().Be(1, "warm LoadForStudyAsync must not fetch library item JSON content");
        ReferenceEquals(warm[0].Pack, cold[0].Pack).Should().BeTrue();
        ReferenceEquals(warm[1].Pack, cold[1].Pack).Should().BeTrue();
        foreach (var loadedPack in warm)
        {
            evaluator.Evaluate(loadedPack.Pack, Standardization, records).Should().HaveCount(2);
        }

        evaluator.CompiledPackCount.Should().Be(2, "warm RulePack instances must hit DotNetRuleEvaluator's ConditionalWeakTable delegate cache");

        // GovernanceStatus transition (Approved -> Deprecated) updates LoadedRulePack.Status while preserving cached RulePack identity.
        registry.Upsert(packAId, "a.pack", 1, packJson, "hash-a", GovernanceStatus.Deprecated);
        using (var reads = RulePackJson.MeasureReads())
        {
            var deprecated = await loader.LoadAsync(tenantA, packAId, ct);
            reads.Count.Should().Be(0);
            deprecated.IsSuccess.Should().BeTrue();
            deprecated.Pack!.Status.Should().Be(GovernanceStatus.Deprecated);
            ReferenceEquals(deprecated.Pack.Pack, cold[0].Pack).Should().BeTrue();
        }

        // Tenant isolation (K-ID-2): another tenant never hits tenantA's cache entry.
        using (var reads = RulePackJson.MeasureReads())
        {
            var otherTenantLoad = await loader.LoadAsync(tenantB, packAId, ct);
            reads.Count.Should().Be(1, "RulePackLoader cache keys must isolate tenants (K-ID-2)");
            otherTenantLoad.IsSuccess.Should().BeTrue();
        }

        // At maxCachedPacks=2, cache currently holds (tenantB, packA) and MRU (tenantA, packA); (tenantA, packB) was evicted.
        registry.Upsert(packCId, "c.pack", 1, packJson, "hash-c", GovernanceStatus.Approved);
        using (var reads = RulePackJson.MeasureReads())
        {
            (await loader.LoadAsync(tenantA, packAId, ct)).IsSuccess.Should().BeTrue();
            reads.Count.Should().Be(0, "recently accessed (tenantA, packA) remains cached");
        }

        using (var reads = RulePackJson.MeasureReads())
        {
            (await loader.LoadAsync(tenantA, packBId, ct)).IsSuccess.Should().BeTrue();
            reads.Count.Should().Be(1, "LRU entry (tenantA, packB) was evicted when capacity 2 was exceeded");
        }
    }

    private static List<string> Describe(IEnumerable<RuleViolation> violations) =>
        [.. violations.Select(v => $"{v.Dataset}|{v.RecordKey}|{v.RuleId}@{v.RuleVersion}|{v.Severity}|{string.Join(",", v.Observed.Select(o => $"{o.Variable}={o.Value}"))}")];

    private sealed class BatchCountingStandardsRegistry(
        StudyStandardsProfileView? profile,
        IReadOnlyDictionary<LibraryItemId, LibraryItemView> items) : IStandardsRegistry
    {
        public int FindSingleLibraryItemCalls { get; private set; }
        public int FindLibraryItemsCalls { get; private set; }

        public Task<IReadOnlyList<StandardVersionSummary>> ListStandardVersionsAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StandardVersionSummary>>([]);

        public Task<StandardVersionSummary?> FindStandardVersionAsync(TenantId tenant, StandardVersionId id, CancellationToken cancellationToken) =>
            Task.FromResult<StandardVersionSummary?>(null);

        public Task<StandardVersionSummary?> FindStandardVersionAsync(TenantId tenant, string standardCode, string version, CancellationToken cancellationToken) =>
            Task.FromResult<StandardVersionSummary?>(null);

        public Task<StandardPackage?> GetStandardPackageAsync(TenantId tenant, StandardVersionId id, CancellationToken cancellationToken) =>
            Task.FromResult<StandardPackage?>(null);

        public Task<LibraryItemView?> FindLibraryItemAsync(TenantId tenant, LibraryItemId id, CancellationToken cancellationToken)
        {
            FindSingleLibraryItemCalls++;
            return Task.FromResult(items.GetValueOrDefault(id));
        }

        public Task<IReadOnlyDictionary<LibraryItemId, LibraryItemView>> FindLibraryItemsAsync(
            TenantId tenant,
            IReadOnlyCollection<LibraryItemId> ids,
            CancellationToken cancellationToken)
        {
            FindLibraryItemsCalls++;
            var matched = ids
                .Distinct()
                .Where(items.ContainsKey)
                .ToDictionary(id => id, id => items[id]);
            return Task.FromResult<IReadOnlyDictionary<LibraryItemId, LibraryItemView>>(matched);
        }

        public Task<IReadOnlyList<LibraryItemView>> ListLibraryItemVersionsAsync(
            TenantId tenant, LibraryItemKind kind, string key, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LibraryItemView>>([]);

        public Task<StudyStandardsProfileView?> FindStudyStandardsAsync(
            TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult(profile);
    }

    private sealed class HeaderSeparatingStandardsRegistry(StudyId targetStudy) : IStandardsRegistry
    {
        private readonly Dictionary<LibraryItemId, LibraryItemView> _items = [];
        private LibraryItemId[] _pins = [];

        public int FindHeadersCalls { get; private set; }
        public int FindItemsCalls { get; private set; }

        public void Upsert(LibraryItemId id, string key, int version, JsonElement content, string hash, GovernanceStatus status) =>
            _items[id] = new LibraryItemView(id, LibraryItemKind.RulePack, key, version, key, content, hash, status, [], AttestationId.New(), null);

        public void SetPins(params LibraryItemId[] pins) => _pins = pins;

        public Task<LibraryItemHeader?> FindLibraryItemHeaderAsync(TenantId tenant, LibraryItemId id, CancellationToken cancellationToken)
        {
            FindHeadersCalls++;
            return Task.FromResult(_items.TryGetValue(id, out var v)
                ? new LibraryItemHeader(v.Id, v.Kind, v.Key, v.Version, v.Title, v.ContentHash, v.Status)
                : null);
        }

        public Task<IReadOnlyDictionary<LibraryItemId, LibraryItemHeader>> FindLibraryItemHeadersAsync(
            TenantId tenant, IReadOnlyCollection<LibraryItemId> ids, CancellationToken cancellationToken)
        {
            FindHeadersCalls++;
            var map = ids.Distinct().Where(_items.ContainsKey)
                .ToDictionary(id => id, id =>
                {
                    var v = _items[id];
                    return new LibraryItemHeader(v.Id, v.Kind, v.Key, v.Version, v.Title, v.ContentHash, v.Status);
                });
            return Task.FromResult<IReadOnlyDictionary<LibraryItemId, LibraryItemHeader>>(map);
        }

        public Task<LibraryItemView?> FindLibraryItemAsync(TenantId tenant, LibraryItemId id, CancellationToken cancellationToken)
        {
            FindItemsCalls++;
            return Task.FromResult(_items.GetValueOrDefault(id));
        }

        public Task<IReadOnlyDictionary<LibraryItemId, LibraryItemView>> FindLibraryItemsAsync(
            TenantId tenant, IReadOnlyCollection<LibraryItemId> ids, CancellationToken cancellationToken)
        {
            FindItemsCalls++;
            var map = ids.Distinct().Where(_items.ContainsKey).ToDictionary(id => id, id => _items[id]);
            return Task.FromResult<IReadOnlyDictionary<LibraryItemId, LibraryItemView>>(map);
        }

        public Task<StudyStandardsProfileView?> FindStudyStandardsAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<StudyStandardsProfileView?>(study == targetStudy
                ? new StudyStandardsProfileView(StudyStandardsProfileId.New(), targetStudy, 1, [], [], _pins)
                : null);

        public Task<IReadOnlyList<StandardVersionSummary>> ListStandardVersionsAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StandardVersionSummary>>([]);

        public Task<StandardVersionSummary?> FindStandardVersionAsync(TenantId tenant, StandardVersionId id, CancellationToken cancellationToken) =>
            Task.FromResult<StandardVersionSummary?>(null);

        public Task<StandardVersionSummary?> FindStandardVersionAsync(TenantId tenant, string standardCode, string version, CancellationToken cancellationToken) =>
            Task.FromResult<StandardVersionSummary?>(null);

        public Task<StandardPackage?> GetStandardPackageAsync(TenantId tenant, StandardVersionId id, CancellationToken cancellationToken) =>
            Task.FromResult<StandardPackage?>(null);

        public Task<IReadOnlyList<LibraryItemView>> ListLibraryItemVersionsAsync(TenantId tenant, LibraryItemKind kind, string key, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LibraryItemView>>([]);
    }

    private static T UnderCulture<T>(string name, Func<T> action)
    {
        var previous = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
            return action();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = previous;
        }
    }

    private static RuleRecord Record(string dataset, string key, params (string Name, decimal Value)[] values) =>
        new(dataset, key, values.ToDictionary(v => v.Name, v => RuleValue.FromNumber(v.Value), StringComparer.Ordinal));

    [Fact(DisplayName = "RulePack_ApplicabilityVariable_RoundTripsAndOmittedWhenNull")]
    [Trait("Category", "Unit")]
    public void RulePackApplicabilityVariableRoundTripsAndOmittedWhenNull()
    {
        var basePack = SampleRulePacks.Sample();
        var ruleWithVariable = basePack.Rules[0] with
        {
            Applicability = basePack.Rules[0].Applicability with { Variable = "SYS" },
        };
        var ruleWithoutVariable = basePack.Rules[1] with
        {
            Applicability = basePack.Rules[1].Applicability with { Variable = null },
        };

        var pack = basePack with { Rules = [ruleWithVariable, ruleWithoutVariable] };
        var json = RulePackJson.ToJson(pack);

        json.GetProperty("rules")[0].GetProperty("applicability").GetProperty("variable").GetString().Should().Be("SYS");
        json.GetProperty("rules")[1].GetProperty("applicability").TryGetProperty("variable", out _).Should().BeFalse();

        var parsed = RulePackJson.Parse(json);
        parsed.Rules[0].Applicability.Variable.Should().Be("SYS");
        parsed.Rules[1].Applicability.Variable.Should().BeNull();
    }

    [Fact(DisplayName = "Evaluator_StreamingOverload_MatchesBufferedEvaluateAndDefaultFallback")]
    [Trait("Category", "Unit")]
    [KernelRule("K-RULE-4")]
    public void EvaluatorStreamingOverloadMatchesBufferedEvaluateAndDefaultFallback()
    {
        for (var seed = 1; seed <= 100; seed++)
        {
            var random = new Random(seed);
            var pack = RandomRuleGenerator.Pack(random, rules: 8);
            var records = RandomRuleGenerator.Records(random, count: 40);
            var context = new RuleEvaluationContext(ValidationStage.Collection, AsOf);

            var evaluator = new DotNetRuleEvaluator();
            var expected = Describe(evaluator.Evaluate(pack, context, records));

            var streamed = new CollectingViolationSink();
            evaluator.Evaluate(pack, context, new ListRuleRecordCursor(records), streamed);
            Describe(streamed.Violations).Should().Equal(expected, $"seed {seed}: DotNetRuleEvaluator streaming");

            IRuleEvaluator customEvaluator = new BufferedOnlyCustomEvaluator(evaluator);
            var fallbackSink = new CollectingViolationSink();
            customEvaluator.Evaluate(pack, context, new ListRuleRecordCursor(records), fallbackSink);
            Describe(fallbackSink.Violations).Should().Equal(expected, $"seed {seed}: default interface fallback");
        }
    }

    [Fact(DisplayName = "Evaluator_StreamingOneMillionFiringRecords_AllocatesZeroLargeObjectHeapArrays")]
    [Trait("Category", "Unit")]
    public void EvaluatorStreamingOneMillionFiringRecordsAllocatesZeroLargeObjectHeapArrays()
    {
        const int LargeObjectHeapThresholdBytes = 85_000;
        var pack = SampleRulePacks.Sample();
        var evaluator = new DotNetRuleEvaluator();

        // Warm up compilation and tiered JIT / OSR (>1,000 backedges) before measuring thread-local allocations.
        var warmupSink = new CountingViolationSink();
        evaluator.Evaluate(pack, Standardization, new FiringSyntheticCursor(10_000), warmupSink);
        warmupSink.Count.Should().Be(17_500);

        var millionCursor = new FiringSyntheticCursor(1_000_000);
        var millionSink = new CountingViolationSink();

        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        evaluator.Evaluate(pack, Standardization, millionCursor, millionSink);
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        // 75% VITALS rows fire R1 + R2 (2 * 750,000 = 1,500,000); 25% OTHER rows fire R2 (250,000) => 1,750,000 hits.
        millionSink.Count.Should().Be(1_750_000);
        millionSink.ObservedChecksum.Should().BeGreaterThan(0);
        allocatedBytes.Should().BeLessThan(4 * 1024, "streaming 1,000,000 firing records must allocate zero per-hit objects and zero >=85KB LOH arrays");
        allocatedBytes.Should().BeLessThan(LargeObjectHeapThresholdBytes);
    }

    private sealed class ListRuleRecordCursor(IReadOnlyList<RuleRecord> records) : IRuleRecordCursor
    {
        private int _index = -1;

        public string Dataset => records[_index].Dataset;

        public string Key => records[_index].Key;

        public RuleValue this[string name] => records[_index][name];

        public bool MoveNext() => ++_index < records.Count;
    }

    private sealed class CollectingViolationSink : IRuleViolationSink
    {
        public List<RuleViolation> Violations { get; } = [];

        public void OnViolation(RuleViolationHit violation) => Violations.Add(violation.ToViolation());
    }

    private sealed class CountingViolationSink : IRuleViolationSink
    {
        public int Count { get; private set; }

        public long ObservedChecksum { get; private set; }

        public void OnViolation(RuleViolationHit violation)
        {
            Count++;
            ObservedChecksum += violation.Observed.Length;
        }
    }

    private sealed class BufferedOnlyCustomEvaluator(DotNetRuleEvaluator inner) : IRuleEvaluator
    {
        public IReadOnlyList<RuleViolation> Evaluate(RulePack pack, RuleEvaluationContext context, IEnumerable<RuleRecord> records) =>
            inner.Evaluate(pack, context, records);
    }

    private sealed class FiringSyntheticCursor(int count) : IRuleRecordCursor
    {
        private int _index;

        public string Dataset => (_index & 3) == 0 ? "OTHER" : "VITALS";

        public string Key => "row-key";

        public RuleValue this[string name] => name switch
        {
            "SYS" => RuleValue.FromNumber(80m),
            "DIA" => RuleValue.FromNumber(100m),
            _ => RuleValue.Null,
        };

        public bool MoveNext()
        {
            if (_index >= count)
            {
                return false;
            }

            _index++;
            return true;
        }
    }
}

/// <summary>Generates random, valid rule packs and records from a seed, for property tests and the benchmark.</summary>
internal static class RandomRuleGenerator
{
    private static readonly string[] Variables = ["A", "B", "C", "D", "E"];
    private static readonly string[] Texts = ["", " ", "X", "Y", "10", "9", "abc", "ÅÍ", "i", "I"];
    private static readonly string[] Datasets = ["ONE", "TWO"];

    public static RulePack Pack(Random random, int rules) => new(RuleAuthority.Sponsor, "Generated",
    [
        .. Enumerable.Range(1, rules).Select(i => new Rule(
            $"G{i}", 1 + random.Next(3), RuleAuthority.Sponsor, new SourceCitation("Generated sponsor rule", null, null),
            new RuleApplicability(ValidationStage.Collection, null, null, null, random.Next(3) == 0 ? Datasets[random.Next(Datasets.Length)] : null),
            (ValidationSeverity)random.Next(3), Expression(random, 0), $"Generated rule {i}.", null, EffectivePeriod.Always)),
    ]);

    public static List<RuleRecord> Records(Random random, int count) =>
    [
        .. Enumerable.Range(1, count).Select(i => new RuleRecord(
            Datasets[random.Next(Datasets.Length)],
            i.ToString(CultureInfo.InvariantCulture),
            Variables.Where(_ => random.Next(5) > 0).ToDictionary(v => v, _ => Value(random), StringComparer.Ordinal))),
    ];

    private static RuleExpression Expression(Random random, int depth)
    {
        if (depth >= 4 || random.Next(4) == 0)
        {
            return random.Next(2) == 0 ? new VariableExpression(Variables[random.Next(Variables.Length)]) : new LiteralExpression(Value(random));
        }

        RuleExpression Next() => Expression(random, depth + 1);
        return random.Next(7) switch
        {
            0 => new NotExpression(Next()),
            1 => new LogicalExpression((LogicalOperator)random.Next(2), [.. Enumerable.Range(0, 1 + random.Next(3)).Select(_ => Next())]),
            2 or 3 => new ComparisonExpression((ComparisonOperator)random.Next(6), Next(), Next()),
            4 => new ArithmeticExpression((ArithmeticOperator)random.Next(4), Next(), Next()),
            5 => new FunctionExpression((RuleFunction)random.Next(2), [Next()]),
            _ => random.Next(2) == 0
                ? new FunctionExpression((RuleFunction)(2 + random.Next(2)), [Next(), Next(), Next()])
                : new FunctionExpression(RuleFunction.Length, [Next()]),
        };
    }

    private static RuleValue Value(Random random) => random.Next(5) switch
    {
        0 => RuleValue.Null,
        1 => RuleValue.FromBoolean(random.Next(2) == 0),
        2 => RuleValue.FromText(Texts[random.Next(Texts.Length)]),
        _ => RuleValue.FromNumber(Math.Round((decimal)(random.NextDouble() * 200 - 50), random.Next(3))),
    };
}
