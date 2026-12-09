import {
  getBaseUrl,
  requestGatewayResponse,
  requestGatewayStream,
  unwrapResponse,
} from "./client";
import { openApiClient } from "./legacyClient";

export interface AuditLogParams {
  user_id?: string;
  action?: string;
  document_id?: string;
  record_id?: string;
  entity_type?: string;
  start_time?: string;
  start_date?: string;
  end_time?: string;
  end_date?: string;
  limit?: number;
  offset?: number;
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

/**
 * Service module for the Auditor/Inspection operations.
 * Interfaces with eTMF audit logs, PostgreSQL Merkle ledger integrity,
 * and Assure archival PDF/A-2b inspection binders.
 */
export const auditorService = {
  /**
   * Retrieves eTMF audit log events.
   * Supports filtering and paging.
   */
  getAuditLogs(
    params: AuditLogParams = {},
    options: Record<string, unknown> = {}
  ) {
    return unwrapResponse(
      openApiClient.GET("/api/v1/etmf/audit-logs", {
        params: {
          query: {
            user_id: params.user_id,
            action: params.action,
            document_id: params.document_id,
            record_id: params.record_id,
            entity_type: params.entity_type,
            start_time: params.start_time || params.start_date,
            end_time: params.end_time || params.end_date,
            limit: params.limit,
            offset: params.offset,
          },
        },
        ...options,
      })
    );
  },

  /**
   * Retrieves the PostgreSQL-backed execution ledger integrity verification.
   */
  async getExecutionIntegrity(
    options: Record<string, unknown> = {}
  ): Promise<ExecutionIntegrityResult> {
    const data = await unwrapResponse(
      openApiClient.GET("/api/v1/core/audit/integrity", {
        ...options,
      })
    );
    return (data || {
      verified: false,
      status: "uninitialized_empty",
      message: "Verification status unavailable.",
    }) as unknown as ExecutionIntegrityResult;
  },

  /**
   * Lists persisted archival PDF/A-2b inspection binders from Assure.
   */
  async listInspectionBinders(
    studyKey?: string,
    page = 1,
    pageSize = 25
  ): Promise<InspectionBinderListPage> {
    const query = new URLSearchParams();
    if (studyKey) query.set("study_key", studyKey);
    query.set("page", String(page));
    query.set("page_size", String(pageSize));
    const response = await requestGatewayResponse(
      `/api/v1/assure/inspection-binders?${query.toString()}`
    );
    return (await response.json()) as InspectionBinderListPage;
  },

  /**
   * Assembles and persists a new 21 CFR Part 11 signed PDF/A-2b inspection binder.
   */
  async assembleInspectionBinder(
    input: AssembleInspectionBinderInput
  ): Promise<InspectionBinderSummary> {
    const response = await requestGatewayResponse(
      "/api/v1/assure/inspection-binder",
      {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "X-Sig-Token": input.sig_token,
        },
        body: JSON.stringify({
          study_key: input.study_key,
          study_code: input.study_code,
          signer_display_name: input.signer_display_name,
          reason_for_change: input.reason_for_change,
        }),
      }
    );
    return (await response.json()) as InspectionBinderSummary;
  },

  /**
   * Executes live 1-byte tamper verification for a persisted inspection binder.
   */
  async verifyInspectionBinder(
    binderId: string
  ): Promise<InspectionBinderVerificationResult> {
    const response = await requestGatewayResponse(
      `/api/v1/assure/inspection-binders/${encodeURIComponent(binderId)}/verify`
    );
    return (await response.json()) as InspectionBinderVerificationResult;
  },

  /**
   * Downloads the archival PDF/A-2b binary for a persisted inspection binder.
   */
  async downloadInspectionBinder(binderId: string, binderCode?: string) {
    return requestGatewayStream(
      `/api/v1/assure/inspection-binders/${encodeURIComponent(binderId)}/download`,
      `${binderCode || binderId}.pdf`
    );
  },

  /**
   * Generates watermarked content path or options.
   */
  getWatermarkedDownloadUrl(documentId: string): string {
    const baseUrl = getBaseUrl();
    return `${baseUrl}/api/v1/etmf/documents/${documentId}/watermark`;
  },

  /**
   * Initiates ZIP regulatory binder download for a clinical study.
   */
  getBinderExportUrl(studyId: string, includeHistory = false): string {
    const baseUrl = getBaseUrl();
    return `${baseUrl}/api/v1/etmf/studies/${studyId}/binder?include_history=${includeHistory}`;
  },

  /**
   * Fetches authenticated watermarked text preview for an eTMF document.
   */
  async fetchWatermarkedPreviewText(documentId: string): Promise<string> {
    const response = await requestGatewayResponse(
      `/api/v1/etmf/documents/${encodeURIComponent(documentId)}/watermark`
    );
    return response.text();
  },

  /**
   * Downloads authenticated watermarked binary content for an eTMF document.
   */
  async downloadWatermarkedDocument(
    documentId: string,
    fallbackFilename = "watermarked_document.bin"
  ) {
    return requestGatewayStream(
      `/api/v1/etmf/documents/${encodeURIComponent(documentId)}/watermark`,
      fallbackFilename
    );
  },

  /**
   * Downloads the regulatory study binder ZIP archive via authenticated stream transport.
   */
  async downloadStudyBinder(
    studyId: string,
    includeHistory = false,
    fallbackFilename?: string
  ) {
    const encodedStudyId = encodeURIComponent(studyId);
    return requestGatewayStream(
      `/api/v1/etmf/studies/${encodedStudyId}/binder?include_history=${includeHistory}`,
      fallbackFilename || `study_${studyId}_binder.zip`
    );
  },
};
