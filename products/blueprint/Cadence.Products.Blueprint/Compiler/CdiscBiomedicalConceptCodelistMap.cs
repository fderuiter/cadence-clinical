using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// A pinned CDISC-sourced mapping from a Biomedical Concept property to its authoritative SDTM variable and CDISC CT
/// codelist code.
/// </summary>
/// <param name="SdtmVariable">Qualified SDTM variable identifier (for example <c>DM.SEX</c>).</param>
/// <param name="CodelistCode">Authoritative CDISC CT codelist NCI code (for example <c>C66731</c>).</param>
/// <param name="CodelistName">CDISC CT codelist display name.</param>
/// <param name="SourceReference">Pinned CDISC standard source version backing this mapping.</param>
internal sealed record PinnedCdiscCodelistMapping(
    string SdtmVariable,
    string CodelistCode,
    string CodelistName,
    string SourceReference);

/// <summary>
/// Pinned, fail-closed mapping from CDISC Biomedical Concept properties to SDTM variables and CDISC CT codelist codes,
/// sourced from CDISC SDTMIG v3.4 (<c>packages/kernel/src/Cadence.Standards/Seed/sdtmig-3-4.json</c>) and CDASHIG v2.3
/// (<c>docs/CDISC/Library/Data_Collection/CDASHIG_v2.3.json</c>).
/// </summary>
internal static class CdiscBiomedicalConceptCodelistMap
{
    internal const string CdiscSourceReference = "CDISC SDTMIG v3.4 / CDASHIG v2.3";

    private static readonly PinnedCdiscCodelistMapping DmSex =
        new("DM.SEX", "C66731", "Sex", CdiscSourceReference);

    private static readonly PinnedCdiscCodelistMapping DmRace =
        new("DM.RACE", "C74457", "Race", CdiscSourceReference);

    private static readonly PinnedCdiscCodelistMapping DmEthnic =
        new("DM.ETHNIC", "C66790", "Ethnicity", CdiscSourceReference);

    private static readonly PinnedCdiscCodelistMapping VsPos =
        new("VS.VSPOS", "C71148", "Position", CdiscSourceReference);

    private static readonly PinnedCdiscCodelistMapping VsLoc =
        new("VS.VSLOC", "C74456", "Anatomical Location", CdiscSourceReference);

    private static readonly PinnedCdiscCodelistMapping VsLat =
        new("VS.VSLAT", "C99073", "Laterality", CdiscSourceReference);

    private static readonly PinnedCdiscCodelistMapping AeSev =
        new("AE.AESEV", "C66769", "Severity/Intensity Scale for Adverse Events", CdiscSourceReference);

    private static readonly PinnedCdiscCodelistMapping AeSer =
        new("AE.AESER", "C66742", "No Yes Response", CdiscSourceReference);

    private static readonly PinnedCdiscCodelistMapping AeOut =
        new("AE.AEOUT", "C66768", "Outcome of Event", CdiscSourceReference);

    private static readonly PinnedCdiscCodelistMapping AeAcn =
        new("AE.AEACN", "C66767", "Action Taken with Study Treatment", CdiscSourceReference);

