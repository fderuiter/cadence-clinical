import type { components as KernelComponents } from "./generated/kernel";

export type KernelAuditEvidenceEntry =
  KernelComponents["schemas"]["Kernel_KernelAuditEvidenceEntryResponse"];

export type KernelAuditCheckpointSummary =
  KernelComponents["schemas"]["Kernel_KernelAuditCheckpointResponse"];

export type KernelAuditEvidencePage =
  KernelComponents["schemas"]["Kernel_KernelAuditEvidencePageResponse"];

export interface AuditLogParams {
  scope?: string;
  actor?: string;
  user_id?: string;
  delegated_client?: string;
  action?: string;
  outcome?: string;
  document_id?: string;
  record_id?: string;
  entity_type?: string;
  from?: string;
  to?: string;
  start_time?: string;
  start_date?: string;
  end_time?: string;
  end_date?: string;
  after_sequence?: number;
  limit?: number;
  offset?: number;
}

export interface SchemaAuditVerificationResult {
  schema_name: string;
  verified: boolean;
  status: "verified" | "uninitialized_empty" | "tampered" | string;
  verified_count: number;
  schema_merkle_root_sha256: string;
  failure_reason?: string | null;
}

export interface ExecutionIntegrityResult {
  verified: boolean;
  status?: "verified" | "uninitialized_empty" | "tampered" | string;
  message?: string;
  verified_count?: number;
  latest_seal_sequence?: number;
  merkle_root_sha256?: string;
  verified_at_utc?: string;
  broken_at_sequence?: number | null;
  failure_reason?: string | null;
  kernel_entries_verified?: number;
  assure_entries_verified?: number;
  schema_results?: SchemaAuditVerificationResult[] | null;
}

export interface CoreSignatureReceipt {
  signature_id: string;
  signer_id: string;
  signer_display_name: string;
  intent: string;
  target_entity: string;
  target_entity_key: string;
  target_revision: number;
  record_digest: string;
  reason_for_change: string;
  key_id: string;
  signature_hash: string;
  signed_at_utc: string;
  verified: boolean;
}

export interface CoreSignatureReceiptsPage {
  items: CoreSignatureReceipt[];
  total_count: number;
  limit: number;
}

export interface CoreSignatureReceiptQueryParams {
  target_entity?: string;
  target_entity_key?: string;
  signer_id?: string;
  from?: string;
  to?: string;
  limit?: number;
}

export interface CoreSignatureReceiptVerification {
  signature_id: string;
  verified: boolean;
  status: "verified" | "tampered" | string;
  signer_id: string;
  signer_display_name: string;
  intent: string;
  target_entity: string;
  target_entity_key: string;
  target_revision: number;
  record_digest: string;
  signature_hash: string;
  key_id: string;
  signed_at_utc: string;
  verified_at_utc: string;
  failure_reason?: string | null;
}

export interface AttributedAuditEntry {
  id: string;
  sequence: number;
  recorded_at_utc: string;
  occurred_valid_utc: string | null;
  actor_id: string;
  delegated_client_id: string | null;
  action: string;
  outcome: string;
  aggregate_type: string | null;
  aggregate_id: string | null;
  aggregate_version: number | null;
  changes_raw: string;
  changes_summary: string;
  old_value: unknown;
  new_value: unknown;
  reason_for_change: string;
  predecessor_hash: string;
  entry_hash: string;
  hash_version: string;
  checkpoint_sequence: number | null;
  signature_receipt: CoreSignatureReceipt | null;
}

export interface InspectionBinderSummary {
  binder_id: string;
  binder_code: string;
  tenant_id: string;
  study_key: string;
  study_code: string;
  format: string;
  ctq_factor_count: number;
  capa_count: number;
  open_capa_count: number;
  is_study_locked: boolean;
  merkle_chain_valid: boolean;
  verified_audit_entries: number;
  latest_kernel_seal_sequence: number;
  merkle_root_sha256: string;
  binder_digest_sha256: string;
  signer_display_name: string;
  signature_receipt_id: string;
  signature_hash: string;
  assembled_at_utc: string;
}

export interface InspectionBinderListPage {
  items: InspectionBinderSummary[];
  total_count: number;
  page: number;
  page_size: number;
}

export interface InspectionBinderVerificationResult {
  verified: boolean;
  binder_id: string;
  binder_code: string;
  pdf_sha256_valid: boolean;
  signature_receipt_valid: boolean;
  merkle_proofs_valid: boolean;
  kernel_seal_anchor_valid: boolean;
  csa_manifest_valid: boolean;
  expected_pdf_sha256: string;
  actual_pdf_sha256: string;
  latest_kernel_seal_sequence: number;
  signer_display_name: string;
  verified_at_utc: string;
  failure_reason?: string | null;
}

export interface AssembleInspectionBinderInput {
  study_key: string;
  study_code: string;
  signer_display_name: string;
  reason_for_change: string;
  sig_token: string;
}
