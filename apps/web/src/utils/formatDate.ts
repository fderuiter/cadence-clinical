import {
  formatClinicalInstant,
  formatPartialIsoDate,
  isPartialIsoDate,
  type FormatClinicalInstantOptions,
} from "ui/clinical";

/**
 * Formats an ISO-8601 instant or partial clinical date (`YYYY`, `YYYY-MM`,
 * `YYYY-MM-DD`) via the shared `packages/ui` temporal contract:
 * - Partial/date-only strings are parsed lexically without `new Date()` UTC-midnight
 *   coercion, preserving exact declared precision across all browser timezones.
 * - Full instants always include an explicit IANA timezone label.
 */
export function formatDate(
  dateStr?: string | null,
  options?: FormatClinicalInstantOptions
): string {
  const fallback = options?.fallback ?? "N/A";
  if (!dateStr) return fallback;
  const trimmed = dateStr.trim();
  if (!trimmed) return fallback;
  if (isPartialIsoDate(trimmed)) {
    return formatPartialIsoDate(trimmed, {
      locale: options?.locale,
      fallback,
    });
  }
  return formatClinicalInstant(trimmed, {
    ...options,
    fallback,
  });
}
