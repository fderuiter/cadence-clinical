import { buildAuditHeaders } from "ui/transport";
import { createOpenApiClient, unwrapResponse } from "./client";
import type { components, paths as EtmfPaths } from "./generated/etmf";
import { normalizeTmfDocument } from "./etmf/normalizers";

type EtmfSchemas = components["schemas"];

export const etmfClient = createOpenApiClient<EtmfPaths>();

type ExportsSlice =
  typeof import("./etmf/exportsAndIntelligence").etmfExportsAndIntelligenceSlice;

let exportsPromise: Promise<ExportsSlice> | undefined;

const loadExportsSlice = () =>
  (exportsPromise ??= import("./etmf/exportsAndIntelligence").then(
    (mod) => mod.etmfExportsAndIntelligenceSlice
  ));

const EXPORTS_METHODS = [
  "exportDocuments",
  "getExportJob",
  "listExportJobs",
  "downloadExportJob",
  "downloadDocumentContent",
  "classifyIntelligence",
  "stageQcDocument",
  "getQcQueue",
  "submitQcReview",
] as const satisfies ReadonlyArray<keyof ExportsSlice>;

type CompleteExportsSlice =
  Exclude<keyof ExportsSlice, (typeof EXPORTS_METHODS)[number]> extends never
    ? ExportsSlice
    : never;

const exportsDelegates = Object.fromEntries(
  EXPORTS_METHODS.map((name) => [
    name,
    (...args: unknown[]) =>
      loadExportsSlice().then((slice) =>
        (slice[name] as (...params: unknown[]) => unknown)(...args)
      ),
  ])
) as CompleteExportsSlice;

export interface EtmfDocumentParams {
  study_id?: string;
  site_id?: string;
  zone?: string;
  section?: string;
  artifact_code?: string;
  search?: string;
}

export interface EtmfCompletenessParams {
  study_id?: string;
  milestone?: string;
  site_id?: string;
}

export interface SignatureVerificationPayload {
  username: string;
  password?: string;
  totp?: string | null;
  action: string;
  semanticAction?: string;
}

export interface DocumentSignOffPayload {
  signingReason: string;
}

export interface SignOptions {
  changeReason?: string;
  sigToken?: string;
}

export type ExportDocumentsPayload = EtmfSchemas["Etmf_ExportDocumentsRequest"];

export interface ExportJobStatus {
  job_id: string;
  study_id: string;
  requested_by: string;
  status: "QUEUED" | "PROCESSING" | "COMPLETED" | "FAILED";
  progress_percentage: number;
  total_documents: number;
  processed_documents: number;
  download_url?: string;
  expires_at?: string;
  created_at: string;
}

export interface StageQcDocumentPayload {
  content?: string | null;
  content_base64?: string | null;
  contentBase64?: string | null;
  filename: string;
  study_id?: string;
  studyId?: string;
  site_id?: string | null;
  siteId?: string | null;
  mime_type?: string | null;
  mimeType?: string | null;
  artifact_hint?: string | null;
  artifactHint?: string | null;
  taxonomy_version?: string | null;
  taxonomyVersion?: string | null;
  reason_for_change?: string;
  reasonForChange?: string;
  assigned_cra?: string | null;
  assignedCra?: string | null;
}

export interface SubmitDocumentForQcPayload {
  reason_for_change?: string;
  reasonForChange?: string;
  assigned_cra?: string | null;
  assignedCra?: string | null;
}

export interface UpdateDocumentTaxonomyPayload {
  zone?: number | string | null;
  section?: string | null;
  artifact_code?: string | null;
  artifactCode?: string | null;
  artifact_type?: string | null;
  artifactType?: string | null;
  reason_for_change?: string | null;
  reasonForChange?: string | null;
}

export interface SubmitQcReviewPayload {
  decision: string;
  reason_for_change?: string;
  reasonForChange?: string;
  override_artifact_code?: string | null;
  overrideArtifactCode?: string | null;
  discrepancy_comment?: string | null;
  discrepancyComment?: string | null;
}

