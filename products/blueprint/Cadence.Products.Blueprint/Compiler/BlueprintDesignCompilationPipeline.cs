using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Kernel;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Products.Blueprint.Contracts;

using Microsoft.AspNetCore.Http;

namespace Cadence.Products.Blueprint.Compiler;

internal sealed record BlueprintStagedConceptDescriptor(
    Guid ConceptId,
    string Origin,
    string? ExternalCode,
    string Kind,
    string PreferredLabel,
    string Definition);

internal sealed record BlueprintCompilationOutput(
    string CanonicalPayload,
    string[] ScheduleOfActivities,
    string[] EditCheckRuleIds,
    string Fingerprint,
    CompiledProtocolForm? CompiledForm,
    IReadOnlyList<string> ImportNotes,
    BlueprintArtifactChecksums Checksums,
    IReadOnlyList<BlueprintStagedConceptDescriptor> StagedConcepts,
    IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> StagedTerminology);

/// <summary>
/// Orchestrates CDISC USDM v4 JSON and ODM v1.3.2 XML import via <see cref="IProtocolDesignImporter"/>
/// and deterministic OpenRosa / DDF-IR / ODM form compilation via <see cref="IProtocolFormCompiler"/>.
/// </summary>
internal static class BlueprintDesignCompilationPipeline
{
    public static async Task<BlueprintCompilationOutput> ExecuteAsync(
        BlueprintCompilationRequest request,
        string version,
        DateOnly compileDate,
        IProtocolDesignImporter? designImporter,
        IProtocolFormCompiler? formCompiler,
        IConceptRegistry? conceptRegistry,
        CancellationToken cancellationToken)
    {
        string rawPayload = request.UsdmCanonicalJson.Trim();
        ProtocolImportFormat format = ResolveFormat(request.PayloadFormat, request.FileName, rawPayload);

        bool shouldImportDesign = format == ProtocolImportFormat.OdmXml
            || IsStructuredUsdmPayload(rawPayload, request.PayloadFormat);

        if (!shouldImportDesign)
        {
            string canonicalJson = CanonicalizeJson(rawPayload);
            string[] normalizedSoa = NormalizeDistinctSorted(request.ScheduleOfActivities);
            string[] normalizedRules = NormalizeDistinctSorted(request.EditCheckRuleIds);
            string fingerprint = ComputeDeterministicFingerprint(
                request.StudyKey,
                version,
                canonicalJson,
                compiledFormHash: null,
                normalizedSoa,
                normalizedRules);

            var plainChecksums = new BlueprintArtifactChecksums(
                CanonicalUsdmSha256: ComputeSha256Hex(canonicalJson),
                OpenRosaSha256: null,
                DdfIrSha256: null,
                OdmXmlSha256: null);

            return new BlueprintCompilationOutput(
                canonicalJson,
                normalizedSoa,
                normalizedRules,
                fingerprint,
                CompiledForm: null,
                ImportNotes: [],
                Checksums: plainChecksums,
                StagedConcepts: [],
                StagedTerminology: []);
        }

        if (designImporter is null)
        {
            throw new InvalidOperationException(
                "IProtocolDesignImporter is required to compile USDM v4 JSON or ODM v1.3.2 XML protocol payloads.");
        }

        if (format == ProtocolImportFormat.UsdmJson)
        {
            // Validate JSON syntax early so malformed JSON returns BLUEPRINT.INVALID_USDM_JSON.
            _ = CanonicalizeJson(rawPayload);
        }

        byte[] payloadBytes = Encoding.UTF8.GetBytes(rawPayload);
        TenantId kernelTenant = TenantId.FromGuid(request.TenantKey.Value);
        var stagedConcepts = new Dictionary<Guid, BlueprintStagedConceptDescriptor>();
        var terminologySession = new BlueprintTerminologyResolutionSession(kernelTenant, conceptRegistry, compileDate);

        ProtocolDesignImportResult importResult = await designImporter.ImportAsync(
            new ProtocolDesignImportRequest(
                RawBytes: payloadBytes,
                FileName: request.FileName,
                Format: format,
                FallbackTitle: $"Study {request.StudyKey.Value:D} {version}"),
            resolveConcept: (candidate, ct) => ResolveConceptAsync(kernelTenant, candidate, conceptRegistry, stagedConcepts, ct),
            cancellationToken: cancellationToken,
            resolveTerminology: terminologySession.ResolveAsync)
            .ConfigureAwait(false);

        string[] formattedNotes = FormatNotes(importResult.Notes);

        if (importResult.PayloadTooLarge)
        {
            throw new BlueprintCompilationException(
                "BLUEPRINT.PAYLOAD_TOO_LARGE",
                importResult.Problems.FirstOrDefault() ?? "Uploaded protocol payload exceeds the 10 MB synchronous import limit.",
                importResult.Problems,
                formattedNotes,
                StatusCodes.Status413PayloadTooLarge);
        }

        if (!importResult.IsSuccess || importResult.Design is null || terminologySession.HasErrors)
        {
            string formatErrorCode = format == ProtocolImportFormat.OdmXml
                ? "BLUEPRINT.INVALID_ODM_XML"
                : "BLUEPRINT.INVALID_USDM_DESIGN";
            string errorCode = formatErrorCode;
            int statusCode = StatusCodes.Status400BadRequest;
            if (terminologySession.HasConflicts)
            {
                errorCode = "BLUEPRINT.TERMINOLOGY_CONFLICT";
                statusCode = StatusCodes.Status409Conflict;
            }
            else if (terminologySession.HasUnavailableRegistry)
            {
                errorCode = "BLUEPRINT.TERMINOLOGY_UNAVAILABLE";
                statusCode = StatusCodes.Status503ServiceUnavailable;
            }
            else if (terminologySession.HasInvalidTerminology)
            {
                errorCode = "BLUEPRINT.TERMINOLOGY_INVALID";
                statusCode = StatusCodes.Status422UnprocessableEntity;
            }
            else if (terminologySession.HasUnregisteredStandardTerminology)
            {
                errorCode = "BLUEPRINT.TERMINOLOGY_UNREGISTERED";
                statusCode = StatusCodes.Status422UnprocessableEntity;
            }
            IReadOnlyList<string> problems = importResult.Problems.Count > 0
                ? importResult.Problems
                : terminologySession.AllErrorMessages;
            string detail = problems.Count > 0
                ? string.Join("; ", problems)
                : "Protocol design import failed validation.";
            throw new BlueprintCompilationException(
                errorCode,
                detail,
                problems,
                formattedNotes,
                statusCode);
        }

        CompiledProtocolForm? compiledForm = null;
        if (formCompiler is not null)
        {
            IReadOnlyList<ProtocolFormCodelist> codelists = await terminologySession
                .GetFormCodelistsAsync(importResult.Design, cancellationToken)
                .ConfigureAwait(false);
            try
            {
                compiledForm = formCompiler.Compile(
                    importResult.Design,
                    request.StudyKey.Value.ToString("D"),
                    version,
                    codelists);
            }
            catch (Exception ex) when (string.Equals(ex.GetType().Name, "AccessibilityValidationException", StringComparison.Ordinal))
            {
                throw new BlueprintCompilationException(
                    "BLUEPRINT.ACCESSIBILITY_VALIDATION_FAILED",
                    ex.Message,
                    [ex.Message],
                    formattedNotes,
                    StatusCodes.Status400BadRequest,
                    ex);
            }
        }

        string canonicalDesignJson = CanonicalizeJson(ProtocolDesignDocument.Write(importResult.Design));
        IEnumerable<string> derivedSoa = importResult.Design.PlannedActivities.Select(static a => a.Id);
        string[] mergedSoa = NormalizeDistinctSorted([.. (request.ScheduleOfActivities ?? []), .. derivedSoa]);

        IEnumerable<string> derivedRules = ExtractImportedRuleIds(importResult.RulePack);
        string[] mergedRules = NormalizeDistinctSorted([.. (request.EditCheckRuleIds ?? []), .. derivedRules]);

        string buildFingerprint = ComputeDeterministicFingerprint(
            request.StudyKey,
            version,
            canonicalDesignJson,
            compiledForm?.FormHash,
            mergedSoa,
            mergedRules);

        var checksums = new BlueprintArtifactChecksums(
            CanonicalUsdmSha256: ComputeSha256Hex(canonicalDesignJson),
            OpenRosaSha256: ComputeOptionalSha256Hex(compiledForm?.OpenRosaXml),
            DdfIrSha256: ComputeOptionalSha256Hex(compiledForm?.DdfIrJson),
            OdmXmlSha256: ComputeOptionalSha256Hex(compiledForm?.OdmXml));

        BlueprintStagedConceptDescriptor[] orderedStaged = [.. stagedConcepts.Values.OrderBy(static c => c.ConceptId)];
        IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> orderedTerminology = terminologySession.GetOrderedStagedVersions();

        return new BlueprintCompilationOutput(
            canonicalDesignJson,
            mergedSoa,
            mergedRules,
            buildFingerprint,
            compiledForm,
            FormatNotes([.. importResult.Notes, .. compiledForm?.Notes ?? []]),
            checksums,
            orderedStaged,
            orderedTerminology);
    }

