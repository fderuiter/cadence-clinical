using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Cadence.Core.Domain.Tmf;

/// <summary>
/// Canonical DIA TMF Reference Model artifact descriptor shared by Cadence Atlas and eTMF.
/// </summary>
public sealed record DiaTmfArtifactDefinition(
    int Zone,
    string ZoneName,
    string Section,
    string SectionName,
    string ArtifactCode,
    string ArtifactName,
    string ScopeLevel);

/// <summary>
/// Single-source-of-truth DIA TMF Reference Model (v3.3.1) taxonomy catalog and validator
/// shared across <c>apps/etmf</c> and <c>products/atlas</c> per
/// <c>ADR-STANDARDS-20261209-atlas-tmf-classification-and-edl-completeness-semantics</c>.
/// </summary>
public static partial class DiaTmfTaxonomy
{
    public const string DefaultEdition = "v3.3.1";
    public const string InvalidTaxonomyErrorCode = "ATLAS.INVALID_TMF_TAXONOMY";

    private static readonly IReadOnlyList<DiaTmfArtifactDefinition> Catalog =
    [
        new(1, "Trial Management", "01.01", "Trial Design", "01.01.01", "Clinical Trial Protocol", "Study"),
        new(1, "Trial Management", "01.01", "Trial Design", "01.01.02", "Clinical Trial Protocol Amendment", "Study"),
        new(1, "Trial Management", "01.01", "Trial Design", "01.01.03", "Clinical Trial Protocol Signoff", "Study"),
        new(1, "Trial Management", "01.02", "Trial Management Plan", "01.02.01", "Trial Management Plan", "Study"),
        new(1, "Trial Management", "01.03", "Trial Team", "01.03.01", "Trial Team Details", "Study"),
        new(2, "Central Trial Documents", "02.01", "Product Information", "02.01.01", "Investigator's Brochure", "Study"),
        new(2, "Central Trial Documents", "02.01", "Product Information", "02.01.02", "Protocol Synopsis", "Study"),
        new(2, "Central Trial Documents", "02.02", "Clinical Trial Master File", "02.02.01", "TMF Plan", "Study"),
        new(3, "Regulatory", "03.01", "Regulatory Submissions", "03.01.01", "Clinical Trial Application", "Study"),
        new(3, "Regulatory", "03.02", "Regulatory Approvals", "03.02.01", "Regulatory Authority Approval", "Study"),
        new(4, "IRB/IEC & other Approvals", "04.01", "IRB/IEC Submissions", "04.01.01", "IRB/IEC Submission Package", "Site"),
        new(4, "IRB/IEC & other Approvals", "04.02", "IRB/IEC Approvals", "04.02.01", "IRB/IEC Approval Notification", "Site"),
        new(4, "IRB/IEC & other Approvals", "04.02", "IRB/IEC Approvals", "04.02.02", "IRB/IEC Composition Roster", "Site"),
        new(5, "Site Management", "05.01", "Site Selection", "05.01.01", "Site Feasibility Assessment", "Site"),
        new(5, "Site Management", "05.02", "Investigator Qualification", "05.02.01", "FDA Form 1572", "Site"),
        new(5, "Site Management", "05.02", "Investigator Qualification", "05.02.02", "Financial Disclosure", "Site"),
        new(5, "Site Management", "05.02", "Investigator Qualification", "05.02.03", "Investigator CV", "Site"),
        new(5, "Site Management", "05.02", "Investigator Qualification", "05.02.04", "Delegation of Authority Log", "Site"),
        new(5, "Site Management", "05.02", "Investigator Qualification", "05.02.05", "Informed Consent Form", "Site"),
        new(5, "Site Management", "05.02", "Investigator Qualification", "05.02.06", "Medical License", "Site"),
        new(5, "Site Management", "05.02", "Investigator Qualification", "05.02.07", "GCP Training Certificate", "Site"),
        new(5, "Site Management", "05.03", "Site Initiation", "05.03.01", "Site Initiation Visit Report", "Site"),
        new(5, "Site Management", "05.04", "Site Monitoring", "05.04.01", "Site Monitoring Plan", "Site"),
        new(5, "Site Management", "05.04", "Site Monitoring", "05.04.02", "Monitoring Visit Report", "Site"),
        new(5, "Site Management", "05.04", "Site Monitoring", "05.04.03", "Site Close-Out Visit Report", "Site"),
        new(6, "IP and Trial Supplies", "06.01", "IP Documentation", "06.01.01", "IP Release Certificate", "Study"),
        new(6, "IP and Trial Supplies", "06.02", "Site IP Accountability", "06.02.01", "IP Shipment and Receipt Log", "Site"),
        new(7, "Safety Reporting", "07.01", "Safety Notifications", "07.01.01", "Serious Adverse Event Report", "Site"),
        new(7, "Safety Reporting", "07.02", "Safety Summaries", "07.02.01", "Development Safety Update Report (DSUR)", "Study"),
        new(8, "Centralized & Local Testing", "08.01", "Lab Documentation", "08.01.01", "Central Laboratory Certificate", "Site"),
        new(8, "Centralized & Local Testing", "08.01", "Lab Documentation", "08.01.02", "Laboratory Normal Reference Ranges", "Site"),
        new(9, "Third Parties", "09.01", "Vendor Management", "09.01.01", "Vendor Qualification Record", "Study"),
        new(10, "Data Management", "10.01", "Data Management Plan", "10.01.01", "Data Management Plan", "Study"),
        new(10, "Data Management", "10.02", "Database Lock", "10.02.01", "Database Lock Approval", "Study"),
        new(11, "Statistics", "11.01", "Statistical Analysis", "11.01.01", "Statistical Analysis Plan", "Study"),
        new(11, "Statistics", "11.02", "Statistical Outputs", "11.02.01", "Final Statistical Report", "Study"),
    ];