export const etmfService = {
  ...exportsDelegates,

  async getDocuments(
    params: EtmfDocumentParams = {},
    options: Record<string, unknown> = {}
  ) {
    const query: {
      study_id?: string;
      site_id?: string;
      zone?: number;
      artifact_code?: string;
      section?: string;
    } = {};
    if (params.study_id) {
      query.study_id = params.study_id;
    }
    if (params.site_id) {
      query.site_id = params.site_id;
    }
    if (params.zone) {
      const parsedZone = parseInt(params.zone, 10);
      if (!Number.isNaN(parsedZone)) {
        query.zone = parsedZone;
      }
    }
    if (params.artifact_code) {
      query.artifact_code = params.artifact_code;
    }
    if (params.section) {
      query.section = params.section;
    }
    const data: unknown = await unwrapResponse(
      etmfClient.GET("/api/v1/etmf/documents", {
        params: Object.keys(query).length > 0 ? { query } : {},
        ...options,
      })
    );
    return Array.isArray(data)
      ? data.map((doc: unknown) => normalizeTmfDocument(doc))
      : data;
  },

  async getDocumentById(
    documentId: string,
    options: Record<string, unknown> = {}
  ) {
    const data = await unwrapResponse(
      etmfClient.GET("/api/v1/etmf/documents/{document_id}", {
        params: { path: { document_id: documentId } },
        ...options,
      })
    );
    return normalizeTmfDocument(data);
  },

  async ingestDocument(body: unknown, options: Record<string, unknown> = {}) {
    const raw = (body ?? {}) as Record<string, unknown>;
    const wireBody: EtmfSchemas["Etmf_IngestDocumentRequest"] = {
      filename: String(raw.filename ?? raw.file_name ?? "document.pdf"),
      content: (raw.content as string | null) ?? null,
      contentBase64:
        ((raw.contentBase64 ?? raw.content_base64) as string | null) ?? null,
      studyId: (raw.studyId ?? raw.study_id ?? null) as string | null,
      siteId: (raw.siteId ?? raw.site_id ?? null) as string | null,
      mimeType:
        ((raw.mimeType ?? raw.mime_type) as string | null) ?? "application/pdf",
      zone: (raw.zone as number | string) ?? 1,
      section: (raw.section as string | null) ?? null,
      artifactCode: (raw.artifactCode ?? raw.artifact_code ?? null) as
        string | null,
      artifactType: (raw.artifactType ?? raw.artifact_type ?? null) as
        string | null,
      taxonomyVersion:
        ((raw.taxonomyVersion ?? raw.taxonomy_version) as string | null) ??
        "v3.2.0-complete",
      reasonForChange: (raw.reasonForChange ??
        raw.reason_for_change ??
        null) as string | null,
    };
    const data = await unwrapResponse(
      etmfClient.POST("/api/v1/etmf/ingest", {
        body: wireBody,
        headers: buildAuditHeaders({ changeReason: wireBody.reasonForChange }),
        ...options,
      })
    );
    return normalizeTmfDocument(data);
  },

  async submitDocumentForQc(
    documentId: string,
    body: SubmitDocumentForQcPayload = {},
    options: Record<string, unknown> = {}
  ) {
    const reason =
      body.reasonForChange ??
      body.reason_for_change ??
      (typeof options.changeReason === "string" ? options.changeReason : "");
    const wireBody: EtmfSchemas["Etmf_SubmitDocumentForQcRequest"] = {
      reasonForChange: reason || null,
      assignedCra: body.assignedCra ?? body.assigned_cra ?? null,
    };
    const data = await unwrapResponse(
      etmfClient.POST("/api/v1/etmf/documents/{document_id}/submit-qc", {
        params: { path: { document_id: documentId } },
        body: wireBody,
        headers: buildAuditHeaders({ changeReason: reason }),
        ...options,
      })
    );
    return normalizeTmfDocument(data);
  },

  async tagDocument(
    documentId: string,
    payload: UpdateDocumentTaxonomyPayload | Record<string, unknown>,
    options: Record<string, unknown> = {}
  ) {
    const raw = (payload ?? {}) as Record<string, unknown>;
    const reason =
      ((raw.reasonForChange ?? raw.reason_for_change) as string | undefined) ??
      (typeof options.changeReason === "string"
        ? options.changeReason
        : undefined) ??
      null;
    const wireBody: EtmfSchemas["Etmf_UpdateDocumentTaxonomyRequest"] = {
      zone: (raw.zone as number | string | null | undefined) ?? null,
      section: (raw.section as string | null | undefined) ?? null,
      artifactCode:
        ((raw.artifactCode ?? raw.artifact_code) as
          string | null | undefined) ?? null,
      artifactType:
        ((raw.artifactType ?? raw.artifact_type) as
          string | null | undefined) ?? null,
      reasonForChange: reason,
    };
    const data = await unwrapResponse(
      etmfClient.PATCH("/api/v1/etmf/documents/{document_id}/taxonomy", {
        params: { path: { document_id: documentId } },
        body: wireBody,
        headers: buildAuditHeaders({ changeReason: reason }),
        ...options,
      })
    );
    return normalizeTmfDocument(data);
  },

  async getCompleteness(
    params: EtmfCompletenessParams = {},
    options: Record<string, unknown> = {}
  ) {
    const query: {
      study_id?: string;
      milestone?: string;
      site_id?: string;
    } = {};
    if (params.study_id) {
      query.study_id = params.study_id;
    }
    if (params.milestone) {
      query.milestone = params.milestone;
    }
    if (params.site_id) {
      query.site_id = params.site_id;
    }
    const data = await unwrapResponse(
      etmfClient.GET("/api/v1/etmf/completeness", {
        params: Object.keys(query).length > 0 ? { query } : {},
        ...options,
      })
    );
    if (data && typeof data === "object") {
      const record = data as Record<string, unknown>;
      return {
        ...record,
        study_id: record.study_id ?? record.study_code,
        site_id: record.site_id ?? record.site_code ?? null,
      };
    }
    return data;
  },

  async verifySignature(
    payload: SignatureVerificationPayload,
    options: Record<string, unknown> = {}
  ) {
    const { requestStepUpSignature } = await import("./signatureVerification");
    return requestStepUpSignature(payload, { requestOptions: options });
  },

  signDocument(
    documentId: string,
    { signingReason }: DocumentSignOffPayload,
    { changeReason, sigToken }: SignOptions = {}
  ) {
    return unwrapResponse(
      etmfClient.POST("/api/v1/etmf/documents/{document_id}/sign-off", {
        params: { path: { document_id: documentId } },
        body: { signing_reason: signingReason },
        headers: buildAuditHeaders({ changeReason, sigToken }),
      })
    );
  },
};
