using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;

namespace Cadence.Ddf;

/// <summary>
/// Implements <see cref="IProtocolDesignImporter"/> over <see cref="OdmDesignImporter"/>,
/// <see cref="UsdmDesignImporter"/>, and <see cref="CdiscLibraryTemplateCatalog"/>.
/// </summary>
public sealed class ProtocolDesignImporterService : IProtocolDesignImporter, IUsdmTimelineExporter
{
    private static readonly Epoch[] DefaultTemplateEpochs =
    [
        new("EP.SCREENING", "Screening", 1),
        new("EP.TREATMENT", "Treatment", 2),
        new("EP.FOLLOWUP", "Follow-Up", 3),
    ];

    private static readonly PlannedActivity[] DefaultTemplateActivities =
    [
        new("V.SCREENING", "Screening", "EP.SCREENING", [ActivityLocation.Site], [], new ActivityTiming(-7, 7, 6)),
        new("V.BASELINE", "Baseline (Day 1)", "EP.TREATMENT", [ActivityLocation.Site], [], new ActivityTiming(1, 0, 2)),
        new("V.WEEK4", "Week 4", "EP.TREATMENT", [ActivityLocation.Site], [], new ActivityTiming(28, 3, 3)),
        new("V.EOS", "End of Study", "EP.FOLLOWUP", [ActivityLocation.Site], [], new ActivityTiming(84, 7, 7)),
    ];

    private readonly CdiscLibraryTemplateCatalog _catalog;

    /// <summary>Initializes a new instance of <see cref="ProtocolDesignImporterService"/>.</summary>
    public ProtocolDesignImporterService(CdiscLibraryTemplateCatalog? catalog = null)
    {
        _catalog = catalog ?? new CdiscLibraryTemplateCatalog();
    }

    /// <inheritdoc />
    public IReadOnlyList<BundledProtocolTemplate> ListBundledTemplates() => _catalog.ListTemplates();

    /// <inheritdoc />
    public string ExportTimelineJson(ProtocolDesign design, string? studyId = null, string? studyName = null) =>
        UsdmTimelineExporter.Export(design, studyId, studyName);

    /// <inheritdoc />
    public async Task<ProtocolDesignImportResult> ImportAsync(
        ProtocolDesignImportRequest request,
        ProtocolConceptResolver resolveConcept,
        CancellationToken cancellationToken = default,
        ProtocolTerminologyResolver? resolveTerminology = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(resolveConcept);

        var hasTemplates = request.TemplateIds is { Count: > 0 };
        var hasBytes = request.RawBytes is { Length: > 0 };

        if (request.RawBytes is { Length: > IProtocolDesignImporter.MaxPayloadBytes } oversized)
        {
            return new ProtocolDesignImportResult(
                null,
                [$"Uploaded payload ({oversized.Length:N0} bytes) exceeds the 10 MB ({IProtocolDesignImporter.MaxPayloadBytes:N0} bytes) synchronous import limit."],
                [],
                PayloadTooLarge: true);
        }

        if (!hasTemplates && !hasBytes)
        {
            return new ProtocolDesignImportResult(
                null,
                ["Provide an ODM v1.3.2 XML file, a USDM v4 JSON file, or at least one bundled CDISC Library eCRF template."],
                []);
        }

        if (hasBytes)
        {
            var payloadRequest = hasTemplates ? request with { TemplateIds = null } : request;
            var payloadOutcome = await ImportPayloadBytesAsync(payloadRequest, resolveConcept, resolveTerminology, cancellationToken).ConfigureAwait(false);
            if (!hasTemplates || !payloadOutcome.IsSuccess || payloadOutcome.Design is null)
            {
                return payloadOutcome;
            }

            var templateOutcome = await ImportTemplatesAsync(
                request with
                {
                    RawBytes = null,
                    BaseDesign = payloadOutcome.Design,
                    ReplaceForms = false,
                },
                resolveConcept,
                resolveTerminology,
                cancellationToken).ConfigureAwait(false);
            if (!templateOutcome.IsSuccess || templateOutcome.Design is null)
            {
                return templateOutcome;
            }

            var mergedPack = MergeRulePacks(
                payloadOutcome.RulePack,
                templateOutcome.RulePack,
                templateOutcome.Design.Title,
                out var packProblems);
            if (packProblems.Count > 0)
            {
                return new ProtocolDesignImportResult(null, packProblems, templateOutcome.Notes);
            }

            return templateOutcome with { RulePack = mergedPack };
        }

        return await ImportTemplatesAsync(request, resolveConcept, resolveTerminology, cancellationToken).ConfigureAwait(false);
    }

    private static Task<ProtocolDesignImportResult> ImportPayloadBytesAsync(
        ProtocolDesignImportRequest request,
        ProtocolConceptResolver resolveConcept,
        ProtocolTerminologyResolver? resolveTerminology,
        CancellationToken cancellationToken)
    {
        var detected = DetectFormat(request.RawBytes!, request.FileName, request.Format);
        return detected switch
        {
            ProtocolImportFormat.OdmXml => ImportOdmPayloadAsync(request, resolveConcept, resolveTerminology, cancellationToken),
            ProtocolImportFormat.UsdmJson => ImportUsdmPayloadAsync(request, resolveConcept, resolveTerminology, cancellationToken),
            _ => Task.FromResult(new ProtocolDesignImportResult(
                null,
                ["Unsupported file format. Synchronous protocol import accepts CDISC ODM v1.3.2 XML (.xml) or CDISC USDM v4 JSON (.json) files."],
                [])),
        };
    }