    internal static readonly FrozenDictionary<string, PinnedCdiscCodelistMapping> ByConceptCode =
        new Dictionary<string, PinnedCdiscCodelistMapping>(StringComparer.Ordinal)
        {
            ["C28421"] = DmSex,      // CDISC Glossary CT 2024-09-27 ("sex") & USDM 4.0 BC C28421 (DM.SEX)
            ["C17049"] = DmRace,     // CDISC Glossary CT 2024-09-27 ("race") & USDM 4.0 BC C17049 (DM.RACE)
            ["C16564"] = DmEthnic,   // CDISC Glossary CT 2024-09-27 ("ethnicity" / Ethnic Group)
            ["C62164"] = VsPos,      // USDM 4.0 BC property code (Body Position, VS.VSPOS)
            ["C171002"] = VsPos,     // CDISC SDTM v2.1 --POS Variable C-Code (Position of Subject During Observation)
            ["C13717"] = VsLoc,      // USDM 4.0 BC property code (Anatomic Site, VS.VSLOC)
            ["C25185"] = VsLat,      // USDM 4.0 BC property code (Laterality, VS.VSLAT)
            ["C25676"] = AeSev,      // CDISC SDTM v2.1 --SEV Variable C-Code (Severity/Intensity)
            ["C82578"] = AeSer,      // CDISC SDTM v2.1 --SER Variable C-Code (Serious Event)
            ["C171001"] = AeOut,     // CDISC SDTM v2.1 --OUT Variable C-Code (Outcome of Event)
            ["C49499"] = AeAcn,      // CDISC SDTM v2.1 --ACN Variable C-Code (Action Taken w/ Study Trtmnt or Product)
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, PinnedCdiscCodelistMapping> BySdtmVariableName =
        new Dictionary<string, PinnedCdiscCodelistMapping>(StringComparer.OrdinalIgnoreCase)
        {
            ["SEX"] = DmSex,
            ["DM.SEX"] = DmSex,
            ["RACE"] = DmRace,
            ["DM.RACE"] = DmRace,
            ["ETHNIC"] = DmEthnic,
            ["DM.ETHNIC"] = DmEthnic,
            ["VSPOS"] = VsPos,
            ["VS.VSPOS"] = VsPos,
            ["VSLOC"] = VsLoc,
            ["VS.VSLOC"] = VsLoc,
            ["VSLAT"] = VsLat,
            ["VS.VSLAT"] = VsLat,
            ["AESEV"] = AeSev,
            ["AE.AESEV"] = AeSev,
            ["AESER"] = AeSer,
            ["AE.AESER"] = AeSer,
            ["AEOUT"] = AeOut,
            ["AE.AEOUT"] = AeOut,
            ["AEACN"] = AeAcn,
            ["AE.AEACN"] = AeAcn,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves a pinned CDISC CT codelist mapping for a Biomedical Concept property.
    /// Fails closed (returns <c>false</c>) whenever an explicit property concept code is unmapped or neither the
    /// property code nor variable name has a pinned CDISC mapping.
    /// </summary>
    internal static bool TryResolve(
        string? biomedicalConceptCode,
        string? propertyCode,
        string? propertyName,
        [NotNullWhen(true)] out PinnedCdiscCodelistMapping? mapping)
    {
        if (!string.IsNullOrWhiteSpace(propertyCode))
        {
            return ByConceptCode.TryGetValue(propertyCode.Trim(), out mapping);
        }

        if (!string.IsNullOrWhiteSpace(propertyName)
            && BySdtmVariableName.TryGetValue(propertyName.Trim(), out PinnedCdiscCodelistMapping? byName))
        {
            // When both a property variable name and a parent BC concept code are supplied, reject contradictory pairs.
            if (!string.IsNullOrWhiteSpace(biomedicalConceptCode)
                && ByConceptCode.TryGetValue(biomedicalConceptCode.Trim(), out PinnedCdiscCodelistMapping? byBc)
                && !string.Equals(byName.CodelistCode, byBc.CodelistCode, StringComparison.Ordinal))
            {
                mapping = null;
                return false;
            }

            mapping = byName;
            return true;
        }

        if (!string.IsNullOrWhiteSpace(biomedicalConceptCode)
            && ByConceptCode.TryGetValue(biomedicalConceptCode.Trim(), out mapping))
        {
            return true;
        }

        mapping = null;
        return false;
    }

    internal static string FormatImportNote(
        string? propertyName,
        string? propertyCode,
        string? biomedicalConceptCode,
        PinnedCdiscCodelistMapping mapping)
    {
        string propertyDescriptor;
        if (!string.IsNullOrWhiteSpace(propertyName) && !string.IsNullOrWhiteSpace(propertyCode))
        {
            propertyDescriptor = $"'{propertyName.Trim()}' ({propertyCode.Trim()})";
        }
        else if (!string.IsNullOrWhiteSpace(propertyName))
        {
            propertyDescriptor = $"'{propertyName.Trim()}'";
        }
        else if (!string.IsNullOrWhiteSpace(propertyCode))
        {
            propertyDescriptor = propertyCode.Trim();
        }
        else
        {
            propertyDescriptor = biomedicalConceptCode?.Trim() ?? "(unspecified)";
        }

        return $"Resolved CDISC CT codelist '{mapping.CodelistCode}' ({mapping.CodelistName}) for BC property {propertyDescriptor} via pinned mapping {mapping.SdtmVariable} -> {mapping.CodelistCode} ({mapping.SourceReference}).";
    }
}
