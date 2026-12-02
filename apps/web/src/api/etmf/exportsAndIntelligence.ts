import { buildAuditHeaders, parseContentDispositionFilename } from "ui";
import {
  requestGatewayResponse,
  requestGatewayStream,
  unwrapResponse,
} from "../client";
import type { components } from "../generated/etmf";
import {
  etmfClient,
  type ExportDocumentsPayload,
  type ExportJobStatus,
  type StageQcDocumentPayload,
  type SubmitQcReviewPayload,
} from "../etmf";
import {
  inferRegulatedDocumentMimeType,
  normalizeIntelligenceReport,
  normalizeQcStagingItem,
  normalizeTmfDocument,
} from "./normalizers";

type EtmfSchemas = components["schemas"];

/**
 * Co-located eTMF export streams and document-intelligence QC slice,
 * routing all stream/archive downloads through `client.ts` so HTTP 401 retry
 * and `403 K.Subscription.Expired` guidance stay synchronized.
 */
export const etmfExportsAndIntelligenceSlice = {
  async exportDocuments(payload: Partial<ExportDocumentsPayload>) {
    const body: ExportDocumentsPayload = {
      study_id: payload.study_id ?? null,
      document_ids: payload.document_ids ?? null,
      zone: payload.zone ?? null,
      section: payload.section ?? null,
      artifact_code: payload.artifact_code ?? null,
      is_full_binder: payload.is_full_binder ?? false,
    };
    const response = await requestGatewayResponse(
      "/api/v1/etmf/documents/export",
      {
        method: "POST",
        body: body as unknown as Record<string, unknown>,
      }
    );

    if (response.status === 202) {
      const jobData = await response.json();
      return { mode: "job" as const, job: jobData as ExportJobStatus };
    }

    const blob = await response.blob();
    const filename = parseContentDispositionFilename(
      response.headers.get("content-disposition"),
      `etmf_export_${payload.study_id || "study"}.zip`
    );
    return { mode: "stream" as const, blob, filename };
  },

  async getExportJob(jobId: string): Promise<ExportJobStatus> {
    const data = await unwrapResponse(
      etmfClient.GET("/api/v1/etmf/export-jobs/{job_id}", {
        params: { path: { job_id: jobId } },
      })
    );
    return data as unknown as ExportJobStatus;
  },

  async listExportJobs(studyId?: string): Promise<ExportJobStatus[]> {
    const data = await unwrapResponse(
      etmfClient.GET("/api/v1/etmf/export-jobs", {
        params: studyId ? { query: { study_id: studyId } } : {},
      })
    );
    return data as unknown as ExportJobStatus[];
  },

  async downloadExportJob(
    jobId: string
  ): Promise<{ blob: Blob; filename: string }> {
    const { blob, filename } = await requestGatewayStream(
      `/api/v1/etmf/export-jobs/${encodeURIComponent(jobId)}/download`,
      `etmf_export_${jobId}.zip`,
      { method: "GET" }
    );
    return { blob, filename };
  },

  async downloadDocumentContent(
    documentId: string
  ): Promise<{ blob: Blob; mimeType: string; sha256: string }> {
    const { blob, headers } = await requestGatewayStream(
      `/api/v1/etmf/documents/${encodeURIComponent(documentId)}/content`,
      `${documentId}.pdf`,
      { method: "GET" }
    );
    const mimeType = headers.get("content-type") || "application/pdf";
    const sha256 = (headers.get("x-content-sha256") || "").trim();
    return { blob, mimeType, sha256 };
  },

  async classifyIntelligence(
    body: {
      filename: string;
      content?: string;
      mime_type?: string;
      mimeType?: string;
      content_hint?: string;
      contentHint?: string;
      taxonomy_version?: string;
      taxonomyVersion?: string;
    },
    options: Record<string, unknown> = {}
  ) {
    const wireBody: EtmfSchemas["Etmf_ClassifyRequest"] = {
      filename: body.filename,
      content: body.content ?? null,
      mimeType: body.mimeType ?? body.mime_type ?? "application/pdf",
      contentHint: body.contentHint ?? body.content_hint ?? null,
      taxonomyVersion:
        body.taxonomyVersion ?? body.taxonomy_version ?? "v3.2.0-complete",
    };
    const data = await unwrapResponse(
      etmfClient.POST("/api/v1/etmf/intelligence/classify", {
        body: wireBody,
        ...options,
      })
    );
    return normalizeIntelligenceReport(data);
  },

  async stageQcDocument(
    body: StageQcDocumentPayload,
    options: Record<string, unknown> = {}
  ) {
    const reason =
      body.reasonForChange ??
      body.reason_for_change ??
      "Stage essential document for clinical QC review";
    const wireBody: EtmfSchemas["Etmf_StageDocumentQCRequest"] = {
      content: body.content ?? null,
      contentBase64: body.contentBase64 ?? body.content_base64 ?? null,
      filename: body.filename,
      studyId: body.studyId ?? body.study_id ?? "",
      siteId: body.siteId ?? body.site_id ?? null,
      mimeType: inferRegulatedDocumentMimeType(
        body.filename,
        body.mimeType ?? body.mime_type
      ),
      artifactHint: body.artifactHint ?? body.artifact_hint ?? null,
      taxonomyVersion:
        body.taxonomyVersion ?? body.taxonomy_version ?? "v3.2.0-complete",
      reasonForChange: reason,
      assignedCra: body.assignedCra ?? body.assigned_cra ?? null,
    };
    const data = await unwrapResponse(
      etmfClient.POST("/api/v1/etmf/intelligence/stage-qc", {
        body: wireBody,
        headers: buildAuditHeaders({ changeReason: reason }),
        ...options,
      })
    );
    return normalizeQcStagingItem(data);
  },

  async getQcQueue(
    studyId?: string,
    siteIdOrOptions?: string | null | Record<string, unknown>,
    maybeOptions: Record<string, unknown> = {}
  ) {
    const siteId =
      typeof siteIdOrOptions === "string" ? siteIdOrOptions : undefined;
    const options =
      siteIdOrOptions &&
      typeof siteIdOrOptions === "object" &&
      !Array.isArray(siteIdOrOptions)
        ? siteIdOrOptions
        : maybeOptions;
    const query: { study_id?: string; site_id?: string } = {};
    if (studyId) {
      query.study_id = studyId;
    }
    if (siteId) {
      query.site_id = siteId;
    }
    const data: unknown = await unwrapResponse(
      etmfClient.GET("/api/v1/etmf/intelligence/qc-queue", {
        params: Object.keys(query).length > 0 ? { query } : {},
        ...options,
      })
    );
    return Array.isArray(data)
      ? data.map((item: unknown) => normalizeQcStagingItem(item))
      : data;
  },

  async submitQcReview(
    docId: string,
    body: SubmitQcReviewPayload,
    options: Record<string, unknown> = {}
  ) {
    const reason = body.reasonForChange ?? body.reason_for_change ?? "";
    const wireBody: EtmfSchemas["Etmf_CraqcReviewRequest"] = {
      decision: body.decision,
      reasonForChange: reason,
      overrideArtifactCode:
        body.overrideArtifactCode ?? body.override_artifact_code ?? null,
      discrepancyComment:
        body.discrepancyComment ?? body.discrepancy_comment ?? null,
    };
    const data = await unwrapResponse(
      etmfClient.POST("/api/v1/etmf/intelligence/qc-review/{doc_id}", {
        params: { path: { doc_id: docId } },
        body: wireBody,
        headers: buildAuditHeaders({ changeReason: reason }),
        ...options,
      })
    );
    return normalizeTmfDocument(data);
  },
};