    private async Task<ProtocolDesignImportResult> ImportTemplatesAsync(
        ProtocolDesignImportRequest request,
        ProtocolConceptResolver resolveConcept,
        ProtocolTerminologyResolver? resolveTerminology,
        CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        var notes = new List<ProtocolImportNote>();
        var importedSpecs = new List<CollectionSpec>();
        var importedRules = new List<Rule>();
        var specsByTemplate = new List<(string TemplateId, BundledProtocolTemplate? Metadata, IReadOnlyList<CollectionSpec> Specs)>();
        var batchUsedIds = request.ReplaceForms
            ? NonCollectionElementIds(request.BaseDesign)
            : NonScheduleAndNonCollectionElementIds(request.BaseDesign);
        string? firstTemplateTitle = null;
        string? firstStudyOid = null;

        var catalogById = _catalog.ListTemplates()
            .ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
        var assignmentsByTemplate = BuildTemplateAssignmentLookup(request.TemplateAssignments);

        foreach (var rawId in request.TemplateIds!.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var trimmedId = rawId.Trim();
            var templateBytes = _catalog.ReadTemplateBytes(trimmedId);
            if (templateBytes is null)
            {
                problems.Add($"Bundled CDISC Library template '{trimmedId}' was not found.");
                continue;
            }

            var odm = await OdmDesignImporter.ImportAsync(templateBytes, resolveConcept, batchUsedIds, cancellationToken, resolveTerminology).ConfigureAwait(false);
            firstTemplateTitle ??= odm.Title;
            firstStudyOid ??= odm.StudyOid;
            notes.AddRange(odm.Notes);
            if (!odm.IsSuccess)
            {
                problems.AddRange(odm.Problems.Select(p => $"Template '{trimmedId}': {p}"));
                continue;
            }

            catalogById.TryGetValue(trimmedId, out var metadata);
            specsByTemplate.Add((trimmedId, metadata, odm.CollectionSpecs));
            importedSpecs.AddRange(odm.CollectionSpecs);
            if (odm.Rules is { Count: > 0 })
            {
                importedRules.AddRange(odm.Rules);
            }
        }

        var (templateEpochs, templateActivities) = BuildTemplateSchedule(
            request.BaseDesign,
            specsByTemplate,
            assignmentsByTemplate,
            problems);

        if (problems.Count > 0)
        {
            return new ProtocolDesignImportResult(null, problems, DeduplicateNotes(notes));
        }

        return FinalizeMergedFormsDesign(
            request.BaseDesign,
            importedSpecs,
            notes,
            request.FallbackTitle ?? firstTemplateTitle ?? "Protocol Draft",
            importedRules,
            firstStudyOid,
            request.ReplaceForms,
            templateEpochs,
            templateActivities);
    }

    private static async Task<ProtocolDesignImportResult> ImportOdmPayloadAsync(
        ProtocolDesignImportRequest request,
        ProtocolConceptResolver resolveConcept,
        ProtocolTerminologyResolver? resolveTerminology,
        CancellationToken cancellationToken)
    {
        var reservedIds = request.ReplaceForms
            ? NonCollectionElementIds(request.BaseDesign)
            : NonScheduleAndNonCollectionElementIds(request.BaseDesign);
        var odm = await OdmDesignImporter.ImportAsync(request.RawBytes!, resolveConcept, reservedIds, cancellationToken, resolveTerminology).ConfigureAwait(false);
        if (odm.PayloadTooLarge)
        {
            return new ProtocolDesignImportResult(null, odm.Problems, odm.Notes, PayloadTooLarge: true);
        }

        if (!odm.IsSuccess)
        {
            return new ProtocolDesignImportResult(null, odm.Problems, odm.Notes);
        }

        var fallbackTitle = FirstNonBlank(request.BaseDesign?.Title, odm.Title, request.FallbackTitle, "Imported ODM Protocol")!;
        return FinalizeMergedFormsDesign(
            request.BaseDesign,
            odm.CollectionSpecs,
            odm.Notes,
            fallbackTitle,
            odm.Rules,
            odm.StudyOid,
            request.ReplaceForms,
            odm.Epochs,
            odm.PlannedActivities);
    }

    private static async Task<ProtocolDesignImportResult> ImportUsdmPayloadAsync(
        ProtocolDesignImportRequest request,
        ProtocolConceptResolver resolveConcept,
        ProtocolTerminologyResolver? resolveTerminology,
        CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = DecodeUtf8(request.RawBytes!);
        }
        catch (DecoderFallbackException)
        {
            return new ProtocolDesignImportResult(null, ["Uploaded JSON file is not valid UTF-8 text."], []);
        }

        var bcMetadata = ExtractUsdmBiomedicalConceptMetadata(json, out var vendorNotes);
        var conceptProblems = new List<string>();
        var unmappedConceptNotes = new List<ProtocolImportNote>();

        async Task<ConceptRef?> ResolveBcAsync(string cdiscCode, CancellationToken ct)
        {
            var meta = bcMetadata.GetValueOrDefault(cdiscCode);
            var label = FirstNonBlank(meta?.Label, meta?.Name, cdiscCode)!;
            var definition = FirstNonBlank(meta?.Description, meta?.Label, meta?.Name, $"Biomedical concept {cdiscCode}")!;
            var resolution = await resolveConcept(
                new ProtocolConceptCandidate($"usdm:{cdiscCode}:{label}", cdiscCode, label, definition, ConceptKind.BiomedicalConcept),
                ct).ConfigureAwait(false);
            if (resolution.Concept is not { } resolved)
            {
                conceptProblems.Add(resolution.ErrorMessage ?? $"Could not resolve or define Biomedical Concept '{cdiscCode}'.");
                return null;
            }

            if (resolution.UsedFallbackSponsorConcept)
            {
                unmappedConceptNotes.Add(new ProtocolImportNote(
                    cdiscCode,
                    $"Unmapped terminology code '{cdiscCode}' ({label}) is not in the tenant Concept Registry; registered as a sponsor-local concept."));
            }

            return resolved;
        }

        var staged = await UsdmDesignImporter.StageAsync(
            json,
            ResolveBcAsync,
            options: null,
            cancellationToken,
            resolveTerminology).ConfigureAwait(false);
        var combinedNotes = staged.Notes
            .Select(n => new ProtocolImportNote(n.Source, n.Message))
            .Concat(unmappedConceptNotes)
            .Concat(vendorNotes)
            .Distinct()
            .ToList();

