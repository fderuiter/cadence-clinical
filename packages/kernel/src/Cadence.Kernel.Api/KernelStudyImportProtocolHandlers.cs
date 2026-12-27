using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Execution;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cadence.Kernel.Api;

public static partial class KernelStudyImportEndpoints
{
    internal static async Task<Results<Created<KernelProtocolDraftSummaryResponse>, Ok<KernelProtocolDraftSummaryResponse>, ProblemHttpResult>> ImportProtocolDraftAsync(
        string studyRef,
        HttpContext context,
        IStudyDirectory directory,
        IProtocolVersionReader versionReader,
        IProtocolDesignImporter importer,
        IConceptRegistry concepts,
        IKernelCommandSender sender,
        IAuthorizationProbe probe,
        KernelCommandCatalog catalog,
        INodeVisibility visibility,
        ICurrentActor actor,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength is > (IProtocolDesignImporter.MaxPayloadBytes + 262_144))
        {
            return PayloadTooLargeProblem();
        }

        var reason = (changeReason.Read(context) ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        var idempotencyKey = IdempotencyKey(context);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        var tenant = KernelRequestTenant.Get(context);
        var studyLookup = await ResolveTargetStudyAsync(tenant, studyRef, directory, cancellationToken).ConfigureAwait(false);
        if (studyLookup.Problem is { } studyProblem)
        {
            return studyProblem;
        }

        var study = studyLookup.Study!;
        var studyMasks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [NodeRef.For(study.StudyId)], cancellationToken).ConfigureAwait(false);
        if (studyMasks.For(NodeRef.For(study.StudyId)) is { } mask)
        {
            return KernelProblems.NotVisible($"You may not access study '{study.StudyCode}' ({mask}).");
        }

        var parsedPayload = await ReadImportInputAsync(context, cancellationToken).ConfigureAwait(false);
        if (parsedPayload.Problem is { } payloadProblem)
        {
            return payloadProblem;
        }

        var existingVersions = await versionReader.ListForStudyAsync(tenant, study.StudyId, cancellationToken).ConfigureAwait(false);
        var derivedVersionId = ProtocolVersionId.FromGuid(DeriveGuid(tenant, "protocol-version", $"{study.StudyId}:{idempotencyKey}"));
        var plan = await PlanDraftMutationAsync(
            tenant,
            study,
            existingVersions,
            derivedVersionId,
            versionReader,
            probe,
            catalog,
            cancellationToken).ConfigureAwait(false);
        if (plan.Problem is { } planProblem)
        {
            return planProblem;
        }

        var resolvedConceptsByKey = new Dictionary<string, ProtocolConceptResolution>(StringComparer.Ordinal);
        var stagedConcepts = new List<StagedProtocolConcept>();
        var stagedBiomedicalByCode = new Dictionary<string, ConceptRef>(StringComparer.Ordinal);
        var stagedByConceptId = new Dictionary<ConceptId, ConceptRef>();
        var stagedLabelsByRef = new Dictionary<ConceptRef, string>();
        var resolvedTerminologyByKey = new Dictionary<string, ProtocolTerminologyResolution>(StringComparer.Ordinal);
        var stagedCodeSystemsById = new Dictionary<CodeSystemId, StagedCodeSystem>();
        var stagedCodeSystemVersionsById = new Dictionary<CodeSystemVersionId, StagedCodeSystemVersion>();

