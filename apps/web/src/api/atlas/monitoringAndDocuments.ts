import { unwrapResponse } from "../client";
import {
  atlasClient,
  buildAtlasGovernanceHeaders,
  createAtlasIdempotencyKey,
} from "./shared";
import type {
  AtlasDocumentCompletenessQueryOptions,
  AtlasEtmfCompletenessBatchWebhookInput,
  AtlasEtmfCompletenessWebhookInput,
  AtlasFilingCompletenessReport,
  AtlasOperationEnvelopeResponse,
  EssentialDocumentDescriptor,
  EssentialDocumentSignatureEvidence,
  FileAtlasEssentialDocumentInput,
  FileAtlasMonitoringReportInput,
  FileEssentialDocumentBody,
  FileMonitoringReportRequest,
  MonitoringVisitRequest,
  MonitoringVisitSummary,
  ScheduleAtlasMonitoringVisitInput,
} from "./types";

export const atlasMonitoringAndDocumentsApi = {
  scheduleMonitoringVisit(
    input: ScheduleAtlasMonitoringVisitInput
  ): Promise<MonitoringVisitSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-monitoring-visit");
    const body: MonitoringVisitRequest = {
      tenant_key: input.tenantKey.trim(),
      study_key: input.studyKey.trim(),
      site_key: input.siteKey.trim(),
      visit_type: input.visitType.trim(),
      monitor_actor_id: input.monitorActorId.trim(),
      scheduled_date_utc: input.scheduledDateUtc,
      findings: input.findings ?? null,
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<MonitoringVisitSummary>(
      atlasClient.POST("/api/v1/atlas/monitoring/visits", {
        body,
        headers: buildAtlasGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey
        ),
      })
    );
  },

  fileMonitoringReport(
    input: FileAtlasMonitoringReportInput
  ): Promise<MonitoringVisitSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-monitoring-report");
    const body: FileMonitoringReportRequest = {
      findings: input.findings,
      reason_for_change: input.reasonForChange.trim(),
      ...(typeof input.expectedVersionIndex === "number"
        ? { expected_version_index: input.expectedVersionIndex }
        : {}),
    };
    return unwrapResponse<MonitoringVisitSummary>(
      atlasClient.POST("/api/v1/atlas/monitoring/visits/{visitId}/report", {
        params: { path: { visitId: input.visitId.trim() } },
        body,
        headers: buildAtlasGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey,
          input.sigToken
        ),
      })
    );
  },

  listMonitoringVisits(
    studyKey: string,
    siteKey?: string
  ): Promise<MonitoringVisitSummary[]> {
    return unwrapResponse<MonitoringVisitSummary[]>(
      atlasClient.GET("/api/v1/atlas/monitoring/studies/{studyKey}/visits", {
        params: {
          path: { studyKey: studyKey.trim() },
          ...(siteKey?.trim() ? { query: { siteKey: siteKey.trim() } } : {}),
        },
      })
    );
  },

  fileEssentialDocument(
    input: FileAtlasEssentialDocumentInput
  ): Promise<EssentialDocumentDescriptor> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-document");
    const body: FileEssentialDocumentBody = {
      study_key: input.studyKey.trim(),
      site_key: input.siteKey.trim(),
      tmf_zone_code: input.tmfZoneCode.trim(),
      title: input.title.trim(),
      file_name: input.fileName.trim(),
      content_type: input.contentType.trim(),
      content_base64: input.contentBase64,
      reason_for_change: input.reasonForChange.trim(),
      status: input.status ?? null,
      signer: input.signer ?? null,
      signed_at_utc: input.signedAtUtc ?? null,
      signature_receipt_id: input.signatureReceiptId ?? null,
      signature_manifestation: input.signatureManifestation ?? null,
    };
    return unwrapResponse<EssentialDocumentDescriptor>(
      atlasClient.POST("/api/v1/atlas/documents", {
        body,
        headers: buildAtlasGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey,
          input.sigToken
        ),
      })
    );
  },

  getEssentialDocument(
    documentId: string
  ): Promise<EssentialDocumentDescriptor> {
    return unwrapResponse<EssentialDocumentDescriptor>(
      atlasClient.GET("/api/v1/atlas/documents/{documentId}", {
        params: { path: { documentId: documentId.trim() } },
      })
    );
  },

  listEssentialDocuments(
    studyKey: string,
    siteKey?: string
  ): Promise<EssentialDocumentDescriptor[]> {
    return unwrapResponse<EssentialDocumentDescriptor[]>(
      atlasClient.GET("/api/v1/atlas/documents/studies/{studyKey}", {
        params: {
          path: { studyKey: studyKey.trim() },
          ...(siteKey?.trim() ? { query: { siteKey: siteKey.trim() } } : {}),
        },
      })
    );
  },

  getDocumentCompleteness(
    studyKey: string,
    options: AtlasDocumentCompletenessQueryOptions = {}
  ): Promise<AtlasFilingCompletenessReport> {
    const expectedCodes = options.expectedArtifactCodes
      ?.map((code) => code.trim())
      .filter(Boolean)
      .join(",");
    return unwrapResponse<AtlasFilingCompletenessReport>(
      atlasClient.GET(
        "/api/v1/atlas/documents/studies/{studyKey}/completeness",
        {
          params: {
            path: { studyKey: studyKey.trim() },
            query: {
              ...(options.siteKey?.trim()
                ? { siteKey: options.siteKey.trim() }
                : {}),
              ...(expectedCodes
                ? { expectedArtifactCodes: expectedCodes }
                : {}),
              ...(options.cutoffUtc?.trim()
                ? { cutoffUtc: options.cutoffUtc.trim() }
                : {}),
            },
          },
        }
      )
    );
  },

  getDocumentSignatureEvidence(
    documentId: string
  ): Promise<EssentialDocumentSignatureEvidence> {
    return unwrapResponse<EssentialDocumentSignatureEvidence>(
      atlasClient.GET(
        "/api/v1/atlas/documents/{documentId}/signature-evidence",
        {
          params: { path: { documentId: documentId.trim() } },
        }
      )
    );
  },

  postEtmfCompletenessWebhook(
    input: AtlasEtmfCompletenessWebhookInput
  ): Promise<AtlasOperationEnvelopeResponse> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-etmf-webhook");
    return unwrapResponse<AtlasOperationEnvelopeResponse>(
      atlasClient.POST("/api/v1/atlas/webhooks/etmf", {
        body: {
          study_key: input.studyKey.trim(),
          site_key: input.siteKey?.trim() || null,
          milestone: input.milestone.trim(),
          is_complete: input.isComplete,
          missing_artifacts: input.missingArtifacts ?? [],
        },
        headers: buildAtlasGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey
        ),
      })
    );
  },

  postEtmfCompletenessBatchWebhook(
    input: AtlasEtmfCompletenessBatchWebhookInput
  ): Promise<AtlasOperationEnvelopeResponse> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createAtlasIdempotencyKey("atlas-etmf-batch-webhook");
    return unwrapResponse<AtlasOperationEnvelopeResponse>(
      atlasClient.POST("/api/v1/atlas/webhooks/etmf/batch", {
        body: {
          study_key: input.studyKey.trim(),
          milestone: input.milestone.trim(),
          sites: input.sites,
        },
        headers: buildAtlasGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey
        ),
      })
    );
  },
};