        if (conceptProblems.Count > 0 || staged.Problems.Count > 0 || staged.Design is null)
        {
            return new ProtocolDesignImportResult(null, [.. staged.Problems, .. conceptProblems], combinedNotes);
        }

        // Enrich imported USDM items with human-readable prompts from BiomedicalConcept labels/names.
        var promptsByBcId = ExtractUsdmPromptsByBcId(json);
        var enrichedSpecs = staged.Design.CollectionSpecs.Select(spec =>
        {
            var enrichedItems = spec.Items.Select(item =>
            {
                var dot = item.Id.LastIndexOf('.');
                var bcId = dot >= 0 ? item.Id[(dot + 1)..] : item.Id;
                var prompt = promptsByBcId.GetValueOrDefault(bcId) ?? item.Prompt;
                return prompt is not null ? item with { Prompt = prompt } : item;
            }).ToList();
            return spec with { Items = enrichedItems };
        }).ToList();

        var finalTitle = FirstNonBlank(staged.Design.Title, request.FallbackTitle, "Imported USDM Protocol")!;
        if (request.BaseDesign is null)
        {
            var enrichedDesign = staged.Design with
            {
                Title = finalTitle,
                CollectionSpecs = enrichedSpecs,
                ImportNotes = combinedNotes.Count > 0 ? combinedNotes : null,
            };

            var validation = ProtocolDesignDocument.Read(ProtocolDesignDocument.Write(enrichedDesign));
            return validation.IsValid
                ? new ProtocolDesignImportResult(validation.Design, [], combinedNotes)
                : new ProtocolDesignImportResult(null, validation.Problems, combinedNotes);
        }

        if (request.ReplaceForms)
        {
            return FinalizeMergedFormsDesign(
                request.BaseDesign,
                enrichedSpecs,
                combinedNotes,
                finalTitle,
                replaceForms: true);
        }

