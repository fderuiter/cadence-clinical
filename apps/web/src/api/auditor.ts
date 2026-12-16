import {
  createOpenApiClient,
  getBaseUrl,
  requestGatewayResponse,
  requestGatewayStream,
  unwrapResponse,
} from "./client";
import type { paths as PlatformPaths } from "./generated/platform";
import { kernelClient } from "./kernel/shared";
import type {
  AssembleInspectionBinderInput,
  AuditLogParams,
  CoreSignatureReceiptQueryParams,
  CoreSignatureReceiptsPage,
  CoreSignatureReceiptVerification,
  ExecutionIntegrityResult,
  InspectionBinderListPage,
  InspectionBinderSummary,
  InspectionBinderVerificationResult,
  KernelAuditCheckpointSummary,
  KernelAuditEvidenceEntry,
  KernelAuditEvidencePage,
} from "./auditorTypes";

export type * from "./auditorTypes";

const platformClient = createOpenApiClient<PlatformPaths>();

function normalizeDateBound(
  value: string | undefined,
  endOfDay = false
): string | undefined {
  if (!value || !value.trim()) return undefined;
  const trimmed = value.trim();
  if (/^\d{4}-\d{2}-\d{2}$/.test(trimmed)) {
    return endOfDay ? `${trimmed}T23:59:59Z` : `${trimmed}T00:00:00Z`;
  }
  return trimmed;
}

function filterAuditEntries(
  entries: KernelAuditEvidenceEntry[],
  params: AuditLogParams
): KernelAuditEvidenceEntry[] {
  const targetAction = params.action?.trim().toUpperCase();
  const targetEntity = params.entity_type?.trim().toLowerCase();
  const targetId = (params.document_id || params.record_id || "")
    .trim()
    .toLowerCase();

  return entries.filter((entry) => {
    if (targetAction && (entry.action || "").toUpperCase() !== targetAction) {
      return false;
    }
    if (
      targetEntity &&
      (entry.aggregate_type || "").toLowerCase() !== targetEntity
    ) {
      return false;
    }
    if (
      targetId &&
      !(entry.aggregate_id || "").toLowerCase().includes(targetId)
    ) {
      return false;
    }
    return true;
  });
}

function buildKernelAuditQuery(params: AuditLogParams) {
  const boundedLimit = Math.min(Math.max(1, Number(params.limit) || 50), 200);
  return {
    scope: params.scope || undefined,
    actor: params.actor || params.user_id || undefined,
    delegated_client: params.delegated_client || undefined,
    outcome: params.outcome || undefined,
    from: normalizeDateBound(
      params.from || params.start_time || params.start_date,
      false
    ),
    to: normalizeDateBound(
      params.to || params.end_time || params.end_date,
      true
    ),
    after_sequence: params.after_sequence,
    limit: boundedLimit,
  };
}

/**
 * Service module for the Auditor/Inspection operations.
 * Interfaces with live Kernel audit evidence, Core signature receipts,
 * PostgreSQL per-schema Merkle ledger integrity, and Assure PDF/A-2b binders.
 */
export const auditorService = {
  async getKernelAuditEvidence(
    params: AuditLogParams = {},
    options: Record<string, unknown> = {}
  ): Promise<KernelAuditEvidencePage> {
    const data = await unwrapResponse(
      kernelClient.GET("/api/v1/kernel/evidence/audit", {
        params: { query: buildKernelAuditQuery(params) },
        ...options,
      })
    );
    return (
      data || {
        entries: [],
        next_sequence: null,
        latest_checkpoint: null,
      }
    );
  },

  async getAuditLogs(
    params: AuditLogParams = {},
    options: Record<string, unknown> = {}
  ): Promise<{
    items: KernelAuditEvidenceEntry[];
    entries?: KernelAuditEvidenceEntry[];
    total_count: number;
    limit?: number;
    offset?: number;
    has_more?: boolean;
    next_sequence?: number | string | null;
    latest_checkpoint?: KernelAuditCheckpointSummary | null;
  }> {
    const page = await this.getKernelAuditEvidence(params, options);
    const filtered = filterAuditEntries(page.entries ?? [], params);
    return {
      items: filtered,
      entries: filtered,
      total_count: filtered.length,
      next_sequence: page.next_sequence ?? null,
      latest_checkpoint: page.latest_checkpoint ?? null,
    };
  },

  async listSignatureReceipts(
    params: CoreSignatureReceiptQueryParams = {},
    options: Record<string, unknown> = {}
  ): Promise<CoreSignatureReceiptsPage> {
    const data = await unwrapResponse(
      platformClient.GET("/api/v1/core/signatures/receipts", {
        params: {
          query: {
            target_entity: params.target_entity || undefined,
            target_entity_key: params.target_entity_key || undefined,
            signer_id: params.signer_id || undefined,
            from: normalizeDateBound(params.from, false),
            to: normalizeDateBound(params.to, true),
            limit: params.limit ?? 100,
          },
        },
        ...options,
      })
    );
    return (
      (data as unknown as CoreSignatureReceiptsPage) || {
        items: [],
        total_count: 0,
        limit: params.limit ?? 100,
      }
    );
  },

  async verifySignatureReceipt(
    signatureId: string,
    options: Record<string, unknown> = {}
  ): Promise<CoreSignatureReceiptVerification> {
    const data = await unwrapResponse(
      platformClient.GET(
        "/api/v1/core/signatures/receipts/{signatureId}/verify",
        {
          params: { path: { signatureId } },
          ...options,
        }
      )
    );
    return data as unknown as CoreSignatureReceiptVerification;
  },

  async getExecutionIntegrity(
    options: Record<string, unknown> = {}
  ): Promise<ExecutionIntegrityResult> {
    const data = await unwrapResponse(
      platformClient.GET("/api/v1/core/audit/integrity", { ...options })
    );
    return (data || {
      verified: false,
      status: "uninitialized_empty",
      message: "Verification status unavailable.",
      schema_results: [],
    }) as unknown as ExecutionIntegrityResult;
  },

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

  async verifyInspectionBinder(
    binderId: string
  ): Promise<InspectionBinderVerificationResult> {
    const response = await requestGatewayResponse(
      `/api/v1/assure/inspection-binders/${encodeURIComponent(binderId)}/verify`
    );
    return (await response.json()) as InspectionBinderVerificationResult;
  },

  async downloadInspectionBinder(binderId: string, binderCode?: string) {
    return requestGatewayStream(
      `/api/v1/assure/inspection-binders/${encodeURIComponent(binderId)}/download`,
      `${binderCode || binderId}.pdf`
    );
  },

  getWatermarkedDownloadUrl(documentId: string): string {
    return `${getBaseUrl()}/api/v1/etmf/documents/${documentId}/watermark`;
  },

  getBinderExportUrl(studyId: string, includeHistory = false): string {
    return `${getBaseUrl()}/api/v1/etmf/studies/${studyId}/binder?include_history=${includeHistory}`;
  },

  async fetchWatermarkedPreviewText(documentId: string): Promise<string> {
    const response = await requestGatewayResponse(
      `/api/v1/etmf/documents/${encodeURIComponent(documentId)}/watermark`
    );
    return response.text();
  },

  async downloadWatermarkedDocument(
    documentId: string,
    fallbackFilename = "watermarked_document.bin"
  ) {
    return requestGatewayStream(
      `/api/v1/etmf/documents/${encodeURIComponent(documentId)}/watermark`,
      fallbackFilename
    );
  },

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
