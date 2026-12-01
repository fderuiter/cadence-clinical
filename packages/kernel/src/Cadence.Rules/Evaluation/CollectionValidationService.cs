using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Validation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;

namespace Cadence.Rules.Evaluation;

/// <summary>
/// Evaluates collection-stage edit checks over <see cref="CollectionInstanceRecord"/>s using <see cref="RulePackLoader"/>
/// and <see cref="IRuleEvaluator"/> (K-RULE-3, K-FIND-1).
/// </summary>
public sealed class CollectionValidationService(
    RulePackLoader loader,
    IStandardsRegistry registry,
    IRuleEvaluator evaluator,
    ICollectionInstanceRecords collections,
    IValidationFindings findings,
    IKernelCommandSender? commands = null,
    IClock? clock = null,
    INodeVisibility? visibility = null,
    IProtocolVersionReader? protocols = null,
    IConceptRegistry? concepts = null,
    IBlindedTreatmentClassifier? blindingClassifier = null) : ICollectionValidationService
{
    private static readonly ConditionalWeakTable<RulePack, Dictionary<string, Rule>> RulesByPack = [];
    private static readonly ConditionalWeakTable<RulePack, Dictionary<string, Rule>>.CreateValueCallback CreateRulesById = BuildRulesById;
    private static readonly IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> EmptyConceptMetadata =
        new Dictionary<ConceptId, BlindedConceptMetadata>(0);

    private readonly IBlindedTreatmentClassifier _blinding = blindingClassifier ?? BlindedTreatmentClassifier.Instance;

    /// <inheritdoc />
    public Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormAsync(
        TenantId tenant,
        CollectionInstanceId formId,
        IReadOnlyDictionary<string, ObservationValue?> draftValues,
        DateOnly asOf,
        CancellationToken cancellationToken = default) =>
        PreviewFormAsync(tenant, formId, draftValues, asOf, unblinded: true, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormAsync(
        TenantId tenant,
        CollectionInstanceId formId,
        IReadOnlyDictionary<string, ObservationValue?> draftValues,
        DateOnly asOf,
        bool unblinded,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draftValues);

        var header = await collections.FindHeaderAsync(tenant, formId, cancellationToken).ConfigureAwait(false);
        if (header is null)
        {
            return [];
        }

        return await PreviewFormAsync(tenant, header, draftValues, asOf, unblinded, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormAsync(
        TenantId tenant,
        CollectionInstanceHeader target,
        IReadOnlyDictionary<string, ObservationValue?> draftValues,
        DateOnly asOf,
        CancellationToken cancellationToken = default) =>
        PreviewFormAsync(tenant, target, draftValues, asOf, unblinded: true, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormAsync(
        TenantId tenant,
        CollectionInstanceHeader target,
        IReadOnlyDictionary<string, ObservationValue?> draftValues,
        DateOnly asOf,
        bool unblinded,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(draftValues);

        var packs = await loader.LoadForStudyAsync(tenant, target.StudyId, cancellationToken).ConfigureAwait(false);
        if (packs.Count == 0)
        {
            return [];
        }

        var enrollmentForms = await collections.ListRuleInputsForEnrollmentAsync(tenant, target.EnrollmentId, cancellationToken).ConfigureAwait(false);
        CollectionRuleInput? targetInput = null;
        for (var i = 0; i < enrollmentForms.Count; i++)
        {
            if (enrollmentForms[i].CollectionInstanceId == target.CollectionInstanceId)
            {
                targetInput = enrollmentForms[i];
                break;
            }
        }

        IReadOnlyList<CollectionRuleInput> siblings;
        if (targetInput is not null)
        {
            siblings = enrollmentForms;
        }
        else
        {
            targetInput = await CreateFallbackRuleInputAsync(tenant, target, cancellationToken).ConfigureAwait(false);
            siblings = enrollmentForms.Count > 0 ? [.. enrollmentForms, targetInput] : [targetInput];
        }

        return await PreviewFormCoreAsync(tenant, targetInput, siblings, packs, draftValues, asOf, unblinded, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormAsync(
        TenantId tenant,
        CollectionInstanceRecord target,
        IReadOnlyDictionary<string, ObservationValue?> draftValues,
        DateOnly asOf,
        CancellationToken cancellationToken = default) =>
        PreviewFormAsync(tenant, target, draftValues, asOf, unblinded: true, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormAsync(
        TenantId tenant,
        CollectionInstanceRecord target,
        IReadOnlyDictionary<string, ObservationValue?> draftValues,
        DateOnly asOf,
        bool unblinded,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(draftValues);

        var packs = await loader.LoadForStudyAsync(tenant, target.StudyId, cancellationToken).ConfigureAwait(false);
        if (packs.Count == 0)
        {
            return [];
        }

        var targetInput = CollectionRuleInput.From(target);
        var enrollmentForms = await collections.ListRuleInputsForEnrollmentAsync(tenant, target.EnrollmentId, cancellationToken).ConfigureAwait(false);
        var siblings = enrollmentForms.Count > 0 ? enrollmentForms : [targetInput];
        return await PreviewFormCoreAsync(tenant, targetInput, siblings, packs, draftValues, asOf, unblinded, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<CollectionPreviewWarning>> PreviewFormCoreAsync(
        TenantId tenant,
        CollectionRuleInput targetInput,
        IReadOnlyList<CollectionRuleInput> siblings,
        IReadOnlyList<LoadedRulePack> packs,
        IReadOnlyDictionary<string, ObservationValue?> draftValues,
        DateOnly asOf,
        bool unblinded,
        CancellationToken cancellationToken)
    {
        var latestSiblings = SelectLatestFormsBySpec(
            siblings,
            static f => f.CollectionInstanceId,
            static f => f.CollectionSpecId,
            static f => f.OpenedAt,
            targetInput.CollectionInstanceId,
            targetInput.CollectionSpecId);

        IReadOnlyList<ProtocolDesign> designs = [];
        var conceptMap = EmptyConceptMetadata;
        if (!unblinded)
        {
            var versionIds = CollectPreviewProtocolVersionIds(targetInput, latestSiblings);
            designs = await LoadDesignsAsync(tenant, targetInput.StudyId, versionIds, cancellationToken).ConfigureAwait(false);
            var referencedConcepts = CollectReferencedPreviewConcepts(targetInput, latestSiblings, draftValues, packs, designs);
            if (referencedConcepts.Count > 0)
            {
                conceptMap = await BlindedConceptMetadata.ResolveManyAsync(concepts, tenant, referencedConcepts, cancellationToken).ConfigureAwait(false);
            }
        }

        var structuralItemCache = unblinded ? null : new Dictionary<StructuralRuleItemKey, bool>();
        var targetOwnValues = BuildServiceOwnItemValues(
            targetInput,
            draftValues,
            unblinded: unblinded,
            designs,
            conceptMap,
            structuralItemCache);
        var siblingIndex = BuildSiblingIndex(
            latestSiblings,
            static sibling => sibling.CollectionSpecId,
            sibling => BuildServiceOwnItemValues(sibling, draftOverlay: null, unblinded: unblinded, designs, conceptMap, structuralItemCache));
        IndexedCollectionForm[] singleForm =
        [
            new IndexedCollectionForm(
                targetInput.CollectionInstanceId,
                targetInput.CollectionSpecId,
                targetInput.Items,
                targetOwnValues,
                siblingIndex,
                unblinded),
        ];

        var context = new RuleEvaluationContext(ValidationStage.Collection, asOf);
        var cursor = new CollectionFormCursor(singleForm);
        var warnings = new List<CollectionPreviewWarning>();
        for (var i = 0; i < packs.Count; i++)
        {
            var pack = packs[i];
            cursor.Reset();
            var rulesById = GetRulesById(pack.Pack);
            var sink = new FormPreviewWarningSink(this, pack.Key, targetInput, rulesById, unblinded, designs, conceptMap, warnings);
            evaluator.Evaluate(pack.Pack, context, cursor, sink);
        }

        return warnings;
    }

    private async Task<CollectionRuleInput> CreateFallbackRuleInputAsync(
        TenantId tenant,
        CollectionInstanceHeader target,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CollectionItem> items = [];
        string? collectionTitle = null;
        if (protocols is not null && !target.ProtocolVersionId.IsEmpty)
        {
            var design = await protocols.GetDesignAsync(tenant, target.ProtocolVersionId, cancellationToken).ConfigureAwait(false);
            var spec = design?.CollectionSpecs.FirstOrDefault(s => string.Equals(s.Id, target.CollectionSpecId, StringComparison.Ordinal));
            if (spec is not null)
            {
                items = spec.Items;
                collectionTitle = string.IsNullOrWhiteSpace(spec.Name) ? null : spec.Name;
            }
        }

        return new CollectionRuleInput(
            target.CollectionInstanceId,
            target.EnrollmentId,
            target.StudyId,
            target.ProtocolVersionId,
            target.CollectionSpecId,
            target.OpenedAt,
            items,
            [],
            collectionTitle);
    }

    /// <inheritdoc />
    public Task<CollectionRulePackPreviewResult> PreviewRulePackAsync(
        TenantId tenant,
        StudyId studyId,
        LibraryItemId rulePackId,
        DateOnly asOf,
        CancellationToken cancellationToken = default) =>
        PreviewRulePackAsync(tenant, studyId, rulePackId, asOf, caller: null, unblindedEnrollments: null, cancellationToken);

    /// <inheritdoc />
    public async Task<CollectionRulePackPreviewResult> PreviewRulePackAsync(
        TenantId tenant,
        StudyId studyId,
        LibraryItemId rulePackId,
        DateOnly asOf,
        Actor? caller,
        IReadOnlySet<EnrollmentId>? unblindedEnrollments = null,
        CancellationToken cancellationToken = default)
    {
        var loaded = await LoadPreviewRulePackAsync(tenant, rulePackId, cancellationToken).ConfigureAwait(false);
        if (loaded is not var (item, pack))
        {
            return new CollectionRulePackPreviewResult(0, 0, []);
        }

        var allInstances = await collections.ListForStudyAsync(tenant, studyId, cancellationToken).ConfigureAwait(false);
        return await PreviewLoadedRulePackAsync(
            tenant,
            studyId,
            item,
            pack,
            allInstances,
            asOf,
            caller,
            unblindedEnrollments,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<CollectionRulePackPreviewResult> PreviewRulePackAsync(
        TenantId tenant,
        StudyId studyId,
        LibraryItemId rulePackId,
        IReadOnlyList<CollectionInstanceRecord> studyForms,
        DateOnly asOf,
        Actor? caller,
        IReadOnlySet<EnrollmentId>? unblindedEnrollments = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(studyForms);

        var loaded = await LoadPreviewRulePackAsync(tenant, rulePackId, cancellationToken).ConfigureAwait(false);
        if (loaded is not var (item, pack))
        {
            return new CollectionRulePackPreviewResult(0, 0, []);
        }

        return await PreviewLoadedRulePackAsync(
            tenant,
            studyId,
            item,
            pack,
            studyForms,
            asOf,
            caller,
            unblindedEnrollments,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<(LibraryItemView Item, RulePack Pack)?> LoadPreviewRulePackAsync(
        TenantId tenant,
        LibraryItemId rulePackId,
        CancellationToken cancellationToken)
    {
        var item = await registry.FindLibraryItemAsync(tenant, rulePackId, cancellationToken).ConfigureAwait(false);
        if (item is null || item.Kind != LibraryItemKind.RulePack)
        {
            return null;
        }

        var pack = loader.GetOrParsePreviewPack(tenant, rulePackId, item.ContentHash, item.Content);
        return pack is null ? null : (item, pack);
    }

    private async Task<CollectionRulePackPreviewResult> PreviewLoadedRulePackAsync(
        TenantId tenant,
        StudyId studyId,
        LibraryItemView item,
        RulePack pack,
        IReadOnlyList<CollectionInstanceRecord> allInstances,
        DateOnly asOf,
        Actor? caller,
        IReadOnlySet<EnrollmentId>? unblindedEnrollments,
        CancellationToken cancellationToken)
    {
        if (allInstances.Count == 0)
        {
            return new CollectionRulePackPreviewResult(0, pack.Rules.Count, []);
        }

        IReadOnlyDictionary<NodeRef, MaskReason> masks = new Dictionary<NodeRef, MaskReason>();
        IReadOnlyList<CollectionInstanceRecord> instances = allInstances;
        if (caller is not null && visibility is not null)
        {
            var nodesToCheck = allInstances
                .Select(i => NodeRef.For(i.EnrollmentId))
                .Concat(allInstances.SelectMany(i => i.Values).Select(v => NodeRef.For(v.ObservationId)))
                .Distinct()
                .ToList();
            masks = await visibility.MaskAsync(tenant, caller, nodesToCheck, cancellationToken).ConfigureAwait(false);
            instances = [.. allInstances.Where(i => !masks.ContainsKey(NodeRef.For(i.EnrollmentId)))];
            if (instances.Count == 0)
            {
                return new CollectionRulePackPreviewResult(0, pack.Rules.Count, []);
            }
        }

        IReadOnlyList<ProtocolDesign> designs = [];
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap = new Dictionary<ConceptId, BlindedConceptMetadata>();
        if (caller is not null)
        {
            designs = await LoadDesignsAsync(tenant, studyId, instances.Select(i => i.ProtocolVersionId), cancellationToken).ConfigureAwait(false);
            conceptMap = await LoadConceptsAsync(tenant, instances.SelectMany(i => i.Items), designs, cancellationToken).ConfigureAwait(false);
        }

        var structuralItemCache = new Dictionary<StructuralRuleItemKey, bool>();
        var indexedForms = IndexStudyForms(
            instances,
            (enrollmentId, enrollmentForms) => IsEnrollmentUnblinded(
                enrollmentId,
                enrollmentForms,
                caller,
                unblindedEnrollments,
                masks,
                designs,
                conceptMap,
                structuralItemCache),
            designs,
            conceptMap,
            masks,
            structuralItemCache);

        var rulesById = GetRulesById(pack);
        var context = new RuleEvaluationContext(ValidationStage.Collection, asOf);
        var violations = new List<CollectionRulePackPreviewViolation>();
        var cursor = new CollectionFormCursor(indexedForms);
        var sink = new RulePackPreviewSink(this, item.Key, cursor, indexedForms, rulesById, designs, conceptMap, violations);
        evaluator.Evaluate(pack, context, cursor, sink);

        return new CollectionRulePackPreviewResult(instances.Count, pack.Rules.Count, violations);
    }

    /// <inheritdoc />
    public async Task<CommandResult<CollectionValidationResult>> ValidateStudyCollectionsAsync(
        TenantId tenant,
        StudyId studyId,
        DateOnly asOf,
        DateTimeOffset evaluatedAt,
        string idempotencyKey,
        string reasonForChange,
        CommandMetadata? metadata = null,
        CancellationToken cancellationToken = default)
    {
        if (commands is null)
        {
            throw new InvalidOperationException("IKernelCommandSender is not registered.");
        }

        var packs = await loader.LoadForStudyAsync(tenant, studyId, cancellationToken).ConfigureAwait(false);
        if (packs.Count == 0)
        {
            return CommandResult<CollectionValidationResult>.Success(new CollectionValidationResult(null, []));
        }

        var instances = await collections.ListForStudyAsync(tenant, studyId, cancellationToken).ConfigureAwait(false);
        var priorFindings = await findings.ListAsync(
            tenant,
            new FindingQuery(studyId) { Stage = ValidationStage.Collection, Take = FindingQuery.MaxTake },
            cancellationToken).ConfigureAwait(false);

        var datasets = instances.Select(i => i.CollectionSpecId)
            .Concat(packs.SelectMany(p => p.Pack.Rules)
                .Where(r => r.Applicability.Stage == ValidationStage.Collection && !string.IsNullOrWhiteSpace(r.Applicability.Dataset))
                .Select(r => r.Applicability.Dataset!))
            .Concat(priorFindings.Findings.Select(f => f.Target.Dataset))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        if (datasets.Count == 0)
        {
            return CommandResult<CollectionValidationResult>.Success(new CollectionValidationResult(null, priorFindings.Findings));
        }

        var indexedForms = IndexStudyForms(
            instances,
            isEnrollmentUnblinded: null,
            designs: [],
            conceptMap: new Dictionary<ConceptId, BlindedConceptMetadata>(),
            masks: null);

        var context = new RuleEvaluationContext(ValidationStage.Collection, asOf);
        var detections = new List<ValidationDetection>();
        var seenIdentities = new HashSet<ValidationFindingId>();
        foreach (var pack in packs)
        {
            var cursor = new CollectionFormCursor(indexedForms);
            var sink = new StudyCollectionDetectionSink(tenant, studyId, pack.Key, cursor, indexedForms, seenIdentities, detections);
            evaluator.Evaluate(pack.Pack, context, cursor, sink);
        }

        var stampedAt = KernelTimestamps.ToStoredPrecision(evaluatedAt);
        if (clock is not null)
        {
            var now = KernelTimestamps.ToStoredPrecision(clock.UtcNow);
            if (stampedAt > now)
            {
                stampedAt = now;
            }
        }

        var runId = DeriveRunId(tenant, studyId, idempotencyKey);
        var runResult = await commands.SendAsync(
            new RecordValidationRun(
                tenant,
                runId,
                studyId,
                ValidationStage.Collection,
                [.. packs.Select(p => p.Id)],
                asOf,
                Standard: null,
                StandardVersion: null,
                Agency: null,
                Inputs: [],
                datasets,
                stampedAt,
                stampedAt,
                detections,
                idempotencyKey,
                reasonForChange),
            metadata,
            cancellationToken).ConfigureAwait(false);
        if (!runResult.IsSuccess)
        {
            return runResult.Error!;
        }

        var updatedFindings = await findings.ListAsync(
            tenant,
            new FindingQuery(studyId) { Stage = ValidationStage.Collection, Take = FindingQuery.MaxTake },
            cancellationToken).ConfigureAwait(false);
        return CommandResult<CollectionValidationResult>.Success(
            new CollectionValidationResult(runResult.Value, updatedFindings.Findings));
    }

    /// <summary>Builds the <see cref="RuleRecord"/> for <paramref name="target"/>, including cross-form variables from sibling instances on the enrollment.</summary>
    public static RuleRecord BuildRuleRecord(
        CollectionInstanceRecord target,
        IReadOnlyList<CollectionInstanceRecord> enrollmentForms,
        IReadOnlyDictionary<string, ObservationValue?>? draftOverlay) =>
        BuildRuleRecord(target, enrollmentForms, draftOverlay, isBlindedVariable: null);

    /// <summary>
    /// Builds the <see cref="RuleRecord"/> for <paramref name="target"/>, replacing any item matched by
    /// <paramref name="isBlindedVariable"/> with <see cref="RuleValue.Null"/> (K-AUTH-4).
    /// </summary>
    public static RuleRecord BuildRuleRecord(
        CollectionInstanceRecord target,
        IReadOnlyList<CollectionInstanceRecord> enrollmentForms,
        IReadOnlyDictionary<string, ObservationValue?>? draftOverlay,
        Func<CollectionInstanceRecord, string, ObservationValue?, bool>? isBlindedVariable)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(enrollmentForms);
        return BuildRuleRecordCore(
            target,
            enrollmentForms,
            static f => f.CollectionInstanceId,
            static f => f.CollectionSpecId,
            static f => f.OpenedAt,
            BuildStaticOwnItemValues(target, draftOverlay, isBlindedVariable),
            sibling => BuildStaticOwnItemValues(sibling, draftOverlay: null, isBlindedVariable));
    }

    /// <summary>
    /// Builds the <see cref="RuleRecord"/> for a narrow <paramref name="target"/> input, replacing any item matched by
    /// <paramref name="isBlindedVariable"/> with <see cref="RuleValue.Null"/> (K-AUTH-4).
    /// </summary>
    public static RuleRecord BuildRuleRecord(
        CollectionRuleInput target,
        IReadOnlyList<CollectionRuleInput> enrollmentForms,
        IReadOnlyDictionary<string, ObservationValue?>? draftOverlay,
        Func<CollectionRuleInput, string, ObservationValue?, bool>? isBlindedVariable = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(enrollmentForms);
        return BuildRuleRecordCore(
            target,
            enrollmentForms,
            static f => f.CollectionInstanceId,
            static f => f.CollectionSpecId,
            static f => f.OpenedAt,
            BuildStaticOwnItemValues(target, draftOverlay, isBlindedVariable),
            sibling => BuildStaticOwnItemValues(sibling, draftOverlay: null, isBlindedVariable));
    }

    private static RuleRecord BuildRuleRecordCore<TForm>(
        TForm target,
        IReadOnlyList<TForm> enrollmentForms,
        Func<TForm, CollectionInstanceId> getId,
        Func<TForm, string> getSpecId,
        Func<TForm, DateTimeOffset> getOpenedAt,
        Dictionary<string, RuleValue> targetOwnValues,
        Func<TForm, Dictionary<string, RuleValue>> buildSiblingOwnValues)
    {
        var targetId = getId(target);
        var targetSpecId = getSpecId(target);
        var latestBySpec = SelectLatestFormsBySpec(enrollmentForms, getId, getSpecId, getOpenedAt, targetId, targetSpecId);
        var values = new Dictionary<string, RuleValue>(targetOwnValues.Count * 2 + latestBySpec.Count * 8, StringComparer.Ordinal);

        foreach (var (itemId, converted) in targetOwnValues)
        {
            values[itemId] = converted;
            var qualified = $"{targetSpecId}.{itemId}";
            if (qualified.Length <= FindingTarget.MaxNameLength)
            {
                values[qualified] = converted;
            }
        }

        for (var i = 0; i < latestBySpec.Count; i++)
        {
            var sibling = latestBySpec[i];
            var siblingSpecId = getSpecId(sibling);
            var siblingOwnValues = buildSiblingOwnValues(sibling);
            foreach (var (siblingItemId, converted) in siblingOwnValues)
            {
                var qualified = $"{siblingSpecId}.{siblingItemId}";
                if (qualified.Length <= FindingTarget.MaxNameLength)
                {
                    values[qualified] = converted;
                }

                if (!values.ContainsKey(siblingItemId) && siblingItemId.Length <= FindingTarget.MaxNameLength)
                {
                    values[siblingItemId] = converted;
                }
            }
        }

        return new RuleRecord(targetSpecId, targetId.Value.ToString("D"), values);
    }

    /// <summary>Converts a typed <see cref="ObservationValue"/> to the corresponding <see cref="RuleValue"/>.</summary>
    public static RuleValue ToRuleValue(ObservationValue? value) => value switch
    {
        null or MissingValue => RuleValue.Null,
        QuantityValue q => RuleValue.FromNumber(q.Value),
        BooleanValue b => RuleValue.FromBoolean(b.Value),
        CodedValue c => RuleValue.FromText(c.Code),
        TextValue t => RuleValue.FromText(t.Value),
        DateTimeValue d => RuleValue.FromText(d.Value),
        _ => RuleValue.FromText(value.ToDisplayString()),
    };

    private static string? ResolvePrimaryItemId(
        string specId,
        IReadOnlyList<CollectionItem> targetItems,
        Dictionary<string, RuleValue> targetOwnValues,
        ReadOnlySpan<RuleObservedValue> observed)
    {
        for (var i = 0; i < observed.Length; i++)
        {
            var variable = observed[i].Variable;
            if (targetOwnValues.ContainsKey(variable))
            {
                return variable;
            }

            if (TryStripSpecPrefix(variable, specId, out var stripped) && targetOwnValues.ContainsKey(stripped))
            {
                return stripped;
            }
        }

        if (targetItems.Count > 0)
        {
            return targetItems[0].Id;
        }

        var fallback = observed.Length > 0 ? observed[0].Variable : null;
        return fallback is not null && fallback.Length <= FindingTarget.MaxNameLength ? fallback : null;
    }

    internal static bool TryStripSpecPrefix(string variable, string specId, out string stripped)
    {
        if (variable.Length > specId.Length + 1
            && variable.StartsWith(specId, StringComparison.Ordinal)
            && variable[specId.Length] == '.')
        {
            stripped = variable[(specId.Length + 1)..];
            return true;
        }

        stripped = string.Empty;
        return false;
    }

    private IndexedCollectionForm[] IndexStudyForms(
        IReadOnlyList<CollectionInstanceRecord> instances,
        Func<EnrollmentId, IReadOnlyList<CollectionInstanceRecord>, bool>? isEnrollmentUnblinded,
        IReadOnlyList<ProtocolDesign> designs,
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap,
        IReadOnlyDictionary<NodeRef, MaskReason>? masks,
        Dictionary<StructuralRuleItemKey, bool>? structuralItemCache = null)
    {
        var byEnrollment = new Dictionary<EnrollmentId, List<CollectionInstanceRecord>>();
        for (var i = 0; i < instances.Count; i++)
        {
            var instance = instances[i];
            if (!byEnrollment.TryGetValue(instance.EnrollmentId, out var group))
            {
                group = [];
                byEnrollment.Add(instance.EnrollmentId, group);
            }

            group.Add(instance);
        }

        var itemCache = structuralItemCache ?? new Dictionary<StructuralRuleItemKey, bool>();
        var ownValuesByFormId = new Dictionary<CollectionInstanceId, Dictionary<string, RuleValue>>(instances.Count);
        var siblingIndexByEnrollment = new Dictionary<EnrollmentId, EnrollmentSiblingIndex>(byEnrollment.Count);
        var unblindedByEnrollment = new Dictionary<EnrollmentId, bool>(byEnrollment.Count);

        foreach (var (enrollmentId, enrollmentForms) in byEnrollment)
        {
            var enrollmentUnblinded = isEnrollmentUnblinded is null || isEnrollmentUnblinded(enrollmentId, enrollmentForms);
            unblindedByEnrollment.Add(enrollmentId, enrollmentUnblinded);

            for (var i = 0; i < enrollmentForms.Count; i++)
            {
                var form = enrollmentForms[i];
                if (!ownValuesByFormId.ContainsKey(form.CollectionInstanceId))
                {
                    ownValuesByFormId.Add(
                        form.CollectionInstanceId,
                        BuildServiceOwnItemValues(form, draftOverlay: null, enrollmentUnblinded, designs, conceptMap, masks, itemCache));
                }
            }

            var latestBySpec = SelectLatestFormsBySpec(
                enrollmentForms,
                static f => f.CollectionInstanceId,
                static f => f.CollectionSpecId,
                static f => f.OpenedAt);
            siblingIndexByEnrollment.Add(
                enrollmentId,
                BuildSiblingIndex(
                    latestBySpec,
                    static sibling => sibling.CollectionSpecId,
                    sibling => ownValuesByFormId[sibling.CollectionInstanceId]));
        }

        var indexedForms = new IndexedCollectionForm[instances.Count];
        for (var i = 0; i < instances.Count; i++)
        {
            var instance = instances[i];
            indexedForms[i] = new IndexedCollectionForm(
                instance.CollectionInstanceId,
                instance.CollectionSpecId,
                instance.Items,
                ownValuesByFormId[instance.CollectionInstanceId],
                siblingIndexByEnrollment[instance.EnrollmentId],
                unblindedByEnrollment[instance.EnrollmentId]);
        }

        return indexedForms;
    }

    private static Dictionary<string, RuleValue> BuildStaticOwnItemValues(
        CollectionInstanceRecord form,
        IReadOnlyDictionary<string, ObservationValue?>? draftOverlay,
        Func<CollectionInstanceRecord, string, ObservationValue?, bool>? isBlindedVariable)
    {
        var recordedByItem = new Dictionary<string, ObservationValue?>(
            form.Values.Count + (draftOverlay?.Count ?? 0),
            StringComparer.Ordinal);
        for (var i = 0; i < form.Values.Count; i++)
        {
            var recorded = form.Values[i];
            recordedByItem[recorded.ItemId] = recorded.Value;
        }

        if (draftOverlay is not null)
        {
            foreach (var (itemId, draftValue) in draftOverlay)
            {
                recordedByItem[itemId] = draftValue;
            }
        }

        var ownValues = new Dictionary<string, RuleValue>(form.Items.Count + recordedByItem.Count, StringComparer.Ordinal);
        for (var i = 0; i < form.Items.Count; i++)
        {
            var itemId = form.Items[i].Id;
            if (ownValues.ContainsKey(itemId))
            {
                continue;
            }

            recordedByItem.TryGetValue(itemId, out var raw);
            ownValues.Add(
                itemId,
                isBlindedVariable is not null && isBlindedVariable(form, itemId, raw) ? RuleValue.Null : ToRuleValue(raw));
        }

        foreach (var (itemId, raw) in recordedByItem)
        {
            if (ownValues.ContainsKey(itemId))
            {
                continue;
            }

            ownValues.Add(
                itemId,
                isBlindedVariable is not null && isBlindedVariable(form, itemId, raw) ? RuleValue.Null : ToRuleValue(raw));
        }

        return ownValues;
    }

    private static Dictionary<string, RuleValue> BuildStaticOwnItemValues(
        CollectionRuleInput form,
        IReadOnlyDictionary<string, ObservationValue?>? draftOverlay,
        Func<CollectionRuleInput, string, ObservationValue?, bool>? isBlindedVariable)
    {
        var recordedByItem = new Dictionary<string, ObservationValue?>(
            form.Values.Count + (draftOverlay?.Count ?? 0),
            StringComparer.Ordinal);
        for (var i = 0; i < form.Values.Count; i++)
        {
            var recorded = form.Values[i];
            recordedByItem[recorded.ItemId] = recorded.Value;
        }

        if (draftOverlay is not null)
        {
            foreach (var (itemId, draftValue) in draftOverlay)
            {
                recordedByItem[itemId] = draftValue;
            }
        }

        var ownValues = new Dictionary<string, RuleValue>(form.Items.Count + recordedByItem.Count, StringComparer.Ordinal);
        for (var i = 0; i < form.Items.Count; i++)
        {
            var itemId = form.Items[i].Id;
            if (ownValues.ContainsKey(itemId))
            {
                continue;
            }

            recordedByItem.TryGetValue(itemId, out var raw);
            ownValues.Add(
                itemId,
                isBlindedVariable is not null && isBlindedVariable(form, itemId, raw) ? RuleValue.Null : ToRuleValue(raw));
        }

        foreach (var (itemId, raw) in recordedByItem)
        {
            if (ownValues.ContainsKey(itemId))
            {
                continue;
            }

            ownValues.Add(
                itemId,
                isBlindedVariable is not null && isBlindedVariable(form, itemId, raw) ? RuleValue.Null : ToRuleValue(raw));
        }

        return ownValues;
    }

    private Dictionary<string, RuleValue> BuildServiceOwnItemValues(
        CollectionInstanceRecord form,
        IReadOnlyDictionary<string, ObservationValue?>? draftOverlay,
        bool unblinded,
        IReadOnlyList<ProtocolDesign> designs,
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap,
        IReadOnlyDictionary<NodeRef, MaskReason>? masks,
        Dictionary<StructuralRuleItemKey, bool>? structuralItemCache = null)
    {
        var recordedByItem = new Dictionary<string, (ObservationValue? Value, ObservationId? ObservationId)>(
            form.Values.Count + (draftOverlay?.Count ?? 0),
            StringComparer.Ordinal);
        for (var i = 0; i < form.Values.Count; i++)
        {
            var recorded = form.Values[i];
            recordedByItem[recorded.ItemId] = (recorded.Value, recorded.ObservationId);
        }

        if (draftOverlay is not null)
        {
            foreach (var (itemId, draftValue) in draftOverlay)
            {
                recordedByItem.TryGetValue(itemId, out var existing);
                recordedByItem[itemId] = (draftValue, existing.ObservationId);
            }
        }

        var ownValues = new Dictionary<string, RuleValue>(form.Items.Count + recordedByItem.Count, StringComparer.Ordinal);
        for (var i = 0; i < form.Items.Count; i++)
        {
            var specItem = form.Items[i];
            if (ownValues.ContainsKey(specItem.Id))
            {
                continue;
            }

            recordedByItem.TryGetValue(specItem.Id, out var entry);
            var itemBlindedIds = draftOverlay is not null && draftOverlay.ContainsKey(specItem.Id) ? null : form.BlindedItemIds;
            var converted = !unblinded && IsBlindedItemFast(form.ProtocolVersionId, form.CollectionSpecId, form.CollectionTitle, specItem.Id, specItem, entry.Value, entry.ObservationId, designs, conceptMap, masks, itemBlindedIds, structuralItemCache)
                ? RuleValue.Null
                : ToRuleValue(entry.Value);
            ownValues.Add(specItem.Id, converted);
        }

        foreach (var (itemId, entry) in recordedByItem)
        {
            if (ownValues.ContainsKey(itemId))
            {
                continue;
            }

            var itemBlindedIds = draftOverlay is not null && draftOverlay.ContainsKey(itemId) ? null : form.BlindedItemIds;
            var converted = !unblinded && IsBlindedItemFast(form.ProtocolVersionId, form.CollectionSpecId, form.CollectionTitle, itemId, specItem: null, entry.Value, entry.ObservationId, designs, conceptMap, masks, itemBlindedIds, structuralItemCache)
                ? RuleValue.Null
                : ToRuleValue(entry.Value);
            ownValues.Add(itemId, converted);
        }

        return ownValues;
    }

    private Dictionary<string, RuleValue> BuildServiceOwnItemValues(
        CollectionRuleInput form,
        IReadOnlyDictionary<string, ObservationValue?>? draftOverlay,
        bool unblinded,
        IReadOnlyList<ProtocolDesign> designs,
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap,
        Dictionary<StructuralRuleItemKey, bool>? structuralItemCache = null)
    {
        var recordedByItem = new Dictionary<string, ObservationValue?>(
            form.Values.Count + (draftOverlay?.Count ?? 0),
            StringComparer.Ordinal);
        for (var i = 0; i < form.Values.Count; i++)
        {
            var recorded = form.Values[i];
            recordedByItem[recorded.ItemId] = recorded.Value;
        }

        if (draftOverlay is not null)
        {
            foreach (var (itemId, draftValue) in draftOverlay)
            {
                recordedByItem[itemId] = draftValue;
            }
        }

        var ownValues = new Dictionary<string, RuleValue>(form.Items.Count + recordedByItem.Count, StringComparer.Ordinal);
        for (var i = 0; i < form.Items.Count; i++)
        {
            var specItem = form.Items[i];
            if (ownValues.ContainsKey(specItem.Id))
            {
                continue;
            }

            recordedByItem.TryGetValue(specItem.Id, out var raw);
            var converted = !unblinded && IsBlindedItemFast(form.ProtocolVersionId, form.CollectionSpecId, form.CollectionTitle, specItem.Id, specItem, raw, observationId: null, designs, conceptMap, masks: null, blindedItemIds: null, structuralItemCache)
                ? RuleValue.Null
                : ToRuleValue(raw);
            ownValues.Add(specItem.Id, converted);
        }

        foreach (var (itemId, raw) in recordedByItem)
        {
            if (ownValues.ContainsKey(itemId))
            {
                continue;
            }

            var converted = !unblinded && IsBlindedItemFast(form.ProtocolVersionId, form.CollectionSpecId, form.CollectionTitle, itemId, specItem: null, raw, observationId: null, designs, conceptMap, masks: null, blindedItemIds: null, structuralItemCache)
                ? RuleValue.Null
                : ToRuleValue(raw);
            ownValues.Add(itemId, converted);
        }

        return ownValues;
    }

    internal static List<TForm> SelectLatestFormsBySpec<TForm>(
        IReadOnlyList<TForm> enrollmentForms,
        Func<TForm, CollectionInstanceId> getId,
        Func<TForm, string> getSpecId,
        Func<TForm, DateTimeOffset> getOpenedAt,
        CollectionInstanceId? excludeFormId = null,
        string? excludeSpecId = null)
    {
        var latest = new List<TForm>();
        if (enrollmentForms.Count == 0)
        {
            return latest;
        }

        var indexBySpec = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < enrollmentForms.Count; i++)
        {
            var candidate = enrollmentForms[i];
            var candidateId = getId(candidate);
            if (excludeFormId is { } excludedId && candidateId == excludedId)
            {
                continue;
            }

            var candidateSpecId = getSpecId(candidate);
            if (excludeSpecId is not null && string.Equals(candidateSpecId, excludeSpecId, StringComparison.Ordinal))
            {
                continue;
            }

            if (!indexBySpec.TryGetValue(candidateSpecId, out var existingIndex))
            {
                indexBySpec.Add(candidateSpecId, latest.Count);
                latest.Add(candidate);
            }
            else if (IsNewerOrSameSibling(getOpenedAt(candidate), candidateId, getOpenedAt(latest[existingIndex]), getId(latest[existingIndex])))
            {
                latest[existingIndex] = candidate;
            }
        }

        return latest;
    }

    private static bool IsNewerOrSameSibling(
        DateTimeOffset candidateOpenedAt,
        CollectionInstanceId candidateId,
        DateTimeOffset currentOpenedAt,
        CollectionInstanceId currentId)
    {
        var openedComparison = candidateOpenedAt.CompareTo(currentOpenedAt);
        if (openedComparison != 0)
        {
            return openedComparison > 0;
        }

        return Comparer<CollectionInstanceId>.Default.Compare(candidateId, currentId) >= 0;
    }

    internal static EnrollmentSiblingIndex BuildSiblingIndex<TForm>(
        List<TForm> latestBySpec,
        Func<TForm, string> getSpecId,
        Func<TForm, Dictionary<string, RuleValue>> resolveOwnValues)
    {
        if (latestBySpec.Count == 0)
        {
            return EnrollmentSiblingIndex.Empty;
        }

        var qualifiedValues = new Dictionary<string, QualifiedSiblingEntry>(latestBySpec.Count * 8, StringComparer.Ordinal);
        var unqualifiedValues = new Dictionary<string, UnqualifiedSiblingEntry>(latestBySpec.Count * 8, StringComparer.Ordinal);

        for (var i = 0; i < latestBySpec.Count; i++)
        {
            var sibling = latestBySpec[i];
            var siblingSpec = getSpecId(sibling);
            var ownValues = resolveOwnValues(sibling);
            foreach (var (itemId, converted) in ownValues)
            {
                var qualified = $"{siblingSpec}.{itemId}";
                if (qualified.Length <= FindingTarget.MaxNameLength)
                {
                    if (qualifiedValues.TryGetValue(qualified, out var existingQualified))
                    {
                        qualifiedValues[qualified] = new QualifiedSiblingEntry(siblingSpec, converted, HasPrior: true, existingQualified.Value);
                    }
                    else
                    {
                        qualifiedValues.Add(qualified, new QualifiedSiblingEntry(siblingSpec, converted, HasPrior: false, default));
                    }
                }

                if (itemId.Length <= FindingTarget.MaxNameLength)
                {
                    if (!unqualifiedValues.TryGetValue(itemId, out var existingUnqualified))
                    {
                        unqualifiedValues.Add(itemId, new UnqualifiedSiblingEntry(siblingSpec, converted, HasSecond: false, default));
                    }
                    else if (!existingUnqualified.HasSecond)
                    {
                        unqualifiedValues[itemId] = existingUnqualified with { HasSecond = true, SecondValue = converted };
                    }
                }
            }
        }

        return new EnrollmentSiblingIndex(qualifiedValues, unqualifiedValues);
    }

    private static Dictionary<string, Rule> GetRulesById(RulePack pack) =>
        RulesByPack.GetValue(pack, CreateRulesById);

    private static Dictionary<string, Rule> BuildRulesById(RulePack pack)
    {
        var map = new Dictionary<string, Rule>(pack.Rules.Count, StringComparer.Ordinal);
        for (var i = 0; i < pack.Rules.Count; i++)
        {
            var rule = pack.Rules[i];
            map[rule.Id] = rule;
        }

        return map;
    }

    private bool IsEnrollmentUnblinded(
        EnrollmentId enrollmentId,
        IReadOnlyList<CollectionInstanceRecord> enrollmentForms,
        Actor? caller,
        IReadOnlySet<EnrollmentId>? unblindedEnrollments,
        IReadOnlyDictionary<NodeRef, MaskReason> masks,
        IReadOnlyList<ProtocolDesign> designs,
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap,
        Dictionary<StructuralRuleItemKey, bool>? structuralItemCache = null)
    {
        if (caller is null)
        {
            return true;
        }

        var hasMaskedBlindedObservation = enrollmentForms
            .SelectMany(f => f.Values)
            .Any(v => masks.ContainsKey(NodeRef.For(v.ObservationId)));
        if (hasMaskedBlindedObservation)
        {
            return false;
        }

        if (unblindedEnrollments is not null)
        {
            return unblindedEnrollments.Contains(enrollmentId);
        }

        if (visibility is null)
        {
            return false;
        }

        var hasRecordedBlindedObservation = enrollmentForms.Any(form =>
            form.Values.Any(v => IsBlindedFormVariable(form, v.ItemId, v.Value, designs, conceptMap, masks: null, structuralItemCache)));
        return hasRecordedBlindedObservation;
    }

    private bool IsBlindedFormVariable(
        CollectionInstanceRecord form,
        string itemId,
        ObservationValue? rawValue,
        IReadOnlyList<ProtocolDesign> designs,
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap,
        IReadOnlyDictionary<NodeRef, MaskReason>? masks = null,
        Dictionary<StructuralRuleItemKey, bool>? structuralItemCache = null)
    {
        if (ReferenceEquals(_blinding, BlindedTreatmentClassifier.Instance)
            && form.BlindedItemIds is not null
            && form.BlindedItemIds.Contains(itemId))
        {
            return true;
        }

        ObservationId? observationId = null;
        if (masks is not null)
        {
            var recorded = form.Values.FirstOrDefault(v => string.Equals(v.ItemId, itemId, StringComparison.Ordinal));
            observationId = recorded?.ObservationId;
        }

        var specItem = form.Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        return IsBlindedItemFast(form.ProtocolVersionId, form.CollectionSpecId, form.CollectionTitle, itemId, specItem, rawValue, observationId, designs, conceptMap, masks, form.BlindedItemIds, structuralItemCache);
    }

    private bool IsBlindedItemFast(
        ProtocolVersionId protocolVersionId,
        string collectionSpecId,
        string? collectionTitle,
        string itemId,
        CollectionItem? specItem,
        ObservationValue? rawValue,
        ObservationId? observationId,
        IReadOnlyList<ProtocolDesign> designs,
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap,
        IReadOnlyDictionary<NodeRef, MaskReason>? masks,
        IReadOnlySet<string>? blindedItemIds = null,
        Dictionary<StructuralRuleItemKey, bool>? structuralItemCache = null)
    {
        if (masks is not null && observationId is { } obsId && masks.ContainsKey(NodeRef.For(obsId)))
        {
            return true;
        }

        var isDefaultClassifier = ReferenceEquals(_blinding, BlindedTreatmentClassifier.Instance);
        if (isDefaultClassifier && blindedItemIds is not null && blindedItemIds.Contains(itemId))
        {
            return true;
        }

        if (rawValue is MissingValue { Reason: NullFlavor.Masked } && isDefaultClassifier)
        {
            return true;
        }

        BlindedConceptMetadata? conceptMeta = specItem is not null && conceptMap.TryGetValue(specItem.Concept.ConceptId, out var meta)
            ? meta
            : null;
        var canUseStructuralCache = structuralItemCache is not null
            && (isDefaultClassifier || rawValue is null);
        StructuralRuleItemKey cacheKey = default;
        if (canUseStructuralCache)
        {
            cacheKey = new StructuralRuleItemKey(
                protocolVersionId,
                collectionSpecId,
                collectionTitle,
                itemId,
                specItem?.Concept.ConceptId ?? ConceptId.Empty,
                specItem?.Prompt,
                specItem?.Purpose?.OperationalNeed);
            if (structuralItemCache!.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }
        }

        var classificationValue = canUseStructuralCache ? null : rawValue;
        bool isBlinded;
        if (_blinding.IsBlindedCollectionItem(collectionSpecId, collectionTitle, specItem, classificationValue, conceptMeta, designs))
        {
            isBlinded = true;
        }
        else
        {
            BlindedConceptMetadata? ResolveConcept(ConceptId id) => conceptMap.TryGetValue(id, out var m) ? m : null;
            isBlinded = _blinding.IsBlindedVariable(collectionSpecId, itemId, designs, ResolveConcept);
        }

        if (canUseStructuralCache)
        {
            structuralItemCache![cacheKey] = isBlinded;
        }

        return isBlinded;
    }

    private readonly record struct StructuralRuleItemKey(
        ProtocolVersionId ProtocolVersionId,
        string CollectionSpecId,
        string? CollectionTitle,
        string ItemId,
        ConceptId ConceptId,
        string? ItemPrompt,
        string? ItemOperationalNeed);

    private bool IsBlindedViolation(
        string dataset,
        ReadOnlySpan<RuleObservedValue> observed,
        IReadOnlyList<ProtocolDesign> designs,
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap)
    {
        if (_blinding.IsBlindedCollectionSpec(dataset, designs: designs))
        {
            return true;
        }

        BlindedConceptMetadata? ResolveConcept(ConceptId id) => conceptMap.TryGetValue(id, out var meta) ? meta : null;
        for (var i = 0; i < observed.Length; i++)
        {
            if (_blinding.IsBlindedVariable(dataset, observed[i].Variable, designs, ResolveConcept))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<IReadOnlyList<ProtocolDesign>> LoadDesignsAsync(
        TenantId tenant,
        StudyId studyId,
        IEnumerable<ProtocolVersionId> versionIds,
        CancellationToken cancellationToken)
    {
        if (protocols is null)
        {
            return [];
        }

        var distinctVersionIds = versionIds.Distinct().ToList();
        var studyDesigns = await protocols.GetDesignsForStudyAsync(tenant, studyId, cancellationToken).ConfigureAwait(false);
        if (studyDesigns.Count > 0)
        {
            var formDesigns = new List<ProtocolDesign>();
            foreach (var versionId in distinctVersionIds)
            {
                if (studyDesigns.TryGetValue(versionId, out var design))
                {
                    formDesigns.Add(design);
                }
            }

            return formDesigns.Count > 0 ? formDesigns : [.. studyDesigns.Values];
        }

        var fallbackDesigns = new List<ProtocolDesign>();
        foreach (var versionId in distinctVersionIds.Where(id => !id.IsEmpty))
        {
            if (await protocols.GetDesignAsync(tenant, versionId, cancellationToken).ConfigureAwait(false) is { } design)
            {
                fallbackDesigns.Add(design);
            }
        }

        return fallbackDesigns;
    }

    private Task<IReadOnlyDictionary<ConceptId, BlindedConceptMetadata>> LoadConceptsAsync(
        TenantId tenant,
        IEnumerable<CollectionItem> items,
        IReadOnlyList<ProtocolDesign> designs,
        CancellationToken cancellationToken) =>
        BlindedConceptMetadata.ResolveManyAsync(
            concepts,
            tenant,
            items.Select(i => i.Concept)
                .Concat(designs.SelectMany(d => d.CollectionSpecs).SelectMany(s => s.Items).Select(i => i.Concept)),
            cancellationToken);

    private static List<ProtocolVersionId> CollectPreviewProtocolVersionIds(
        CollectionRuleInput targetInput,
        List<CollectionRuleInput> latestSiblings)
    {
        var ids = new List<ProtocolVersionId>(1 + latestSiblings.Count) { targetInput.ProtocolVersionId };
        for (var i = 0; i < latestSiblings.Count; i++)
        {
            ids.Add(latestSiblings[i].ProtocolVersionId);
        }

        return ids;
    }

    private static HashSet<ConceptRef> CollectReferencedPreviewConcepts(
        CollectionRuleInput targetInput,
        List<CollectionRuleInput> latestSiblings,
        IReadOnlyDictionary<string, ObservationValue?> draftValues,
        IReadOnlyList<LoadedRulePack> packs,
        IReadOnlyList<ProtocolDesign> designs)
    {
        var refs = new HashSet<ConceptRef>();
        var referencedSpecItems = new HashSet<(string SpecId, string ItemId)>();

        AddFormConceptsAndItems(targetInput, refs, referencedSpecItems);
        foreach (var itemId in draftValues.Keys)
        {
            referencedSpecItems.Add((targetInput.CollectionSpecId, itemId));
        }

        for (var i = 0; i < latestSiblings.Count; i++)
        {
            AddFormConceptsAndItems(latestSiblings[i], refs, referencedSpecItems);
        }

        for (var p = 0; p < packs.Count; p++)
        {
            var rules = packs[p].Pack.Rules;
            for (var r = 0; r < rules.Count; r++)
            {
                var rule = rules[r];
                if (rule.Applicability.Stage != ValidationStage.Collection)
                {
                    continue;
                }

                if (rule.Applicability.Dataset is not null
                    && !string.Equals(rule.Applicability.Dataset, targetInput.CollectionSpecId, StringComparison.Ordinal))
                {
                    continue;
                }

                var variables = RuleExpressionJson.Variables(rule.Condition);
                for (var v = 0; v < variables.Count; v++)
                {
                    var variable = variables[v];
                    if (TrySplitQualifiedVariable(variable, out var varSpec, out var varItem))
                    {
                        referencedSpecItems.Add((varSpec, varItem));
                    }
                    else if (!string.IsNullOrWhiteSpace(variable))
                    {
                        referencedSpecItems.Add((targetInput.CollectionSpecId, variable));
                    }
                }
            }
        }

        if (designs.Count > 0 && referencedSpecItems.Count > 0)
        {
            for (var d = 0; d < designs.Count; d++)
            {
                var specs = designs[d].CollectionSpecs;
                for (var s = 0; s < specs.Count; s++)
                {
                    var spec = specs[s];
                    var items = spec.Items;
                    for (var i = 0; i < items.Count; i++)
                    {
                        var item = items[i];
                        if (!item.Concept.ConceptId.IsEmpty && referencedSpecItems.Contains((spec.Id, item.Id)))
                        {
                            refs.Add(item.Concept);
                        }
                    }
                }
            }
        }

        return refs;
    }

    private static void AddFormConceptsAndItems(
        CollectionRuleInput form,
        HashSet<ConceptRef> refs,
        HashSet<(string SpecId, string ItemId)> referencedSpecItems)
    {
        for (var i = 0; i < form.Items.Count; i++)
        {
            var item = form.Items[i];
            if (!item.Concept.ConceptId.IsEmpty)
            {
                refs.Add(item.Concept);
            }

            referencedSpecItems.Add((form.CollectionSpecId, item.Id));
        }

        for (var i = 0; i < form.Values.Count; i++)
        {
            referencedSpecItems.Add((form.CollectionSpecId, form.Values[i].ItemId));
        }
    }

    private static bool TrySplitQualifiedVariable(string variable, out string specId, out string itemId)
    {
        var dot = variable.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0 && dot < variable.Length - 1)
        {
            specId = variable[..dot];
            itemId = variable[(dot + 1)..];
            return true;
        }

        specId = string.Empty;
        itemId = string.Empty;
        return false;
    }

    private static ValidationRunId DeriveRunId(TenantId tenant, StudyId study, string idempotencyKey)
    {
        var input = $"collection_validation_run/v1|{tenant}|{study}|{idempotencyKey}";
        Span<byte> bytes = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(input), bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return ValidationRunId.FromGuid(new Guid(bytes[..16], bigEndian: true));
    }

    private static IndexedCollectionForm? ResolveTargetForm(
        string recordKey,
        CollectionFormCursor cursor,
        IndexedCollectionForm[] forms,
        ref Dictionary<string, IndexedCollectionForm>? formsByKey)
    {
        if (cursor.CurrentForm is { } current && string.Equals(current.Key, recordKey, StringComparison.Ordinal))
        {
            return current;
        }

        if (formsByKey is null)
        {
            formsByKey = new Dictionary<string, IndexedCollectionForm>(forms.Length, StringComparer.Ordinal);
            for (var i = 0; i < forms.Length; i++)
            {
                var form = forms[i];
                formsByKey[form.Key] = form;
            }
        }

        return formsByKey.TryGetValue(recordKey, out var resolved) ? resolved : null;
    }

    internal readonly record struct QualifiedSiblingEntry(
        string SpecId,
        RuleValue Value,
        bool HasPrior,
        RuleValue PriorValue);

    internal readonly record struct UnqualifiedSiblingEntry(
        string FirstSpecId,
        RuleValue FirstValue,
        bool HasSecond,
        RuleValue SecondValue);

    internal sealed record EnrollmentSiblingIndex(
        Dictionary<string, QualifiedSiblingEntry> QualifiedValues,
        Dictionary<string, UnqualifiedSiblingEntry> UnqualifiedValues)
    {
        public static readonly EnrollmentSiblingIndex Empty = new(
            new Dictionary<string, QualifiedSiblingEntry>(0, StringComparer.Ordinal),
            new Dictionary<string, UnqualifiedSiblingEntry>(0, StringComparer.Ordinal));

        public RuleValue ResolveVariable(string targetSpec, Dictionary<string, RuleValue> ownValues, string name)
        {
            if (QualifiedValues.TryGetValue(name, out var qualifiedSibling))
            {
                if (!string.Equals(qualifiedSibling.SpecId, targetSpec, StringComparison.Ordinal))
                {
                    return qualifiedSibling.Value;
                }

                if (qualifiedSibling.HasPrior)
                {
                    return qualifiedSibling.PriorValue;
                }
            }

            if (ownValues.TryGetValue(name, out var ownValue))
            {
                return ownValue;
            }

            if (name.Length <= FindingTarget.MaxNameLength
                && TryStripSpecPrefix(name, targetSpec, out var stripped)
                && ownValues.TryGetValue(stripped, out var ownQualifiedValue))
            {
                return ownQualifiedValue;
            }

            if (UnqualifiedValues.TryGetValue(name, out var unqualifiedSibling))
            {
                if (!string.Equals(unqualifiedSibling.FirstSpecId, targetSpec, StringComparison.Ordinal))
                {
                    return unqualifiedSibling.FirstValue;
                }

                return unqualifiedSibling.HasSecond ? unqualifiedSibling.SecondValue : RuleValue.Null;
            }

            return RuleValue.Null;
        }
    }

    private sealed class IndexedCollectionForm(
        CollectionInstanceId collectionInstanceId,
        string collectionSpecId,
        IReadOnlyList<CollectionItem> items,
        Dictionary<string, RuleValue> ownValues,
        EnrollmentSiblingIndex siblings,
        bool unblinded)
    {
        private string? _key;

        public CollectionInstanceId CollectionInstanceId { get; } = collectionInstanceId;

        public string CollectionSpecId { get; } = collectionSpecId;

        public IReadOnlyList<CollectionItem> Items { get; } = items;

        public string Key => _key ??= CollectionInstanceId.Value.ToString("D");

        public Dictionary<string, RuleValue> OwnValues { get; } = ownValues;

        public EnrollmentSiblingIndex Siblings { get; } = siblings;

        public bool Unblinded { get; } = unblinded;
    }

    private sealed class CollectionFormCursor(IndexedCollectionForm[] forms) : IResettableRuleRecordCursor
    {
        private int _index = -1;

        public IndexedCollectionForm? CurrentForm { get; private set; }

        public bool IsEmpty => forms.Length == 0;

        public string Dataset => CurrentForm!.CollectionSpecId;

        public string Key => CurrentForm!.Key;

        public RuleValue this[string name]
        {
            get
            {
                var current = CurrentForm!;
                return current.Siblings.ResolveVariable(current.CollectionSpecId, current.OwnValues, name);
            }
        }

        public void Reset()
        {
            _index = -1;
            CurrentForm = null;
        }

        public bool MoveNext()
        {
            var next = _index + 1;
            if (next < forms.Length)
            {
                _index = next;
                CurrentForm = forms[next];
                return true;
            }

            _index = forms.Length;
            CurrentForm = null;
            return false;
        }
    }

    private sealed class FormPreviewWarningSink(
        CollectionValidationService owner,
        string packKey,
        CollectionRuleInput target,
        Dictionary<string, Rule> rulesById,
        bool unblinded,
        IReadOnlyList<ProtocolDesign> designs,
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap,
        List<CollectionPreviewWarning> warnings) : IRuleViolationSink
    {
        public void OnViolation(RuleViolationHit violation)
        {
            if (!unblinded && owner.IsBlindedViolation(violation.Dataset, violation.Observed, designs, conceptMap))
            {
                return;
            }

            var itemId = ResolveTargetPrimaryItemId(target, violation.Observed) ?? string.Empty;
            rulesById.TryGetValue(violation.RuleId, out var rule);
            warnings.Add(new CollectionPreviewWarning(
                packKey,
                violation.RuleId,
                violation.RuleVersion,
                violation.Severity,
                violation.Dataset,
                itemId,
                violation.Explanation,
                rule?.RemediationGuidance));
        }

        private static string? ResolveTargetPrimaryItemId(
            CollectionRuleInput targetRecord,
            ReadOnlySpan<RuleObservedValue> observed)
        {
            var specId = targetRecord.CollectionSpecId;
            for (var i = 0; i < observed.Length; i++)
            {
                var variable = observed[i].Variable;
                if (HasTargetItem(targetRecord, variable))
                {
                    return variable;
                }

                if (TryStripSpecPrefix(variable, specId, out var stripped) && HasTargetItem(targetRecord, stripped))
                {
                    return stripped;
                }
            }

            if (targetRecord.Items.Count > 0)
            {
                return targetRecord.Items[0].Id;
            }

            var fallback = observed.Length > 0 ? observed[0].Variable : null;
            return fallback is not null && fallback.Length <= FindingTarget.MaxNameLength ? fallback : null;
        }

        private static bool HasTargetItem(CollectionRuleInput targetRecord, string itemId)
        {
            for (var i = 0; i < targetRecord.Items.Count; i++)
            {
                if (string.Equals(targetRecord.Items[i].Id, itemId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            for (var i = 0; i < targetRecord.Values.Count; i++)
            {
                if (string.Equals(targetRecord.Values[i].ItemId, itemId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private sealed class RulePackPreviewSink(
        CollectionValidationService owner,
        string packKey,
        CollectionFormCursor cursor,
        IndexedCollectionForm[] forms,
        Dictionary<string, Rule> rulesById,
        IReadOnlyList<ProtocolDesign> designs,
        IReadOnlyDictionary<ConceptId, BlindedConceptMetadata> conceptMap,
        List<CollectionRulePackPreviewViolation> violations) : IRuleViolationSink
    {
        private Dictionary<string, IndexedCollectionForm>? _formsByKey;

        public void OnViolation(RuleViolationHit violation)
        {
            var targetForm = ResolveTargetForm(violation.RecordKey, cursor, forms, ref _formsByKey);
            if (targetForm is null)
            {
                return;
            }

            if (!targetForm.Unblinded && owner.IsBlindedViolation(violation.Dataset, violation.Observed, designs, conceptMap))
            {
                return;
            }

            var itemId = ResolvePrimaryItemId(targetForm.CollectionSpecId, targetForm.Items, targetForm.OwnValues, violation.Observed);
            rulesById.TryGetValue(violation.RuleId, out var rule);
            violations.Add(new CollectionRulePackPreviewViolation(
                targetForm.CollectionInstanceId,
                packKey,
                violation.RuleId,
                violation.RuleVersion,
                violation.Severity,
                violation.Dataset,
                itemId,
                violation.Explanation,
                rule?.RemediationGuidance));
        }
    }

    private sealed class StudyCollectionDetectionSink(
        TenantId tenant,
        StudyId studyId,
        string packKey,
        CollectionFormCursor cursor,
        IndexedCollectionForm[] forms,
        HashSet<ValidationFindingId> seenIdentities,
        List<ValidationDetection> detections) : IRuleViolationSink
    {
        private Dictionary<string, IndexedCollectionForm>? _formsByKey;

        public void OnViolation(RuleViolationHit violation)
        {
            var targetForm = ResolveTargetForm(violation.RecordKey, cursor, forms, ref _formsByKey);
            var primaryVariable = targetForm is null
                ? null
                : ResolvePrimaryItemId(targetForm.CollectionSpecId, targetForm.Items, targetForm.OwnValues, violation.Observed);
            var target = new FindingTarget(FindingTargetKind.DatasetRecord, violation.Dataset, violation.RecordKey, primaryVariable);
            var identity = new FindingIdentity(studyId, ValidationStage.Collection, packKey, violation.RuleId, target);
            if (!seenIdentities.Add(ValidationFindingId.For(tenant, identity)))
            {
                return;
            }

            ObservedVariable[] observed;
            if (violation.Observed.Length == 0)
            {
                observed = [];
            }
            else
            {
                observed = new ObservedVariable[violation.Observed.Length];
                for (var i = 0; i < violation.Observed.Length; i++)
                {
                    var item = violation.Observed[i];
                    observed[i] = new ObservedVariable(item.Variable, item.Value.IsNull ? null : Shorten(item.Value.ToString()));
                }
            }

            detections.Add(new ValidationDetection(
                packKey,
                violation.RuleId,
                violation.RuleVersion,
                violation.Severity,
                target,
                violation.Explanation,
                Expected: null,
                observed));
        }

        private static string Shorten(string value) =>
            value.Length <= ValidationDetection.MaxTextLength
                ? value
                : string.Concat(value.AsSpan(0, ValidationDetection.MaxTextLength - 1), "…");
    }
}
