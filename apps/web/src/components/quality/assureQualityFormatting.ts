import {
  formatPartialIsoDate,
  isPartialIsoDate,
  resolveDisplayTimeZone,
} from "ui/clinical";

const UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function isUuidLike(value: string | null | undefined): boolean {
  return typeof value === "string" && UUID_PATTERN.test(value.trim());
}

export function formatUtcTimestamp(iso: string | null | undefined): string {
  if (!iso) return "—";
  const trimmed = iso.trim();
  if (!trimmed) return "—";
  if (isPartialIsoDate(trimmed)) {
    return formatPartialIsoDate(trimmed, { fallback: "—" });
  }
  const parsed = new Date(trimmed);
  if (Number.isNaN(parsed.getTime())) return "—";
  const yyyy = parsed.getUTCFullYear();
  const mm = String(parsed.getUTCMonth() + 1).padStart(2, "0");
  const dd = String(parsed.getUTCDate()).padStart(2, "0");
  const hh = String(parsed.getUTCHours()).padStart(2, "0");
  const min = String(parsed.getUTCMinutes()).padStart(2, "0");
  return `${yyyy}-${mm}-${dd} ${hh}:${min} UTC`;
}

export function getLocalTimezoneLabel(): string {
  return resolveDisplayTimeZone();
}

export function riskBadgeClass(riskLevel: string | null | undefined): string {
  const normalized = (riskLevel || "").trim().toLowerCase();
  if (normalized === "high" || normalized === "critical") {
    return "assure-badge assure-badge-error";
  }
  if (normalized === "medium" || normalized === "major") {
    return "assure-badge assure-badge-warning";
  }
  return "assure-badge assure-badge-success";
}

export function severityBadgeClass(
  severity: string | null | undefined
): string {
  const normalized = (severity || "").trim().toLowerCase();
  if (normalized === "critical") return "assure-badge assure-badge-error";
  if (normalized === "major") return "assure-badge assure-badge-warning";
  return "assure-badge assure-badge-neutral";
}

export function capaStatusBadgeClass(
  status: string | null | undefined
): string {
  const normalized = (status || "").trim().toLowerCase();
  if (normalized === "closed") return "assure-badge assure-badge-success";
  return "assure-badge assure-badge-warning";
}

export const CTQ_TABLE_COLUMNS = [
  { key: "factor_code", label: "Factor Code", sortable: true },
  { key: "title", label: "Critical to Quality Factor", sortable: true },
  { key: "risk_level", label: "Risk Level", sortable: true },
  { key: "tolerance_limit", label: "Tolerance Limit", sortable: false },
  { key: "registered_at_utc", label: "Registered (UTC)", sortable: true },
];

export const CAPA_TABLE_COLUMNS = [
  { key: "capa_code", label: "CAPA Code", sortable: true },
  { key: "summary", label: "Summary", sortable: true },
  { key: "severity", label: "Severity", sortable: true },
  { key: "status", label: "Status", sortable: true },
  { key: "opened_at_utc", label: "Opened (UTC)", sortable: true },
  { key: "actions", label: "Action", sortable: false },
];
