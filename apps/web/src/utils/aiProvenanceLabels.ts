import { formatClinicalEnum } from "./clinicalLabels";

export interface ProvenanceAttribute {
  label: string;
  value: string;
}

function formatProvenanceValue(key: string, raw: unknown): string | null {
  if (raw === null || raw === undefined || raw === "") return null;
  if (typeof raw === "boolean") return raw ? "Yes" : "No";
  if (typeof raw === "number") {
    if (
      /confidence|score|probability/i.test(key) &&
      raw >= 0 &&
      raw <= 1 &&
      !Number.isInteger(raw)
    ) {
      return `${Math.round(raw * 100)}%`;
    }
    return String(raw);
  }
  if (typeof raw === "string") {
    const trimmed = raw.trim();
    if (!trimmed) return null;
    if (/^[A-Z][A-Z0-9_]+$/.test(trimmed)) {
      return formatClinicalEnum(trimmed);
    }
    return trimmed;
  }
  if (Array.isArray(raw)) {
    const parts = raw
      .map((entry) => formatProvenanceValue(key, entry))
      .filter((entry): entry is string => Boolean(entry));
    return parts.length > 0 ? parts.join(", ") : null;
  }
  return null;
}

/**
 * Extracts structured human-readable provenance attributes from an AI classification
 * or generation manifest object so raw JSON stays tucked inside a secondary disclosure.
 */
export function extractAiProvenanceAttributes(
  manifest: unknown
): ProvenanceAttribute[] {
  if (!manifest || typeof manifest !== "object" || Array.isArray(manifest)) {
    return [];
  }

  const rows: ProvenanceAttribute[] = [];
  for (const [key, value] of Object.entries(
    manifest as Record<string, unknown>
  )) {
    const formatted = formatProvenanceValue(key, value);
    if (formatted) {
      rows.push({
        label: formatClinicalEnum(key),
        value: formatted,
      });
      continue;
    }

    if (value && typeof value === "object" && !Array.isArray(value)) {
      for (const [nestedKey, nestedVal] of Object.entries(
        value as Record<string, unknown>
      )) {
        const nestedFormatted = formatProvenanceValue(nestedKey, nestedVal);
        if (nestedFormatted) {
          rows.push({
            label: `${formatClinicalEnum(key)} · ${formatClinicalEnum(nestedKey)}`,
            value: nestedFormatted,
          });
        }
      }
    }
  }

  return rows;
}