        return MergeUsdmDesignOntoBase(request.BaseDesign, staged.Design, enrichedSpecs, combinedNotes, finalTitle);
    }

    private static ProtocolDesignImportResult MergeUsdmDesignOntoBase(
        ProtocolDesign baseDesign,
        ProtocolDesign incomingDesign,
        IReadOnlyList<CollectionSpec> incomingSpecs,
        IReadOnlyList<ProtocolImportNote> incomingNotes,
        string fallbackTitle)
    {
        var mergedObjectives = MergeElementsById(baseDesign.Objectives, incomingDesign.Objectives);
        var mergedEndpoints = MergeElementsById(baseDesign.Endpoints, incomingDesign.Endpoints);
        var mergedEstimands = MergeElementsById(baseDesign.Estimands, incomingDesign.Estimands);
        var mergedPopulations = MergeElementsById(baseDesign.Populations, incomingDesign.Populations);
        var mergedCriteria = MergeElementsById(baseDesign.EligibilityCriteria, incomingDesign.EligibilityCriteria);
        var mergedArms = MergeElementsById(baseDesign.Arms, incomingDesign.Arms);
        var mergedCohorts = MergeElementsById(baseDesign.Cohorts, incomingDesign.Cohorts);
        var mergedInterventions = MergeElementsById(baseDesign.Interventions, incomingDesign.Interventions);
        var mergedSafetyRules = MergeElementsById(baseDesign.SafetyRules, incomingDesign.SafetyRules);
        var mergedDiscontinuationRules = MergeElementsById(baseDesign.DiscontinuationRules, incomingDesign.DiscontinuationRules);
        var mergedRandomization = incomingDesign.RandomizationScheme ?? baseDesign.RandomizationScheme;
        var mergedStatistical = incomingDesign.StatisticalDesign ?? baseDesign.StatisticalDesign;

        var preScheduleDesign = new ProtocolDesign
        {
            Title = FirstNonBlank(baseDesign.Title, fallbackTitle, "Protocol Draft")!,
            Objectives = mergedObjectives,
            Endpoints = mergedEndpoints,
            Estimands = mergedEstimands,
            Populations = mergedPopulations,
            EligibilityCriteria = mergedCriteria,
            Arms = mergedArms,
            Epochs = baseDesign.Epochs,
            Cohorts = mergedCohorts,
            Interventions = mergedInterventions,
            PlannedActivities = baseDesign.PlannedActivities,
            CollectionSpecs = baseDesign.CollectionSpecs,
            SafetyRules = mergedSafetyRules,
            DiscontinuationRules = mergedDiscontinuationRules,
            RandomizationScheme = mergedRandomization,
            StatisticalDesign = mergedStatistical,
            ImportNotes = baseDesign.ImportNotes,
        };

        return FinalizeMergedFormsDesign(
            preScheduleDesign,
            incomingSpecs,
            incomingNotes,
            fallbackTitle,
            replaceForms: false,
            incomingEpochs: incomingDesign.Epochs,
            incomingActivities: incomingDesign.PlannedActivities);
    }

    private static ProtocolDesignImportResult FinalizeMergedFormsDesign(
        ProtocolDesign? baseDesign,
        IReadOnlyList<CollectionSpec> incomingSpecs,
        IReadOnlyList<ProtocolImportNote> incomingNotes,
        string fallbackTitle,
        IReadOnlyList<Rule>? incomingRules = null,
        string? studyOid = null,
        bool replaceForms = false,
        IReadOnlyList<Epoch>? incomingEpochs = null,
        IReadOnlyList<PlannedActivity>? incomingActivities = null)
    {
        var idRenameMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var extraNotes = new List<ProtocolImportNote>();
        List<Epoch> finalEpochs;
        List<PlannedActivity> preRemapActivities;
        var incomingActivityIds = new HashSet<string>(StringComparer.Ordinal);

        if (replaceForms && baseDesign is not null)
        {
            finalEpochs = [.. baseDesign.Epochs];
            preRemapActivities = [.. baseDesign.PlannedActivities];
        }
        else
        {
            var nonScheduleIds = NonScheduleAndNonCollectionElementIds(baseDesign);
            finalEpochs = MergeEpochs(baseDesign?.Epochs ?? [], incomingEpochs ?? [], nonScheduleIds, out var epochIdMap);
            foreach (var epoch in finalEpochs)
            {
                nonScheduleIds.Add(epoch.Id);
            }

            preRemapActivities = MergePlannedActivities(
                baseDesign?.PlannedActivities ?? [],
                incomingActivities ?? [],
                epochIdMap,
                nonScheduleIds,
                incomingActivityIds);
        }

        var usedIds = NonScheduleAndNonCollectionElementIds(baseDesign);
        foreach (var epoch in finalEpochs)
        {
            usedIds.Add(epoch.Id);
        }

        foreach (var activity in preRemapActivities)
        {
            usedIds.Add(activity.Id);
        }

        var mergedSpecs = replaceForms
            ? AllocateReplacementSpecs(incomingSpecs, usedIds, idRenameMap)
            : MergeCollectionSpecsById(baseDesign?.CollectionSpecs ?? [], incomingSpecs, usedIds, idRenameMap);

        var validSpecIds = mergedSpecs.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var finalActivities = new List<PlannedActivity>(preRemapActivities.Count);
        foreach (var activity in preRemapActivities)
        {
            var remappedSpecIds = incomingActivityIds.Contains(activity.Id)
                ? activity.CollectionSpecIds
                    .Select(id => idRenameMap.GetValueOrDefault(id, id))
                    .Distinct(StringComparer.Ordinal)
                    .ToList()
                : activity.CollectionSpecIds;

            if (replaceForms && baseDesign is not null)
            {
                var removedIds = remappedSpecIds.Where(id => !validSpecIds.Contains(id)).ToList();
                if (removedIds.Count > 0)
                {
                    var keptIds = remappedSpecIds.Where(validSpecIds.Contains).ToList();
                    finalActivities.Add(activity with { CollectionSpecIds = keptIds });
                    extraNotes.Add(new ProtocolImportNote(
                        activity.Id,
                        $"Pruned removed form reference(s) [{string.Join(", ", removedIds)}] from planned activity '{activity.Name}' ({activity.Id}) after replacing draft forms."));
                    continue;
                }
            }

            finalActivities.Add(ReferenceEquals(remappedSpecIds, activity.CollectionSpecIds)
                ? activity
                : activity with { CollectionSpecIds = remappedSpecIds });
        }

        var mergedNotes = DeduplicateNotes((baseDesign?.ImportNotes ?? []).Concat(incomingNotes).Concat(extraNotes));
        var title = FirstNonBlank(baseDesign?.Title, fallbackTitle, "Protocol Draft")!;
        var candidateDesign = (baseDesign ?? new ProtocolDesign()) with
        {
            Title = title,
            Epochs = finalEpochs,
            PlannedActivities = finalActivities,
            CollectionSpecs = mergedSpecs,
            ImportNotes = mergedNotes.Count > 0 ? mergedNotes : null,
        };

        var check = ProtocolDesignDocument.Read(ProtocolDesignDocument.Write(candidateDesign));
        if (!check.IsValid)
        {
            return new ProtocolDesignImportResult(null, check.Problems, mergedNotes);
        }

        ImportedRulePack? importedPack = null;
        if (incomingRules is { Count: > 0 })
        {
            var usedRuleIds = new HashSet<string>(StringComparer.Ordinal);
            List<Rule> remappedRules;
            try
            {
                remappedRules = incomingRules.Select(rule =>
                {
                    var mappedDataset = rule.Applicability.Dataset is not null && idRenameMap.TryGetValue(rule.Applicability.Dataset, out var ds)
                        ? ds
                        : rule.Applicability.Dataset;
                    var mappedCondition = OdmFormalExpressionParser.RewriteVariables(
                        rule.Condition,
                        varName => idRenameMap.TryGetValue(varName, out var mappedVar) ? mappedVar : varName);
                    var uniqueRuleId = OdmDesignImporter.AllocateRuleId(rule.Id, usedRuleIds);
                    return rule with
                    {
                        Id = uniqueRuleId,
                        Applicability = rule.Applicability with { Dataset = mappedDataset },
                        Condition = mappedCondition,
                    };
                }).ToList();
            }
            catch (FormatException ex)
            {
                return new ProtocolDesignImportResult(null, [ex.Message], mergedNotes);
            }

            var packTitle = $"{title} Edit Checks";
            if (packTitle.Length > RulePackJson.MaxTextLength)
            {
                packTitle = packTitle[..RulePackJson.MaxTextLength];
            }

            var pack = new RulePack(RuleAuthority.Study, packTitle, remappedRules);
            JsonElement packJson;
            try
            {
                packJson = RulePackJson.ToJson(pack);
            }
            catch (JsonException ex)
            {
                return new ProtocolDesignImportResult(null, [$"Compiled rule pack exceeds JSON limits: {ex.Message}"], mergedNotes);
            }

            var (_, packProblems) = RulePackJson.Read(packJson);
            if (packProblems.Count > 0)
            {
                return new ProtocolDesignImportResult(null, packProblems, mergedNotes);
            }

            var keySlug = BuildLibraryKeySlug(FirstNonBlank(studyOid, title, "odm")!);
            importedPack = new ImportedRulePack(keySlug, packTitle, remappedRules.Count, packJson);
        }

        return new ProtocolDesignImportResult(check.Design, [], mergedNotes, RulePack: importedPack);
    }

    private static List<CollectionSpec> AllocateReplacementSpecs(
        IReadOnlyList<CollectionSpec> incomingSpecs,
        HashSet<string> usedIds,
        Dictionary<string, string> idRenameMap)
    {
        var specs = new List<CollectionSpec>(incomingSpecs.Count);
        foreach (var spec in incomingSpecs)
        {
            specs.Add(AllocateSpecAndItems(spec, priorSpec: null, usedIds, idRenameMap));
        }

        return specs;
    }

    private static List<CollectionSpec> MergeCollectionSpecsById(
        IReadOnlyList<CollectionSpec> baseSpecs,
        IReadOnlyList<CollectionSpec> incomingSpecs,
        HashSet<string> usedIds,
        Dictionary<string, string> idRenameMap)
    {
        var incomingIds = incomingSpecs.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var matchedExistingById = new Dictionary<string, CollectionSpec>(StringComparer.Ordinal);

        foreach (var existing in baseSpecs)
        {
            if (incomingIds.Contains(existing.Id))
            {
                matchedExistingById[existing.Id] = existing;
                continue;
            }

            usedIds.Add(existing.Id);
            foreach (var item in existing.Items)
            {
                usedIds.Add(item.Id);
            }
        }

        var updatedByExistingId = new Dictionary<string, CollectionSpec>(StringComparer.Ordinal);
        var appendedSpecs = new List<CollectionSpec>();

        foreach (var spec in incomingSpecs)
        {
            var updatesExisting = matchedExistingById.TryGetValue(spec.Id, out var priorSpec)
                && !updatedByExistingId.ContainsKey(spec.Id);
            var allocated = AllocateSpecAndItems(spec, updatesExisting ? priorSpec : null, usedIds, idRenameMap);
            if (updatesExisting && string.Equals(allocated.Id, spec.Id, StringComparison.Ordinal))
            {
                updatedByExistingId[spec.Id] = allocated;
            }
            else
            {
                appendedSpecs.Add(allocated);
            }
        }

        var merged = new List<CollectionSpec>(baseSpecs.Count + appendedSpecs.Count);
        foreach (var existing in baseSpecs)
        {
            merged.Add(updatedByExistingId.GetValueOrDefault(existing.Id, existing));
        }

        merged.AddRange(appendedSpecs);
        return merged;
    }

    private static CollectionSpec AllocateSpecAndItems(
        CollectionSpec spec,
        CollectionSpec? priorSpec,
        HashSet<string> usedIds,
        Dictionary<string, string> idRenameMap)
    {
        var specId = OdmDesignImporter.AllocateUniqueElementId(spec.Id, "Form", usedIds);
        idRenameMap[spec.Id] = specId;
        var priorItemsById = priorSpec?.Items.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var adjustedItems = spec.Items.Select(item =>
        {
            var candidate = usedIds.Contains(item.Id) && !item.Id.StartsWith($"{specId}.", StringComparison.Ordinal)
                ? $"{specId}.{item.Id}"
                : item.Id;
            var itemId = OdmDesignImporter.AllocateUniqueElementId(candidate, "Item", usedIds);
            idRenameMap[item.Id] = itemId;
            idRenameMap[$"{spec.Id}.{item.Id}"] = $"{specId}.{itemId}";
            var adjusted = itemId == item.Id ? item : item with { Id = itemId };
            if (adjusted.Purpose is null
                && priorItemsById is not null
                && priorItemsById.TryGetValue(itemId, out var priorItem)
                && priorItem.Purpose is not null)
            {
                adjusted = adjusted with { Purpose = priorItem.Purpose };
            }

            return adjusted;
        }).ToList();

        return spec with
        {
            Id = specId,
            Items = adjustedItems,
            Purpose = spec.Purpose ?? priorSpec?.Purpose,
        };
    }

    private static List<T> MergeElementsById<T>(IReadOnlyList<T> baseElements, IReadOnlyList<T> incomingElements)
        where T : IProtocolElement
    {
        if (incomingElements.Count == 0)
        {
            return [.. baseElements];
        }

        if (baseElements.Count == 0)
        {
            return [.. incomingElements];
        }

        var incomingById = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var item in incomingElements)
        {
            incomingById[item.Id] = item;
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var merged = new List<T>(baseElements.Count + incomingElements.Count);
        foreach (var existing in baseElements)
        {
            seenIds.Add(existing.Id);
            merged.Add(incomingById.TryGetValue(existing.Id, out var replacement) ? replacement : existing);
        }

        foreach (var incoming in incomingElements)
        {
            if (seenIds.Add(incoming.Id))
            {
                merged.Add(incoming);
            }
        }

        return merged;
    }

    private static List<Epoch> MergeEpochs(
        IReadOnlyList<Epoch> baseEpochs,
        IReadOnlyList<Epoch> incomingEpochs,
        HashSet<string> reservedNonScheduleIds,
        out Dictionary<string, string> epochIdMap)
    {
        epochIdMap = new Dictionary<string, string>(StringComparer.Ordinal);
        if (incomingEpochs.Count == 0)
        {
            return [.. baseEpochs];
        }

        var usedEpochAndOtherIds = new HashSet<string>(reservedNonScheduleIds, StringComparer.Ordinal);
        var merged = new List<Epoch>(baseEpochs.Count + incomingEpochs.Count);
        var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var existing in baseEpochs)
        {
            usedEpochAndOtherIds.Add(existing.Id);
            indexById[existing.Id] = merged.Count;
            merged.Add(existing);
        }

        int nextOrder = merged.Count > 0 ? merged.Max(e => e.Order) + 1 : 1;
        foreach (var incoming in incomingEpochs)
        {
            if (indexById.TryGetValue(incoming.Id, out var existingIdx))
            {
                var prior = merged[existingIdx];
                epochIdMap[incoming.Id] = prior.Id;
                merged[existingIdx] = new Epoch(prior.Id, incoming.Name, prior.Order);
                continue;
            }

            var allocatedId = OdmDesignImporter.AllocateUniqueElementId(incoming.Id, "Epoch", usedEpochAndOtherIds);
            epochIdMap[incoming.Id] = allocatedId;
            var order = baseEpochs.Count == 0 ? incoming.Order : nextOrder++;
            indexById[allocatedId] = merged.Count;
            merged.Add(new Epoch(allocatedId, incoming.Name, order));
        }

        return merged;
    }

    private static List<PlannedActivity> MergePlannedActivities(
        IReadOnlyList<PlannedActivity> baseActivities,
        IReadOnlyList<PlannedActivity> incomingActivities,
        IReadOnlyDictionary<string, string> epochIdMap,
        HashSet<string> usedNonCollectionIds,
        HashSet<string> incomingActivityIds)
    {
        if (incomingActivities.Count == 0)
        {
            return [.. baseActivities];
        }

        var usedIds = new HashSet<string>(usedNonCollectionIds, StringComparer.Ordinal);
        var merged = new List<PlannedActivity>(baseActivities.Count + incomingActivities.Count);
        var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var existing in baseActivities)
        {
            usedIds.Add(existing.Id);
            indexById[existing.Id] = merged.Count;
            merged.Add(existing);
        }

        foreach (var incoming in incomingActivities)
        {
            var mappedEpochId = epochIdMap.GetValueOrDefault(incoming.EpochId, incoming.EpochId);
            if (indexById.TryGetValue(incoming.Id, out var existingIdx))
            {
                var prior = merged[existingIdx];
                incomingActivityIds.Add(prior.Id);
                merged[existingIdx] = incoming with
                {
                    Id = prior.Id,
                    EpochId = mappedEpochId,
                    Timing = incoming.Timing ?? prior.Timing,
                    Purpose = incoming.Purpose ?? prior.Purpose,
                    Repeating = incoming.Repeating || prior.Repeating,
                };
                continue;
            }

            var allocatedId = OdmDesignImporter.AllocateUniqueElementId(incoming.Id, "Activity", usedIds);
            incomingActivityIds.Add(allocatedId);
            indexById[allocatedId] = merged.Count;
            merged.Add(incoming with
            {
                Id = allocatedId,
                EpochId = mappedEpochId,
            });
        }

        return merged;
    }

    private static ImportedRulePack? MergeRulePacks(
        ImportedRulePack? first,
        ImportedRulePack? second,
        string designTitle,
        out IReadOnlyList<string> problems)
    {
        problems = [];
        if (first is null)
        {
            return second;
        }

        if (second is null)
        {
            return first;
        }

        var (firstPack, firstProblems) = RulePackJson.Read(first.Content);
        if (firstProblems.Count > 0 || firstPack is null)
        {
            problems = firstProblems;
            return null;
        }

        var (secondPack, secondProblems) = RulePackJson.Read(second.Content);
        if (secondProblems.Count > 0 || secondPack is null)
        {
            problems = secondProblems;
            return null;
        }

        var usedRuleIds = new HashSet<string>(StringComparer.Ordinal);
        var combinedRules = new List<Rule>(firstPack.Rules.Count + secondPack.Rules.Count);
        foreach (var rule in firstPack.Rules.Concat(secondPack.Rules))
        {
            var uniqueId = OdmDesignImporter.AllocateRuleId(rule.Id, usedRuleIds);
            combinedRules.Add(uniqueId == rule.Id ? rule : rule with { Id = uniqueId });
        }

        var packTitle = $"{designTitle} Edit Checks";
        if (packTitle.Length > RulePackJson.MaxTextLength)
        {
            packTitle = packTitle[..RulePackJson.MaxTextLength];
        }

        var merged = new RulePack(RuleAuthority.Study, packTitle, combinedRules);
        var mergedJson = RulePackJson.ToJson(merged);
        var (_, mergedProblems) = RulePackJson.Read(mergedJson);
        if (mergedProblems.Count > 0)
        {
            problems = mergedProblems;
            return null;
        }

        return new ImportedRulePack(first.Key, packTitle, combinedRules.Count, mergedJson);
    }

    private static string BuildLibraryKeySlug(string source)
    {
        var sb = new StringBuilder("odm-");
        bool lastDash = true;
        foreach (var ch in source)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                lastDash = false;
            }
            else if (!lastDash)
            {
                sb.Append('-');
                lastDash = true;
            }
        }

        var slug = sb.ToString().Trim('-');
        if (slug.Length > 52)
        {
            slug = slug[..52].TrimEnd('-');
        }

        return $"{slug}-edit-checks";
    }

    private static Dictionary<string, IReadOnlyList<string>> BuildTemplateAssignmentLookup(
        IReadOnlyList<TemplateActivityAssignment>? assignments)
    {
        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (assignments is null)
        {
            return map;
        }

        foreach (var assignment in assignments)
        {
            if (string.IsNullOrWhiteSpace(assignment.TemplateId))
            {
                continue;
            }

            var cleanedIds = (assignment.ActivityIds ?? [])
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            map[assignment.TemplateId.Trim()] = cleanedIds;
        }

        return map;
    }

    private static (List<Epoch> Epochs, List<PlannedActivity> Activities) BuildTemplateSchedule(
        ProtocolDesign? baseDesign,
        IReadOnlyList<(string TemplateId, BundledProtocolTemplate? Metadata, IReadOnlyList<CollectionSpec> Specs)> specsByTemplate,
        IReadOnlyDictionary<string, IReadOnlyList<string>> assignmentsByTemplate,
        List<string> problems)
    {
        if (specsByTemplate.Count == 0)
        {
            return ([], []);
        }

        var baseActivitiesById = (baseDesign?.PlannedActivities ?? [])
            .ToDictionary(a => a.Id, StringComparer.Ordinal);
        var starterActivitiesById = DefaultTemplateActivities
            .ToDictionary(a => a.Id, StringComparer.Ordinal);
        var starterEpochsById = DefaultTemplateEpochs
            .ToDictionary(e => e.Id, StringComparer.Ordinal);

        var assignedSpecsByActivity = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void AddSpecToActivity(string activityId, string specId)
        {
            if (!assignedSpecsByActivity.TryGetValue(activityId, out var list))
            {
                list = [];
                assignedSpecsByActivity[activityId] = list;
            }

            if (!list.Contains(specId, StringComparer.Ordinal))
            {
                list.Add(specId);
            }
        }

        foreach (var (templateId, metadata, specs) in specsByTemplate)
        {
            if (assignmentsByTemplate.TryGetValue(templateId, out var explicitActivityIds))
            {
                foreach (var activityId in explicitActivityIds)
                {
                    if (!baseActivitiesById.ContainsKey(activityId) && !starterActivitiesById.ContainsKey(activityId))
                    {
                        problems.Add($"Template '{templateId}' assignment references unknown planned activity '{activityId}'.");
                        continue;
                    }

                    foreach (var spec in specs)
                    {
                        AddSpecToActivity(activityId, spec.Id);
                    }
                }

                continue;
            }

            foreach (var spec in specs)
            {
                if (spec.Repeating || metadata is { Repeating: true })
                {
                    // Repeating / log templates remain unscheduled unless explicitly assigned to visits.
                    continue;
                }

                var defaultTargetIds = SelectDefaultActivitiesForTemplate(baseDesign, metadata, spec);
                foreach (var activityId in defaultTargetIds)
                {
                    AddSpecToActivity(activityId, spec.Id);
                }
            }
        }

        if (assignedSpecsByActivity.Count == 0)
        {
            return ([], []);
        }

        var epochs = new List<Epoch>();
        var seenEpochIds = new HashSet<string>(StringComparer.Ordinal);
        var activities = new List<PlannedActivity>();

        // Preserve base activity order first, then starter activity order.
        foreach (var baseAct in baseDesign?.PlannedActivities ?? [])
        {
            if (assignedSpecsByActivity.TryGetValue(baseAct.Id, out var specIds) && specIds.Count > 0)
            {
                var combinedIds = baseAct.CollectionSpecIds
                    .Concat(specIds)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                activities.Add(baseAct with { CollectionSpecIds = combinedIds });
            }
        }

        foreach (var starterAct in DefaultTemplateActivities)
        {
            if (baseActivitiesById.ContainsKey(starterAct.Id))
            {
                continue;
            }

            if (assignedSpecsByActivity.TryGetValue(starterAct.Id, out var specIds) && specIds.Count > 0)
            {
                if (starterEpochsById.TryGetValue(starterAct.EpochId, out var starterEpoch) && seenEpochIds.Add(starterEpoch.Id))
                {
                    epochs.Add(starterEpoch);
                }

                activities.Add(starterAct with { CollectionSpecIds = specIds });
            }
        }

        return (epochs, activities);
    }

    private static IReadOnlyList<string> SelectDefaultActivitiesForTemplate(
        ProtocolDesign? baseDesign,
        BundledProtocolTemplate? metadata,
        CollectionSpec spec)
    {
        var label = $"{metadata?.Category} {metadata?.FormName} {spec.Name}".ToLowerInvariant();
        bool isScreeningOnly = label.Contains("inclusion", StringComparison.Ordinal)
            || label.Contains("exclusion", StringComparison.Ordinal)
            || label.Contains("eligibility", StringComparison.Ordinal)
            || label.Contains("medical history", StringComparison.Ordinal)
            || label.Contains("informed consent", StringComparison.Ordinal);
        bool isBaselineOnly = label.Contains("demographics", StringComparison.Ordinal)
            || label.Contains("subject characteristics", StringComparison.Ordinal)
            || label.Contains("substance use", StringComparison.Ordinal);
        bool isEndOfStudyOnly = label.Contains("disposition", StringComparison.Ordinal)
            || label.Contains("subject status", StringComparison.Ordinal)
            || label.Contains("death", StringComparison.Ordinal)
            || label.Contains("end of study", StringComparison.Ordinal);

        if (baseDesign is { PlannedActivities.Count: > 0 })
        {
            var scheduled = baseDesign.PlannedActivities
                .Where(a => !a.Repeating && a.Timing is not null)
                .ToList();
            if (scheduled.Count == 0)
            {
                scheduled = [.. baseDesign.PlannedActivities];
            }

            if (isScreeningOnly)
            {
                var scr = scheduled.FirstOrDefault(a => a.Name.Contains("screen", StringComparison.OrdinalIgnoreCase) || (a.Timing?.Day ?? 1) < 0)
                    ?? scheduled[0];
                return [scr.Id];
            }

            if (isBaselineOnly)
            {
                var bl = scheduled.FirstOrDefault(a => a.Name.Contains("baseline", StringComparison.OrdinalIgnoreCase) || a.Timing?.Day == 1)
                    ?? scheduled[0];
                return [bl.Id];
            }

            if (isEndOfStudyOnly)
            {
                return [scheduled[^1].Id];
            }

            return [.. scheduled.Select(a => a.Id)];
        }

        if (isScreeningOnly)
        {
            return ["V.SCREENING"];
        }

        if (isBaselineOnly)
        {
            return ["V.BASELINE"];
        }

        if (isEndOfStudyOnly)
        {
            return ["V.EOS"];
        }

        return ["V.SCREENING", "V.BASELINE", "V.WEEK4", "V.EOS"];
    }

    private static HashSet<string> NonCollectionElementIds(ProtocolDesign? design)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (design is null)
        {
            return ids;
        }

        foreach (var entry in design.Elements().Where(e => e.Kind is not (ProtocolElementKind.CollectionSpec or ProtocolElementKind.CollectionItem)))
        {
            ids.Add(entry.Id);
        }

        return ids;
    }

    private static HashSet<string> NonScheduleAndNonCollectionElementIds(ProtocolDesign? design)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (design is null)
        {
            return ids;
        }

        foreach (var entry in design.Elements().Where(e => e.Kind is not (
            ProtocolElementKind.CollectionSpec
            or ProtocolElementKind.CollectionItem
            or ProtocolElementKind.Epoch
            or ProtocolElementKind.PlannedActivity)))
        {
            ids.Add(entry.Id);
        }

        return ids;
    }

    private static ProtocolImportFormat DetectFormat(byte[] rawBytes, string? fileName, ProtocolImportFormat requested)
    {
        if (requested != ProtocolImportFormat.Auto)
        {
            return requested;
        }

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            if (fileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                return ProtocolImportFormat.OdmXml;
            }

            if (fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                return ProtocolImportFormat.UsdmJson;
            }
        }

        var span = StripUtf8Bom(rawBytes);
        foreach (byte b in span)
        {
            if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                continue;
            }

            return b switch
            {
                (byte)'<' => ProtocolImportFormat.OdmXml,
                (byte)'{' or (byte)'[' => ProtocolImportFormat.UsdmJson,
                _ => ProtocolImportFormat.Auto,
            };
        }

        return ProtocolImportFormat.Auto;
    }

    private static string DecodeUtf8(byte[] rawBytes)
    {
        var utf8Strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        return utf8Strict.GetString(StripUtf8Bom(rawBytes));
    }

    private static ReadOnlySpan<byte> StripUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
            ? bytes.AsSpan(3)
            : bytes.AsSpan();

    private static Dictionary<string, UsdmBcMeta> ExtractUsdmBiomedicalConceptMetadata(
        string json,
        out List<ProtocolImportNote> vendorNotes)
    {
        vendorNotes = [];
        var map = new Dictionary<string, UsdmBcMeta>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(json);
            CollectUsdmExtensionNotes(doc.RootElement, "$", vendorNotes);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("study", out var study)
                && study.ValueKind == JsonValueKind.Object
                && study.TryGetProperty("versions", out var versions)
                && versions.ValueKind == JsonValueKind.Array)
            {
                foreach (var version in versions.EnumerateArray())
                {
                    if (version.ValueKind != JsonValueKind.Object
                        || !version.TryGetProperty("biomedicalConcepts", out var bcs)
                        || bcs.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (var bc in bcs.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object))
                    {
                        var code = ReadNestedCode(bc);
                        if (string.IsNullOrWhiteSpace(code))
                        {
                            continue;
                        }

                        map[code] = new UsdmBcMeta(
                            ReadStr(bc, "name"),
                            ReadStr(bc, "label"),
                            ReadStr(bc, "reference") ?? ReadStr(bc, "description"));
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Handled and reported by UsdmDesignImporter.StageAsync.
        }

        return map;
    }

    private static Dictionary<string, string> ExtractUsdmPromptsByBcId(string json)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("study", out var study)
                && study.ValueKind == JsonValueKind.Object
                && study.TryGetProperty("versions", out var versions)
                && versions.ValueKind == JsonValueKind.Array)
            {
                foreach (var version in versions.EnumerateArray())
                {
                    if (version.ValueKind != JsonValueKind.Object
                        || !version.TryGetProperty("biomedicalConcepts", out var bcs)
                        || bcs.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (var bc in bcs.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object))
                    {
                        var id = ReadStr(bc, "id");
                        var prompt = FirstNonBlank(ReadStr(bc, "label"), ReadStr(bc, "name"));
                        if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(prompt))
                        {
                            map[id] = prompt;
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Ignored after StageAsync validation.
        }

        return map;
    }

    private static void CollectUsdmExtensionNotes(JsonElement element, string path, List<ProtocolImportNote> notes)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var owner = ReadStr(element, "id") ?? ReadStr(element, "name") ?? path;
                foreach (var prop in element.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "extensionAttributes", StringComparison.Ordinal)
                        && prop.Value.ValueKind == JsonValueKind.Array
                        && prop.Value.GetArrayLength() > 0)
                    {
                        foreach (var ext in prop.Value.EnumerateArray())
                        {
                            var url = ext.ValueKind == JsonValueKind.Object
                                ? ReadStr(ext, "url") ?? ReadStr(ext, "name") ?? "extensionAttribute"
                                : "extensionAttribute";
                            notes.Add(new ProtocolImportNote(
                                owner,
                                $"Optional USDM vendor extension attribute '{url}' on '{owner}' was noted in the draft summary."));
                        }
                    }
                    else if (prop.Name.StartsWith("x-", StringComparison.OrdinalIgnoreCase)
                             || prop.Name.StartsWith("vendor", StringComparison.OrdinalIgnoreCase))
                    {
                        notes.Add(new ProtocolImportNote(
                            owner,
                            $"Optional vendor attribute '{prop.Name}' on '{owner}' was noted in the draft summary."));
                    }
                    else
                    {
                        CollectUsdmExtensionNotes(prop.Value, $"{path}.{prop.Name}", notes);
                    }
                }

                break;

            case JsonValueKind.Array:
                int idx = 0;
                foreach (var item in element.EnumerateArray())
                {
                    CollectUsdmExtensionNotes(item, $"{path}[{idx++}]", notes);
                }

                break;
        }
    }

    private static string? ReadNestedCode(JsonElement bc)
    {
        if (!bc.TryGetProperty("code", out var codeEl) || codeEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (codeEl.TryGetProperty("standardCode", out var stdEl) && stdEl.ValueKind == JsonValueKind.Object)
        {
            return ReadStr(stdEl, "code");
        }

        return ReadStr(codeEl, "code");
    }

    private static string? ReadStr(JsonElement obj, string propName) =>
        obj.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()?.Trim()
            : null;

    private static List<ProtocolImportNote> DeduplicateNotes(IEnumerable<ProtocolImportNote> notes) =>
        [.. notes.Distinct()];

    private static string? FirstNonBlank(params string?[] candidates) =>
        candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim();

    private sealed record UsdmBcMeta(string? Name, string? Label, string? Description);
}
