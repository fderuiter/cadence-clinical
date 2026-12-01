import { sha256 } from "ui";

/**
 * Step-up token bindings for batch e-signatures (ADR-2515). A batch route accepts only a token whose `batch_id` is
 * the lower-case hex SHA-256 of exactly the targets it signs, computed the same way as the service.
 */

/** The action and semantic action a CTMS Delegation of Authority sign-off token is bound to. */
export const CTMS_DOA_SIGN_OFF_ACTION = "/api/v1/ctms/doa/sign-off";
export const CTMS_DOA_SIGN_OFF_SEMANTIC_ACTION = "ctms.doa.sign_off";

/** Builds the step-up action path and semantic action for a CTMS site DoA PDF export. */
export function ctmsDoaExportPdfAction(siteId: string): string {
  return `/api/v1/ctms/doa/sites/${encodeURIComponent(siteId)}/export-pdf`;
}
export const CTMS_DOA_EXPORT_PDF_SEMANTIC_ACTION = "ctms.doa.export_pdf";

/** Builds the step-up action path and semantic action for single-site startup greenlight certification. */
export function ctmsGreenlightCertifyAction(siteId: string): string {
  return `/api/v1/ctms/startup/sites/${encodeURIComponent(siteId)}/greenlight/certify`;
}
export const CTMS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION =
  "ctms.greenlight.certify";

/** The action and semantic action a CTMS country-level batch greenlight certification token is bound to. */
export const CTMS_GREENLIGHT_BATCH_CERTIFY_ACTION =
  "/api/v1/ctms/startup/matrix/batch-certify";
export const CTMS_GREENLIGHT_BATCH_CERTIFY_SEMANTIC_ACTION =
  "ctms.greenlight.batch_certify";

/** Builds the step-up action path and semantic action for supervisory sign-off on a monitoring visit. */
export function ctmsMonitoringVisitSignOffAction(visitId: string): string {
  return `/api/v1/ctms/monitoring-visits/${encodeURIComponent(visitId)}/sign-off`;
}
export const CTMS_MONITORING_VISIT_SIGN_OFF_SEMANTIC_ACTION =
  "ctms.monitoring_visit.sign_off";

/** The action and semantic action a finalized CTMS monitoring visit letter compilation token is bound to. */
export const CTMS_LETTER_COMPILE_ACTION = "/api/v1/ctms/letters/compile";
export const CTMS_LETTER_COMPILE_SEMANTIC_ACTION = "ctms.letter.compile";

/** Builds the step-up action path and semantic action for personal protocol training attestation. */
export function trainingAssignmentCompleteAction(assignmentId: string): string {
  return `/api/v1/training/assignments/${encodeURIComponent(assignmentId)}/complete`;
}
export const TRAINING_ASSIGNMENT_COMPLETE_SEMANTIC_ACTION =
  "training.assignment.complete";

/** Legacy batch binding helper retained for backward-compatible signature contract tests. */
export const DELEGATION_SIGN_OFF_ACTION = CTMS_DOA_SIGN_OFF_ACTION;
export const DELEGATION_SIGN_OFF_SEMANTIC_ACTION =
  CTMS_DOA_SIGN_OFF_SEMANTIC_ACTION;

/** Ordinal (UTF-16 code unit) order, the same as the service's `StringComparer.Ordinal`. */
function ordinalSort(values: string[]): string[] {
  return [...values].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
}

/** `sha256(sortedIds joined with ",")` for the delegation-log sign-off. */
export function delegationBatchBindingId(
  delegationIds: string[]
): Promise<string> {
  return sha256(
    ordinalSort(delegationIds.map((id) => String(id).trim())).join(",")
  );
}
