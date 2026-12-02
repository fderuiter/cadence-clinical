import { formatClinicalEnum } from "./clinicalEnumLabels";

export interface ProvenanceAttribute {
  label: string;
  value: string;
}

function isProbabilityMetric(key: string, value: number): boolean {
  return (
    /confidence|score|probability/i.test(key) &&
    value >= 0 &&
    value <= 1 &&
    !Number.isInteger(value)
  );
}

function formatNumberProvenance(key: string, value: number): string {
  return isProbabilityMetric(key, value)
    ? `${Math.round(value * 100)}%`
    : String(value);
}

function formatStringProvenance(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed) return null;
  return /^[A-Z][A-Z0-9_]+$/.test(trimmed)
    ? formatClinicalEnum(trimmed)
    : trimmed;
}

function formatArrayProvenance(key: string, values: unknown[]): string | null {
  const parts = values
    .map((entry) => formatProvenanceValue(key, entry))
    .filter((entry): entry is string => Boolean(entry));
  return parts.length > 0 ? parts.join(", ") : null;
}

function formatProvenanceValue(key: string, raw: unknown): string | null {
  if (raw === null || raw === undefined || raw === "") return null;
  if (typeof raw === "boolean") return raw ? "Yes" : "No";
  if (typeof raw === "number") return formatNumberProvenance(key, raw);
  if (typeof raw === "string") return formatStringProvenance(raw);
  if (Array.isArray(raw)) return formatArrayProvenance(key, raw);
  return null;
}

function isPlainRecord(value: unknown): value is Record<string, unknown> {
  return Boolean(value) && typeof value === "object" && !Array.isArray(value);
}

function appendNestedProvenanceRows(
  rows: ProvenanceAttribute[],
  parentKey: string,
  nested: Record<string, unknown>
): void {
  const parentLabel = formatClinicalEnum(parentKey);
  for (const [nestedKey, nestedVal] of Object.entries(nested)) {
    const nestedFormatted = formatProvenanceValue(nestedKey, nestedVal);
    if (nestedFormatted) {
      rows.push({
        label: `${parentLabel} · ${formatClinicalEnum(nestedKey)}`,
        value: nestedFormatted,
      });
    }
  }
}

/**
 * Extracts structured human-readable provenance attributes from an AI classification
 * or generation manifest object so raw JSON stays tucked inside a secondary disclosure.
 */
export function extractAiProvenanceAttributes(
  manifest: unknown
): ProvenanceAttribute[] {
  if (!isPlainRecord(manifest)) return [];

  const rows: ProvenanceAttribute[] = [];
  for (const [key, value] of Object.entries(manifest)) {
    const formatted = formatProvenanceValue(key, value);
    if (formatted) {
      rows.push({ label: formatClinicalEnum(key), value: formatted });
    } else if (isPlainRecord(value)) {
      appendNestedProvenanceRows(rows, key, value);
    }
  }

  return rows;
}