    private static string[] FormatNotes(IReadOnlyList<ProtocolImportNote> notes) =>
        [.. notes
            .Select(static n => $"{n.Source}: {n.Message}")
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static n => n, StringComparer.Ordinal)];

    private static ProtocolImportFormat ResolveFormat(string? payloadFormat, string? fileName, string trimmedPayload)
    {
        if (!string.IsNullOrWhiteSpace(payloadFormat))
        {
            string normalized = payloadFormat.Trim().ToLowerInvariant();
            if (normalized is "odm" or "odm-xml" or "odmxml" or "xml")
            {
                return ProtocolImportFormat.OdmXml;
            }

            if (normalized is "usdm" or "usdm-json" or "usdmjson" or "json")
            {
                return ProtocolImportFormat.UsdmJson;
            }
        }

        if (trimmedPayload.StartsWith('<')
            || (!string.IsNullOrWhiteSpace(fileName) && fileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            return ProtocolImportFormat.OdmXml;
        }

        return ProtocolImportFormat.UsdmJson;
    }

    private static bool IsStructuredUsdmPayload(string trimmedPayload, string? explicitFormat)
    {
        if (!string.IsNullOrWhiteSpace(explicitFormat)
            && explicitFormat.Trim().Equals("usdm", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!trimmedPayload.StartsWith('{'))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(trimmedPayload);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (root.TryGetProperty("usdmVersion", out _))
            {
                return true;
            }

            if (root.TryGetProperty("study", out JsonElement study) && study.ValueKind == JsonValueKind.Object)
            {
                return study.TryGetProperty("versions", out _)
                    || study.TryGetProperty("instanceType", out _);
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async ValueTask<ProtocolConceptResolution> ResolveConceptAsync(
        TenantId tenant,
        ProtocolConceptCandidate candidate,
        IConceptRegistry? conceptRegistry,
        Dictionary<Guid, BlueprintStagedConceptDescriptor> stagedConcepts,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(candidate.BiomedicalConceptCode) && conceptRegistry is not null)
        {
            string code = candidate.BiomedicalConceptCode.Trim();
            var found = await conceptRegistry
                .FindBiomedicalConceptAsync(tenant, code, cancellationToken)
                .ConfigureAwait(false);
            if (found is not null && found.Status != ConceptStatus.Deprecated)
            {
                return new ProtocolConceptResolution(found.Concept, UsedFallbackSponsorConcept: false);
            }
        }

        Guid derivedGuid = DeriveDeterministicGuid(
            tenant.Value,
            "blueprint-concept",
            !string.IsNullOrWhiteSpace(candidate.BiomedicalConceptCode)
                ? candidate.BiomedicalConceptCode.Trim()
                : candidate.StableKey);
        var conceptRef = new ConceptRef(ConceptId.FromGuid(derivedGuid), 1);
        bool usedFallback = !string.IsNullOrWhiteSpace(candidate.BiomedicalConceptCode);

        string preferredLabel = string.IsNullOrWhiteSpace(candidate.PreferredLabel)
            ? candidate.StableKey.Trim()
            : candidate.PreferredLabel.Trim();
        if (preferredLabel.Length > 500)
        {
            preferredLabel = preferredLabel[..500];
        }

        string definition = string.IsNullOrWhiteSpace(candidate.Definition)
            ? preferredLabel
            : candidate.Definition.Trim();

        lock (stagedConcepts)
        {
            stagedConcepts.TryAdd(
                derivedGuid,
                new BlueprintStagedConceptDescriptor(
                    ConceptId: derivedGuid,
                    Origin: ConceptOrigin.Sponsor.ToString(),
                    ExternalCode: null,
                    Kind: candidate.Kind.ToString(),
                    PreferredLabel: preferredLabel,
                    Definition: definition));
        }

        return new ProtocolConceptResolution(conceptRef, UsedFallbackSponsorConcept: usedFallback);
    }

    private static IEnumerable<string> ExtractImportedRuleIds(ImportedRulePack? rulePack)
    {
        if (rulePack is null || rulePack.Content.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        if (!rulePack.Content.TryGetProperty("rules", out JsonElement rules) || rules.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var ids = new List<string>();
        foreach (JsonElement rule in rules.EnumerateArray())
        {
            if (rule.ValueKind == JsonValueKind.Object
                && rule.TryGetProperty("id", out JsonElement idProp)
                && idProp.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(idProp.GetString()))
            {
                ids.Add(idProp.GetString()!.Trim());
            }
        }

        return ids;
    }

    internal static string[] NormalizeDistinctSorted(IReadOnlyList<string>? values)
    {
        if (values is null || values.Count == 0)
        {
            return [];
        }

        return [.. values
            .Where(static v => !string.IsNullOrWhiteSpace(v))
            .Select(static v => v.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static v => v, StringComparer.Ordinal)];
    }

    internal static string CanonicalizeJson(string rawJson)
    {
        using JsonDocument document = JsonDocument.Parse(rawJson);
        using var buffer = new System.IO.MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonicalElement(writer, document.RootElement);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteCanonicalElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in element.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonicalElement(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    WriteCanonicalElement(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static string ComputeDeterministicFingerprint(
        ClinicalStudyId studyKey,
        string protocolVersion,
        string canonicalPayload,
        string? compiledFormHash,
        string[] normalizedSoa,
        string[] normalizedRules)
    {
        string raw = string.IsNullOrWhiteSpace(compiledFormHash)
            ? string.Join(
                '|',
                studyKey.Value.ToString("D"),
                protocolVersion,
                canonicalPayload,
                string.Join(',', normalizedSoa),
                string.Join(',', normalizedRules))
            : string.Join(
                '|',
                studyKey.Value.ToString("D"),
                protocolVersion,
                canonicalPayload,
                compiledFormHash,
                string.Join(',', normalizedSoa),
                string.Join(',', normalizedRules));
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(hash);
    }

    internal static string ComputeSha256Hex(string content)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexStringLower(hash);
    }

    private static string? ComputeOptionalSha256Hex(string? content) =>
        string.IsNullOrEmpty(content) ? null : ComputeSha256Hex(content);

    private static Guid DeriveDeterministicGuid(Guid tenantId, string scope, string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{tenantId:D}|{scope}|{key}"));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }
}
