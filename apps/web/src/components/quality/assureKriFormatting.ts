import type { KriSignalEvaluationSummary } from "../../composables/useAssureKriQueries";

export function toNumeric(value: number | string | null | undefined): number {
  if (typeof value === "number") return Number.isFinite(value) ? value : 0;
  if (typeof value === "string") {
    const parsed = Number(value);
    return Number.isFinite(parsed) ? parsed : 0;
  }
  return 0;
}

export function formatRatePercent(
  value: number | string | null | undefined
): string {
  const num = toNumeric(value);
  const pct = Math.abs(num) <= 1 ? num * 100 : num;
  return `${pct.toFixed(2)}%`;
}

export function formatScore(value: number | string | null | undefined): string {
  return toNumeric(value).toFixed(2);
}

export function formatSignedDelta(
  value: number | string | null | undefined
): string {
  if (value === null || value === undefined || value === "") return "—";
  const num = toNumeric(value);
  const sign = num > 0 ? "+" : "";
  return `${sign}${num.toFixed(2)}`;
}

export function formatSignalSummary(
  row: Pick<
    KriSignalEvaluationSummary,
    "severe_group_count" | "warning_group_count"
  >
): string {
  const severe = toNumeric(row.severe_group_count);
  const warning = toNumeric(row.warning_group_count);
  const parts: string[] = [];
  if (severe > 0) parts.push(`${severe} Severe`);
  if (warning > 0) parts.push(`${warning} Warning`);
  return parts.length > 0 ? parts.join(", ") : "Within Tolerance";
}

export function signalToneClass(
  row: Pick<
    KriSignalEvaluationSummary,
    "severe_group_count" | "warning_group_count"
  >
): string {
  if (toNumeric(row.severe_group_count) > 0) return "assure-signal-severe";
  if (toNumeric(row.warning_group_count) > 0) return "assure-signal-warning";
  return "assure-signal-normal";
}

export function groupRiskClass(
  classification: string | null | undefined
): string {
  const normalized = (classification || "").trim().toLowerCase();
  if (normalized.includes("severe") || normalized.includes("high")) {
    return "assure-signal-severe";
  }
  if (normalized.includes("warn") || normalized.includes("medium")) {
    return "assure-signal-warning";
  }
  return "assure-signal-normal";
}

export const KRI_EVALUATION_COLUMNS = [
  { key: "policy_label", label: "Policy", sortable: true },
  { key: "snapshot_label", label: "Snapshot", sortable: true },
  {
    key: "study_mean_rate",
    label: "Study Mean Rate",
    align: "right" as const,
    sortable: true,
  },
  {
    key: "composite_risk_score",
    label: "Composite Score",
    align: "right" as const,
    sortable: true,
  },
  {
    key: "delta_from_prior_composite_score",
    label: "Delta",
    align: "right" as const,
    sortable: false,
  },
  { key: "signals", label: "Signals", sortable: false },
  {
    key: "evaluated_at_utc",
    label: "Evaluated (UTC)",
    align: "right" as const,
    sortable: true,
  },
];

export const KRI_POLICY_COLUMNS = [
  { key: "policy_code", label: "Policy Code", sortable: true },
  { key: "grouping_level", label: "Grouping Level", sortable: true },
  {
    key: "warning_threshold",
    label: "Warning Threshold",
    align: "right" as const,
    sortable: true,
  },
  {
    key: "severe_threshold",
    label: "Severe Threshold",
    align: "right" as const,
    sortable: true,
  },
  {
    key: "mapping_summary",
    label: "Mapped Measures",
    align: "right" as const,
    sortable: false,
  },
];

export const KRI_GROUP_COLUMNS = [
  { key: "group_code", label: "Site Group", sortable: true },
  {
    key: "rate",
    label: "Rate",
    align: "right" as const,
    sortable: true,
  },
  {
    key: "risk_classification",
    label: "Classification",
    align: "right" as const,
    sortable: true,
  },
];

export const DISPOSITION_TABLE_COLUMNS = [
  { key: "use_revision", label: "Use Revision", sortable: true },
  { key: "risk_level", label: "Risk Level", sortable: true },
  { key: "disposition_status", label: "Disposition", sortable: true },
  {
    key: "open_blocking_capa_count",
    label: "Blocking CAPAs",
    align: "right" as const,
    sortable: true,
  },
  {
    key: "unresolved_severe_kri_count",
    label: "Severe KRIs",
    align: "right" as const,
    sortable: true,
  },
  { key: "approver_display_name", label: "Approver", sortable: true },
  {
    key: "decided_at_utc",
    label: "Decided (UTC)",
    align: "right" as const,
    sortable: true,
  },
];