        async ValueTask<ProtocolConceptResolution> ResolveOrDefineConceptAsync(
            ProtocolConceptCandidate candidate,
            CancellationToken ct)
        {
            if (resolvedConceptsByKey.TryGetValue(candidate.StableKey, out var cached))
            {
                return cached;
            }

            var label = string.IsNullOrWhiteSpace(candidate.PreferredLabel) ? "Protocol Item" : candidate.PreferredLabel.Trim();
            var definition = string.IsNullOrWhiteSpace(candidate.Definition) ? label : candidate.Definition.Trim();

            if (!string.IsNullOrWhiteSpace(candidate.BiomedicalConceptCode))
            {
                var bcCode = candidate.BiomedicalConceptCode.Trim();
                if (stagedBiomedicalByCode.TryGetValue(bcCode, out var stagedBcRef))
                {
                    var stagedHit = new ProtocolConceptResolution(stagedBcRef, UsedFallbackSponsorConcept: false);
                    resolvedConceptsByKey[candidate.StableKey] = stagedHit;
                    return stagedHit;
                }

                var foundBc = await concepts.FindBiomedicalConceptAsync(tenant, bcCode, ct).ConfigureAwait(false);
                if (foundBc is not null && foundBc.Status != ConceptStatus.Deprecated)
                {
                    var hit = new ProtocolConceptResolution(foundBc.Concept, UsedFallbackSponsorConcept: false);
                    resolvedConceptsByKey[candidate.StableKey] = hit;
                    return hit;
                }

                if (foundBc is null)
                {
                    var bcConceptId = ConceptId.FromGuid(DeriveGuid(tenant, "biomedical-concept", bcCode));
                    var existingByBcId = await concepts.GetCurrentAsync(tenant, bcConceptId, ct).ConfigureAwait(false);
                    if (existingByBcId is not null
                        && existingByBcId.Status != ConceptStatus.Deprecated
                        && existingByBcId.Origin == ConceptOrigin.CdiscBiomedicalConcept
                        && string.Equals(existingByBcId.ExternalCode, bcCode, StringComparison.Ordinal))
                    {
                        var reusedBc = new ProtocolConceptResolution(existingByBcId.Concept, UsedFallbackSponsorConcept: false);
                        resolvedConceptsByKey[candidate.StableKey] = reusedBc;
                        return reusedBc;
                    }

                    if (existingByBcId is null)
                    {
                        var newBcRef = new ConceptRef(bcConceptId, 1);
                        stagedConcepts.Add(new StagedProtocolConcept(
                            bcConceptId,
                            ConceptOrigin.CdiscBiomedicalConcept,
                            bcCode,
                            ConceptKind.BiomedicalConcept,
                            label,
                            definition));
                        stagedBiomedicalByCode[bcCode] = newBcRef;
                        stagedByConceptId[bcConceptId] = newBcRef;
                        stagedLabelsByRef[newBcRef] = label;

                        var stagedResolution = new ProtocolConceptResolution(newBcRef, UsedFallbackSponsorConcept: false);
                        resolvedConceptsByKey[candidate.StableKey] = stagedResolution;
                        return stagedResolution;
                    }
                }
            }

            var usedFallback = !string.IsNullOrWhiteSpace(candidate.BiomedicalConceptCode);
            var conceptId = ConceptId.FromGuid(DeriveGuid(tenant, "import-concept", candidate.StableKey));
            if (stagedByConceptId.TryGetValue(conceptId, out var alreadyStagedSponsor))
            {
                var cachedSponsor = new ProtocolConceptResolution(alreadyStagedSponsor, UsedFallbackSponsorConcept: usedFallback);
                resolvedConceptsByKey[candidate.StableKey] = cachedSponsor;
                return cachedSponsor;
            }

            var existingConcept = await concepts.GetCurrentAsync(tenant, conceptId, ct).ConfigureAwait(false);
            if (existingConcept is not null && existingConcept.Status != ConceptStatus.Deprecated)
            {
                var reused = new ProtocolConceptResolution(existingConcept.Concept, UsedFallbackSponsorConcept: usedFallback);
                resolvedConceptsByKey[candidate.StableKey] = reused;
                return reused;
            }

            var targetSponsorId = existingConcept is null
                ? conceptId
                : ConceptId.FromGuid(DeriveGuid(tenant, "import-concept-active", candidate.StableKey));
            var sponsorRef = new ConceptRef(targetSponsorId, 1);
            if (stagedByConceptId.TryAdd(targetSponsorId, sponsorRef))
            {
                stagedConcepts.Add(new StagedProtocolConcept(
                    targetSponsorId,
                    ConceptOrigin.Sponsor,
                    ExternalCode: null,
                    candidate.Kind,
                    label,
                    definition));
                stagedLabelsByRef[sponsorRef] = label;
            }

            var created = new ProtocolConceptResolution(sponsorRef, UsedFallbackSponsorConcept: usedFallback);
            resolvedConceptsByKey[candidate.StableKey] = created;
            return created;
        }

