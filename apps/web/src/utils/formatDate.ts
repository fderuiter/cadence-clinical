import {
  formatClinicalInstant,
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
  return formatClinicalInstant(dateStr, {
    ...options,
    fallback: options?.fallback ?? "N/A",
  });
}
