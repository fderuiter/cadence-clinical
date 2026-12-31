import type { DoaPropagationReceipt } from "../useAtlasQueries";

export interface MappedMonitoringVisitRow {
  id: string;
  study_id: string;
  site_id: string;
  cra_id: string;
  visit_type: string;
  scheduled_date: string;
  actual_date: string | null;
  status: string;
  findings: Array<{
    text: string;
    severity: string;
    resolution_status: string;
  }>;
  reported_by?: string | null;
  signature_receipt_id?: string | null;
}

export interface PendingAtlasMonitoringReport {
  visitId: string;
  visitType: string;
  siteDisplayCode: string;
  findings: Array<{ severity: string; text: string }>;
  reasonForChange: string;
  expectedVersionIndex?: number | null;
}

export function normalizeAtlasMonitoringStatus(
  rawStatus: string | null | undefined
): string {
  const normalized = (rawStatus ?? "").trim().toUpperCase();
  if (normalized === "SCHEDULED") return "SCHEDULED";
  if (normalized === "REPORTED" || normalized === "COMPLETED") {
    return "COMPLETED";
  }
  if (normalized === "SIGNED_OFF" || normalized === "SIGNEDOFF") {
    return "SIGNED_OFF";
  }
  return normalized || "SCHEDULED";
}

export interface PendingAtlasDoaAction {
  operation: "grant" | "revoke";
  assigneeActorId: string;
  capability: string;
  scopeKey: string | null;
  reasonForChange: string;
}

export interface MappedDelegationRow {
  record_id: string;
  site_id: string;
  staff_user_id: string;
  task_codes: string[];
  start_date: string;
  end_date: string | null;
  is_active: boolean;
  signed_off: boolean;
  reason_for_change: string;
  created_by: string;
  version_index: number;
}

export function mapAtlasReceiptsToDoaRows(
  siteDisplayCode: string,
  receipts: DoaPropagationReceipt[]
): MappedDelegationRow[] {
  return receipts.map((receipt) => {
    const revoked = receipt.status?.trim().toUpperCase() === "REVOKED";
    return {
      record_id: receipt.assignment_record_id,
      site_id: siteDisplayCode,
      staff_user_id: receipt.assignee_actor_id,
      task_codes: [receipt.capability],
      start_date: receipt.recorded_at_utc,
      end_date: revoked ? receipt.recorded_at_utc : null,
      is_active: !revoked,
      signed_off: true,
      reason_for_change: revoked
        ? "Revoked in Cadence Atlas"
        : "Propagated in Cadence Atlas",
      created_by: "atlas-doa",
      version_index: 1,
    };
  });
}

export const MONITORING_VISIT_COLUMNS = [
  {
    key: "site_id",
    label: "Site",
    rowHeader: true,
    sticky: "left",
    cardRole: "identifier",
    mono: true,
    sortable: true,
  },
  { key: "visit_type", label: "Type", cardRole: "title", sortable: true },
  { key: "cra_id", label: "Monitor" },
  { key: "scheduled_date", label: "Scheduled", sortable: true },
  { key: "status", label: "Status", cardRole: "status", sortable: true },
  { key: "findings", label: "Findings" },
  { key: "actions", label: "Actions", sticky: "right", cardRole: "actions" },
];

export function formatCompiledLetterDetail(item: {
  letterId: string;
  etmfDocumentId?: string | null;
}): string {
  const parts = [`Letter ID: ${item.letterId}`];
  if (item.etmfDocumentId) parts.push(`eTMF Document: ${item.etmfDocumentId}`);
  return parts.join(" · ");
}

export interface StructuredFindingDraft {
  text: string;
  severity: string;
  resolution_status: string;
}

export function buildVisitReportHandoffTargets(visitId: string): string[] {
  return [
    `[data-testid="btn-signoff-visit-${visitId}"]`,
    `[data-testid="btn-compile-letter-${visitId}"]`,
    `[id="btn-visit-letters-${visitId}"]`,
    "#ctms-monitoring-title",
  ];
}

export function downloadBlobFile(filename: string, blob: Blob) {
  const blobUrl = window.URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = blobUrl;
  link.download = filename;
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
  window.URL.revokeObjectURL(blobUrl);
}