    private static readonly Dictionary<string, DiaTmfArtifactDefinition> ByCode = Catalog
        .ToDictionary(static d => d.ArtifactCode, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, DiaTmfArtifactDefinition> ByName = Catalog
        .ToDictionary(static d => d.ArtifactName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns the full canonical DIA TMF Reference Model catalog.</summary>
    public static IReadOnlyList<DiaTmfArtifactDefinition> GetStandardCatalog() => Catalog;

    /// <summary>Attempts to resolve a canonical DIA TMF artifact by its <c>XX.XX.XX</c> code.</summary>
    public static bool TryResolveByCode(string? artifactCode, out DiaTmfArtifactDefinition? definition)
    {
        if (string.IsNullOrWhiteSpace(artifactCode))
        {
            definition = null;
            return false;
        }

        return ByCode.TryGetValue(artifactCode.Trim(), out definition);
    }

    /// <summary>Attempts to resolve a canonical DIA TMF artifact by its exact artifact name.</summary>
    public static bool TryResolveByName(string? artifactName, out DiaTmfArtifactDefinition? definition)
    {
        if (string.IsNullOrWhiteSpace(artifactName))
        {
            definition = null;
            return false;
        }

        return ByName.TryGetValue(artifactName.Trim(), out definition);
    }

    /// <summary>
    /// Validates a DIA TMF artifact code (<c>XX.XX.XX</c>) against the canonical Reference Model catalog.
    /// </summary>
    public static Result<DiaTmfArtifactDefinition> ValidateArtifactCode(string? artifactCode)
    {
        if (string.IsNullOrWhiteSpace(artifactCode))
        {
            return DomainError.Validation(
                InvalidTaxonomyErrorCode,
                "DIA TMF artifact code is required (expected format XX.XX.XX, e.g. 05.02.01).");
        }

        string trimmed = artifactCode.Trim();
        if (!ArtifactCodeRegex().IsMatch(trimmed))
        {
            return DomainError.Validation(
                InvalidTaxonomyErrorCode,
                $"Invalid DIA TMF artifact code '{trimmed}'. Expected canonical XX.XX.XX format (zones 01–11).");
        }

        if (!ByCode.TryGetValue(trimmed, out DiaTmfArtifactDefinition? definition))
        {
            return DomainError.Validation(
                InvalidTaxonomyErrorCode,
                $"Unknown DIA TMF artifact code '{trimmed}' in Reference Model {DefaultEdition}.");
        }

        return Result<DiaTmfArtifactDefinition>.Success(definition);
    }

    /// <summary>
    /// Validates a full DIA TMF classification tuple (<paramref name="zone"/>, <paramref name="section"/>,
    /// <paramref name="artifactCode"/>) ensuring zone, section, and artifact code agree with the canonical catalog.
    /// </summary>
    public static Result<DiaTmfArtifactDefinition> ValidateClassification(
        int zone,
        string? section,
        string? artifactCode)
    {
        Result<DiaTmfArtifactDefinition> codeResult = ValidateArtifactCode(artifactCode);
        if (codeResult.IsFailure)
        {
            return codeResult;
        }

        DiaTmfArtifactDefinition canonical = codeResult.Value!;
        if (zone != canonical.Zone)
        {
            return DomainError.Validation(
                InvalidTaxonomyErrorCode,
                $"DIA TMF zone {zone} does not match canonical zone {canonical.Zone} for artifact code '{canonical.ArtifactCode}'.");
        }

        if (!string.IsNullOrWhiteSpace(section)
            && !string.Equals(section.Trim(), canonical.Section, StringComparison.OrdinalIgnoreCase))
        {
            return DomainError.Validation(
                InvalidTaxonomyErrorCode,
                $"DIA TMF section '{section.Trim()}' does not match canonical section '{canonical.Section}' for artifact code '{canonical.ArtifactCode}'.");
        }

        return Result<DiaTmfArtifactDefinition>.Success(canonical);
    }

    [GeneratedRegex(@"^(0[1-9]|1[0-1])\.\d{2}\.\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex ArtifactCodeRegex();
}
