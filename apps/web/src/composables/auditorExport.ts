import {
  auditorService,
  type AttributedAuditEntry,
  type AuditLogParams,
} from "../api/auditor";
import { correlateAuditEntriesWithReceipts } from "./auditorCorrelation";

export { correlateAuditEntriesWithReceipts } from "./auditorCorrelation";

export interface AuditorStudyOption {
  key: string;
  code: string;
  title: string;
}

export const AUDITOR_STUDY_OPTIONS: ReadonlyArray<AuditorStudyOption> = [
  {
    key: "01944c8a-0000-7000-8000-000000000041",
    code: "ONC-2026-041",
    title: "Phase III Solid Tumor",
  },
  {
    key: "01944c8a-0000-7000-8000-000000000012",
    code: "CARD-2026-012",
    title: "Phase II Heart Failure",
  },
];

export async function fetchAttributedAuditExportEntries(
  params: AuditLogParams
): Promise<AttributedAuditEntry[]> {
  const [evidencePage, receiptsPage] = await Promise.all([
    auditorService.getKernelAuditEvidence({ ...params, limit: 200 }),
    auditorService
      .listSignatureReceipts({
        signer_id: params.actor || undefined,
        from: params.from || undefined,
        to: params.to || undefined,
        limit: 200,
      })
      .catch(() => ({ items: [], total_count: 0, limit: 200 })),
  ]);
  return correlateAuditEntriesWithReceipts(
    evidencePage.entries ?? [],
    receiptsPage.items ?? [],
    evidencePage.latest_checkpoint?.entry_count ?? null
  );
}

export const ATTRIBUTED_AUDIT_EXPORT_HEADERS = [
  "sequence",
  "recorded_at_utc",
  "occurred_valid_utc",
  "display_timezone",
  "actor_id",
  "delegated_client_id",
  "action",
  "outcome",
  "aggregate_type",
  "aggregate_id",
  "aggregate_version",
  "changes_before_after",
  "reason_for_change",
  "predecessor_hash",
  "entry_hash",
  "checkpoint_sequence",
  "signature_id",
  "signer_display_name",
  "intent",
  "target_revision",
  "record_digest",
  "signature_hash",
  "signed_at_utc",
] as const;

type ExportRecord = Record<
  (typeof ATTRIBUTED_AUDIT_EXPORT_HEADERS)[number],
  string | number | null
>;

function mapReceiptExportFields(
  receipt: AttributedAuditEntry["signature_receipt"]
) {
  if (!receipt) {
    return {
      signature_id: null,
      signer_display_name: null,
      intent: null,
      target_revision: null,
      record_digest: null,
      signature_hash: null,
      signed_at_utc: null,
    };
  }
  return {
    signature_id: receipt.signature_id,
    signer_display_name: receipt.signer_display_name,
    intent: receipt.intent,
    target_revision: receipt.target_revision,
    record_digest: receipt.record_digest,
    signature_hash: receipt.signature_hash,
    signed_at_utc: receipt.signed_at_utc,
  };
}

export function buildAttributedAuditExportRecords(
  entries: ReadonlyArray<AttributedAuditEntry>,
  displayTimezone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC"
): ExportRecord[] {
  return entries.map((e) => ({
    sequence: e.sequence,
    recorded_at_utc: e.recorded_at_utc,
    occurred_valid_utc: e.occurred_valid_utc,
    display_timezone: displayTimezone,
    actor_id: e.actor_id,
    delegated_client_id: e.delegated_client_id,
    action: e.action,
    outcome: e.outcome,
    aggregate_type: e.aggregate_type,
    aggregate_id: e.aggregate_id,
    aggregate_version: e.aggregate_version,
    changes_before_after: e.changes_raw || e.changes_summary,
    reason_for_change: e.reason_for_change,
    predecessor_hash: e.predecessor_hash,
    entry_hash: e.entry_hash,
    checkpoint_sequence: e.checkpoint_sequence,
    ...mapReceiptExportFields(e.signature_receipt),
  }));
}

export function serializeAttributedAuditExport(
  entries: ReadonlyArray<AttributedAuditEntry>,
  format: "CSV" | "JSON",
  displayTimezone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC"
): string {
  const records = buildAttributedAuditExportRecords(entries, displayTimezone);
  if (format === "JSON") {
    return JSON.stringify(
      {
        exported_at_utc: new Date().toISOString(),
        display_timezone: displayTimezone,
        record_count: records.length,
        entries: records,
      },
      null,
      2
    );
  }
  const h = ATTRIBUTED_AUDIT_EXPORT_HEADERS;
  return [
    h.join(","),
    ...records.map((rec) =>
      h.map((k) => `"${String(rec[k] ?? "").replace(/"/g, '""')}"`).join(",")
    ),
  ].join("\n");
}

export function downloadAttributedAuditExport(
  entries: ReadonlyArray<AttributedAuditEntry>,
  format: "CSV" | "JSON",
  displayTimezone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC"
): void {
  const content = serializeAttributedAuditExport(
    entries,
    format,
    displayTimezone
  );
  const blob = new Blob([content], {
    type: format === "JSON" ? "application/json" : "text/csv;charset=utf-8",
  });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = `audit_trail_export.${format.toLowerCase()}`;
  document.body.appendChild(a);
  a.click();
  document.body.removeChild(a);
  URL.revokeObjectURL(url);
}