        async ValueTask<ProtocolTerminologyResolution> ResolveOrRegisterTerminologyAsync(
            ProtocolTerminologyCandidate candidate,
            CancellationToken ct)
        {
            var boundedGroup = BoundTerminologyToken(candidate.CodelistCode);
            var normalizedEntries = NormalizeTerminologyEntries(candidate.Entries, boundedGroup);

            if (!string.IsNullOrWhiteSpace(candidate.CodeSystemUri) && !string.IsNullOrWhiteSpace(candidate.CodeSystemVersion))
            {
                foreach (var candidateUri in CandidateCodeSystemUris(candidate.CodeSystemUri))
                {
                    var preExisting = await concepts.FindCodeSystemVersionAsync(tenant, candidateUri, candidate.CodeSystemVersion.Trim(), ct).ConfigureAwait(false);
                    if (preExisting is null)
                    {
                        continue;
                    }

                    if (normalizedEntries.Count == 0)
                    {
                        if (boundedGroup is not null)
                        {
                            var emptyCheckGroup = await concepts.GetGroupAsync(tenant, preExisting.Id, boundedGroup, ct).ConfigureAwait(false);
                            if (emptyCheckGroup.Count > 0)
                            {
                                return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id, boundedGroup));
                            }
                        }

                        return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id));
                    }

                    if (boundedGroup is not null)
                    {
                        var existingGroup = await concepts.GetGroupAsync(tenant, preExisting.Id, boundedGroup, ct).ConfigureAwait(false);
                        var groupCodes = existingGroup.Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
                        if (existingGroup.Count == normalizedEntries.Count
                            && normalizedEntries.All(e => groupCodes.Contains(e.Code)))
                        {
                            return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id, boundedGroup));
                        }
                    }
                }
            }

            if (normalizedEntries.Count == 0)
            {
                return new ProtocolTerminologyResolution(null);
            }

            var effectiveGroup = boundedGroup ?? BoundTerminologyToken(candidate.SourceKey) ?? "codelist";
            var groupedEntries = normalizedEntries
                .Select(e => e.GroupCode == effectiveGroup ? e : e with { GroupCode = effectiveGroup })
                .ToList();

            var licence = InferLicenceClass(candidate.CodeSystemUri);
            var systemUri = licence switch
            {
                LicenseClass.Licensed => "urn:cadence:terminology:protocol-codelists:licensed",
                LicenseClass.AcceptedTerms => "urn:cadence:terminology:protocol-codelists:accepted-terms",
                _ => "urn:cadence:terminology:protocol-codelists",
            };

            var packageBytes = SerializeTerminologyEntries(groupedEntries);
            var digest = Convert.ToHexStringLower(SHA256.HashData(packageBytes));
            var versionPrefix = SanitizeVersionPrefix(effectiveGroup);
            var versionLabel = $"{versionPrefix}-{digest[..16]}";
            var cacheKey = $"{systemUri}|{versionLabel}|{effectiveGroup}";
            if (resolvedTerminologyByKey.TryGetValue(cacheKey, out var cachedTerminology))
            {
                return cachedTerminology;
            }

            var existingPinned = await concepts.FindCodeSystemVersionAsync(tenant, systemUri, versionLabel, ct).ConfigureAwait(false);
            if (existingPinned is not null)
            {
                var reusedBinding = new ProtocolTerminologyResolution(new TerminologyBinding(existingPinned.Id, effectiveGroup));
                resolvedTerminologyByKey[cacheKey] = reusedBinding;
                return reusedBinding;
            }

            var codeSystemId = CodeSystemId.FromGuid(DeriveGuid(tenant, "import-codesystem", systemUri));
            stagedCodeSystemsById.TryAdd(codeSystemId, new StagedCodeSystem(codeSystemId, systemUri, licence));

            var versionId = CodeSystemVersionId.FromGuid(DeriveGuid(tenant, "import-codesystem-version", $"{systemUri}:{versionLabel}"));
            var releasedOn = !string.IsNullOrWhiteSpace(candidate.CodeSystemVersion)
                && DateOnly.TryParseExact(candidate.CodeSystemVersion.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedRelease)
                    ? parsedRelease
                    : new DateOnly(2026, 1, 1);
            stagedCodeSystemVersionsById.TryAdd(
                versionId,
                new StagedCodeSystemVersion(
                    versionId,
                    codeSystemId,
                    systemUri,
                    versionLabel,
                    releasedOn,
                    new TerminologyPackage(
                        digest,
                        $"{versionPrefix}.json",
                        systemUri,
                        packageBytes.LongLength,
                        "application/vnd.cadence.codelist+json"),
                    groupedEntries));

            var createdBinding = new ProtocolTerminologyResolution(new TerminologyBinding(versionId, effectiveGroup));
            resolvedTerminologyByKey[cacheKey] = createdBinding;
            return createdBinding;
        }

        var importOutcome = await importer.ImportAsync(
            new ProtocolDesignImportRequest(
                RawBytes: parsedPayload.RawBytes,
                FileName: parsedPayload.FileName,
                Format: parsedPayload.Format,
                TemplateIds: parsedPayload.TemplateIds,
                BaseDesign: plan.BaseDesign,
                FallbackTitle: study.Title,
                ReplaceForms: parsedPayload.ReplaceForms,
                TemplateAssignments: parsedPayload.TemplateAssignments),
            ResolveOrDefineConceptAsync,
            cancellationToken,
            ResolveOrRegisterTerminologyAsync).ConfigureAwait(false);

        if (importOutcome.PayloadTooLarge)
        {
            return PayloadTooLargeProblem(importOutcome.Problems.FirstOrDefault());
        }

        if (!importOutcome.IsSuccess || importOutcome.Design is null)
        {
            return ValidationFailedProblem(importOutcome.Problems);
        }

        if (stagedConcepts.Count > 0
            && !await IsPermittedAsync(tenant, typeof(DefineConcept), NodeRef.For(tenant), probe, catalog, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied);
        }

        if (stagedCodeSystemsById.Count > 0
            && !await IsPermittedAsync(tenant, typeof(RegisterCodeSystem), NodeRef.For(tenant), probe, catalog, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied);
        }

        foreach (var targetCodeSystemId in stagedCodeSystemVersionsById.Values.Select(v => v.CodeSystemId).Distinct())
        {
            if (!await IsPermittedAsync(tenant, typeof(ImportCodeSystemVersion), NodeRef.For(targetCodeSystemId), probe, catalog, cancellationToken).ConfigureAwait(false))
            {
                return KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied);
            }
        }

        if (importOutcome.RulePack is not null
            && !await IsPermittedAsync(tenant, typeof(DraftLibraryItem), NodeRef.For(tenant), probe, catalog, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied);
        }

        foreach (var stagedCodeSystem in stagedCodeSystemsById.Values)
        {
            var registered = await sender.SendAsync(
                new RegisterCodeSystem(
                    tenant,
                    stagedCodeSystem.CodeSystemId,
                    stagedCodeSystem.SystemUri,
                    "Protocol Imported Codelists",
                    "Cadence Protocol Import",
                    stagedCodeSystem.License,
                    DeriveSubIdempotencyKey(idempotencyKey, "codesystem", stagedCodeSystem.CodeSystemId.Value),
                    reason),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!registered.IsSuccess && !string.Equals(registered.Error?.Code, KernelErrors.AlreadyExists.Code, StringComparison.Ordinal))
            {
                return KernelErrorEndpoints.Problem(registered.Error!);
            }
        }

        foreach (var stagedVersion in stagedCodeSystemVersionsById.Values)
        {
            var imported = await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenant,
                    stagedVersion.VersionId,
                    stagedVersion.CodeSystemId,
                    stagedVersion.VersionLabel,
                    stagedVersion.ReleasedOn,
                    stagedVersion.Package,
                    stagedVersion.Entries,
                    DeriveSubIdempotencyKey(idempotencyKey, "codesystem-version", stagedVersion.VersionId.Value),
                    reason),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!imported.IsSuccess && !string.Equals(imported.Error?.Code, KernelErrors.AlreadyExists.Code, StringComparison.Ordinal))
            {
                return KernelErrorEndpoints.Problem(imported.Error!);
            }
        }

        var serializedDesign = ProtocolDesignDocument.Write(importOutcome.Design);
        var amendment = BuildProtocolAmendment(
            plan,
            importOutcome.Design,
            serializedDesign,
            reason,
            parsedPayload.AmendmentClassification,
            parsedPayload.TransitionPolicy);

        var requestFingerprint = ComputeImportRequestFingerprint(study.StudyId, parsedPayload);
        var persistResult = await sender.SendAsync(
            new ImportProtocolDraft(
                tenant,
                study.StudyId,
                plan.Mode,
                plan.TargetVersionId,
                plan.ParentVersionId,
                serializedDesign,
                amendment,
                stagedConcepts,
                idempotencyKey,
                reason,
                requestFingerprint,
                ExpectedVersion: parsedPayload.ExpectedVersion ?? plan.Basis),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!persistResult.IsSuccess || persistResult.Value is null)
        {
            return KernelErrorEndpoints.Problem(persistResult.Error!);
        }

        var persistedState = persistResult.Value;
        var persistedSummary = await versionReader.GetAsync(tenant, persistedState.ProtocolVersionId, cancellationToken).ConfigureAwait(false)
            ?? new ProtocolVersionSummary(
                persistedState.ProtocolVersionId,
                persistedState.StudyId,
                persistedState.Number,
                plan.ParentVersionId,
                persistedState.Status,
                persistedState.ContentHash,
                amendment?.Intent ?? plan.AmendmentIntent,
                null,
                null);
        var effectiveDesign = persistResult.Replayed
            ? await versionReader.GetDesignAsync(tenant, persistedState.ProtocolVersionId, cancellationToken).ConfigureAwait(false) ?? importOutcome.Design
            : importOutcome.Design;
        var effectiveAmendment = persistResult.Replayed
            ? await versionReader.GetAmendmentAsync(tenant, persistedState.ProtocolVersionId, cancellationToken).ConfigureAwait(false) ?? amendment
            : amendment;

        KernelImportedRulePackSummaryResponse? draftedRulePack = null;
        if (importOutcome.RulePack is { } rulePack)
        {
            var libraryItemId = LibraryItemId.FromGuid(DeriveGuid(tenant, "import-rule-pack", $"{study.StudyId}:{idempotencyKey}"));
            var draftItemResult = await sender.SendAsync(
                new DraftLibraryItem(
                    tenant,
                    libraryItemId,
                    LibraryItemKind.RulePack,
                    rulePack.Key,
                    rulePack.Title,
                    rulePack.Content,
                    [],
                    $"{idempotencyKey}:rule-pack",
                    reason),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!draftItemResult.IsSuccess)
            {
                return KernelErrorEndpoints.Problem(draftItemResult.Error!);
            }

            draftedRulePack = KernelImportedRulePackSummaryResponse.From(draftItemResult.Value!, rulePack.Title, rulePack.RuleCount);
        }

        var conceptLabels = await ResolveConceptLabelsAsync(
            tenant,
            effectiveDesign,
            concepts,
            stagedLabelsByRef,
            cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<string, NodeRef>? importedGovernedElements = null;
        if (persistedSummary.ParentVersionId is { } importedParentId)
        {
            var parentNode = NodeRef.For(importedParentId);
            var parentMasks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [parentNode], cancellationToken).ConfigureAwait(false);
            if (parentMasks.For(parentNode) is null)
            {
                importedGovernedElements = await versionReader
                    .GetGovernedProtocolElementsAsync(tenant, persistedSummary.Id, includeApprovedAncestorWhenUnapproved: true, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        var responseBody = KernelProtocolDraftSummaryResponse.From(
            persistedSummary,
            effectiveDesign,
            conceptLabels,
            draftedRulePack,
            effectiveAmendment,
            governedElements: importedGovernedElements,
            amendmentElements: importedGovernedElements);

        return plan.CreatedNewVersion
            ? TypedResults.Created(
                $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/protocol-versions/{NodeRef.For(persistedSummary.Id)}",
                responseBody)
            : TypedResults.Ok(responseBody);
    }

}
