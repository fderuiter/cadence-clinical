using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Trust;
using Cadence.Templating;

namespace Cadence.Ddf;

/// <summary>
/// Compiles a kernel <see cref="ProtocolDesign"/>'s <see cref="CollectionSpec"/> definitions into immutable
/// OpenRosa XForms XML, serialized <see cref="DDFStudyIR"/> JSON, and CDISC ODM v1.3.2 XML snapshots.
/// </summary>
/// <remarks>
/// One package holds the whole design. Each specification with items is a form of its own in it: a labelled group in
/// the XForm and a <c>FormDef</c> with its <c>ItemGroupDef</c> in the ODM. Required flags, choices, repeats, dates and
/// whole numbers are carried. What cannot be carried is reported in <see cref="CompiledProtocolForm.Notes"/>.
/// </remarks>
public sealed partial class ProtocolFormCompiler : IProtocolFormCompiler
{
    private const string OdmTemplateKey = "odm";
    private const string OpenRosaTemplateKey = "openrosa";

    private static readonly TemplateCatalog Templates = new(
        typeof(ProtocolFormCompiler).Assembly,
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [OdmTemplateKey] = "protocol_odm_template.xml.liquid",
            [OpenRosaTemplateKey] = "protocol_openrosa_template.xml.liquid",
        });

    private static readonly JsonSerializerOptions IrJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly ITemplateRenderer _templateRenderer;
    private readonly IAccessibilityValidator _accessibilityValidator;

    /// <summary>Initializes a new instance of <see cref="ProtocolFormCompiler"/>.</summary>
    public ProtocolFormCompiler(
        ITemplateRenderer? templateRenderer = null,
        IAccessibilityValidator? accessibilityValidator = null)
    {
        _templateRenderer = templateRenderer ?? FluidTemplateRenderer.Instance;
        _accessibilityValidator = accessibilityValidator ?? XFormsAccessibilityValidator.Instance;
    }

    /// <inheritdoc />
    public CompiledProtocolForm? Compile(
        ProtocolDesign design,
        string studyIdentifier,
        string versionTag,
        IReadOnlyList<ProtocolFormCodelist>? codelists = null)
    {
        ArgumentNullException.ThrowIfNull(design);

        if (design.CollectionSpecs.Count == 0)
        {
            return null;
        }

        var resolvedStudyId = FirstNonBlank(studyIdentifier, "STUDY-001")!;
        var resolvedVersion = FirstNonBlank(versionTag, "1")!;
        var resolvedTitle = FirstNonBlank(design.Title, "Protocol Design")!;

        var seenItemIds = new HashSet<string>(StringComparer.Ordinal);
        var usedElementNames = new HashSet<string>(StringComparer.Ordinal);
        var usedFormNames = new HashSet<string>(StringComparer.Ordinal);
        var usedItemOids = new HashSet<string>(StringComparer.Ordinal);
        var usedFormOids = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<DDFItemIR>();
        var forms = new List<DDFFormIR>();
        var notes = new List<ProtocolImportNote>();
        var choices = new FormCodelistBuilder(codelists ?? [], notes);

        foreach (var spec in design.CollectionSpecs)
        {
            var formItems = new List<DDFItemIR>();
            foreach (var item in spec.Items)
            {
                if (!seenItemIds.Add(item.Id))
                {
                    continue;
                }

                var oid = $"IT.{AllocateUniqueName(SanitizeOid(item.Id), usedItemOids)}";
                var baseElement = DdfIdentifier.Sanitize(item.Id) ?? $"item_{items.Count + 1}";
                var elementName = AllocateUniqueName(baseElement, usedElementNames);
                var codelist = item.Terminology is { } binding ? choices.For(item.Id, binding) : null;
                var label = FirstNonBlank(
                    item.Prompt,
                    !string.IsNullOrWhiteSpace(spec.Name) ? $"{spec.Name} - {item.Id}" : null,
                    item.Id)!;
                var hint = item.Unit is not null ? $"Unit: {item.Unit}" : null;

                var itemIr = new DDFItemIR(
                    Id: oid,
                    Name: elementName,
                    Type: MapItemType(item),
                    Localizations:
                    [
                        new ItemLocalization(
                            Language: "en",
                            Label: label,
                            Description: FirstNonBlank(spec.Name),
                            Hint: hint),
                    ],
                    Required: item.Required,
                    CodelistId: codelist?.Id,
                    Codelist: codelist);
                items.Add(itemIr);
                formItems.Add(itemIr);
            }

            var formTitle = FirstNonBlank(spec.Name, spec.Id)!;
            if (formItems.Count == 0)
            {
                notes.Add(new ProtocolImportNote(spec.Id, $"form '{formTitle}' has no items, so it is not in the compiled forms."));
                continue;
            }

            var formOid = AllocateUniqueName(SanitizeOid(spec.Id), usedFormOids);
            forms.Add(new DDFFormIR(
                Id: $"FORM.{formOid}",
                GroupId: $"IG.{formOid}",
                Name: AllocateUniqueName(DdfIdentifier.Sanitize(spec.Id) ?? $"form_{forms.Count + 1}", usedFormNames),
                Title: formTitle,
                Repeating: spec.Repeating,
                ItemIds: [.. formItems.Select(static i => i.Id)],
                Items: formItems));
        }

        if (items.Count == 0)
        {
            return null;
        }

        var studyIr = new DDFStudyIR(
            StudyId: resolvedStudyId,
            Name: resolvedTitle,
            Items: items,
            Version: resolvedVersion,
            Metadata: new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["schema_version"] = design.SchemaVersion,
                ["form_count"] = forms.Count,
                ["item_count"] = items.Count,
            },
            Forms: forms,
            Codelists: choices.Codelists.Count > 0 ? choices.Codelists : null,
            Notes: notes.Count > 0 ? [.. notes.Select(static n => new DDFNoteIR(n.Source, n.Message))] : null);

        var odmXml = _templateRenderer.Render(Templates, OdmTemplateKey, studyIr);
        var openRosaXml = _templateRenderer.Render(Templates, OpenRosaTemplateKey, studyIr);
        var formHash = ComputeSha256Hash(openRosaXml);

        var report = _accessibilityValidator.Validate(openRosaXml) with { FormHash = formHash };
        if (!AccessibilityStatus.Passes(report))
        {
            throw new AccessibilityValidationException(report);
        }

        var ddfIrJson = JsonSerializer.Serialize(studyIr, IrJsonOptions);
        return new CompiledProtocolForm(
            FormId: resolvedStudyId,
            FormHash: formHash,
            OpenRosaXml: openRosaXml,
            DdfIrJson: ddfIrJson,
            OdmXml: odmXml,
            Notes: notes);
    }

    private static string MapItemType(CollectionItem item) => item.ExpectedKind switch
    {
        ObservationValueKind.Quantity => item.Format is ItemValueFormat.WholeNumber ? "integer" : "decimal",
        ObservationValueKind.Boolean => "boolean",
        ObservationValueKind.DateTime => item.Format is ItemValueFormat.Date ? "date" : "dateTime",
        _ => "string",
    };

    internal static string AllocateUniqueName(string baseName, HashSet<string> usedNames)
    {
        if (usedNames.Add(baseName))
        {
            return baseName;
        }

        int suffix = 2;
        while (true)
        {
            var candidate = $"{baseName}_{suffix}";
            if (usedNames.Add(candidate))
            {
                return candidate;
            }

            suffix++;
        }
    }

    internal static string SanitizeOid(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "UNKNOWN";
        }

        var cleaned = InvalidOidCharsRegex().Replace(raw.Trim(), "_").Trim('_');
        return cleaned.Length == 0 ? "UNKNOWN" : cleaned;
    }

    private static string ComputeSha256Hash(string rawData) => ContentHash.OfCanonical(rawData);

    private static string? FirstNonBlank(params string?[] candidates) =>
        candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim();

    [GeneratedRegex("[^A-Za-z0-9._-]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex InvalidOidCharsRegex();
}
