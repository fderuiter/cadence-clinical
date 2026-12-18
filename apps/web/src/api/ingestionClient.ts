import { buildAuditHeaders } from "ui/transport";
import { ApiError, requestGatewayJson, unwrapResponse } from "./client";
import { openApiClient } from "./legacyClient";
import type { paths } from "./types";

export interface IngestionOptions {
  changeReason?: string;
}

export interface CorrectDigitizationStagePayload {
  stage: string;
  corrected_data: Record<string, unknown>;
  signature_username?: string;
  change_reason?: string;
  resume_pipeline?: boolean;
}

/**
 * API Client for Protocol Ingestion / CRF Builder (Phase 2 Ingestion).
 */
export const ingestionClient = {
  /**
   * Uploads a PDF/DOCX protocol document and triggers candidate draft generation.
   */
  async uploadProtocol(file: File, options: IngestionOptions = {}) {
    const { changeReason = "Upload protocol document" } = options;
    const formData = new FormData();
    formData.append("file", file);
    try {
      return await requestGatewayJson("/api/v1/designer/ingestion/upload", {
        method: "POST",
        changeReason,
        body: formData,
      });
    } catch (error) {
      if (
        error instanceof ApiError &&
        error.message === `Request failed with status ${error.status}`
      ) {
        throw new ApiError(
          "Upload failed",
          error.status,
          error.statusText,
          error.data
        );
      }
      throw error;
    }
  },

  /**
   * Submits human-in-the-loop correction for a paused digitization DAG stage.
   */
  correctDigitizationStage(
    jobId: string,
    stage: string,
    payload: CorrectDigitizationStagePayload
  ) {
    return requestGatewayJson(
      `/api/v1/designer/digitization/dag/jobs/${encodeURIComponent(jobId)}/stages/${encodeURIComponent(stage)}/correct`,
      {
        method: "POST",
        changeReason: payload.change_reason,
        body: payload as unknown as Record<string, unknown>,
      }
    );
  },

  /**
   * Retrieves a review-only candidate draft.
   */
  getCandidate(candidateId: string, options: IngestionOptions = {}) {
    const { changeReason = "Get candidate draft" } = options;
    return unwrapResponse(
      openApiClient.GET(
        "/api/v1/designer/ingestion/candidates/{candidate_id}",
        {
          params: { path: { candidate_id: candidateId } },
          headers: buildAuditHeaders({ changeReason }),
        }
      )
    );
  },

  /**
   * Transitions an item's review status with a mandatory change justification reason.
   */
  transitionItem(
    candidateId: string,
    itemId: string,
    status: string,
    reason: string,
    updatedFields: Record<string, unknown> = {},
    options: IngestionOptions = {}
  ) {
    const { changeReason = "Review candidate item" } = options;
    return unwrapResponse(
      openApiClient.POST(
        "/api/v1/designer/ingestion/candidates/{candidate_id}/items/{item_id}/transition",
        {
          params: {
            path: {
              candidate_id: candidateId,
              item_id: itemId,
            },
          },
          body: {
            status,
            reason,
            ...updatedFields,
          } as paths["/api/v1/designer/ingestion/candidates/{candidate_id}/items/{item_id}/transition"]["post"]["requestBody"]["content"]["application/json"],
          headers: buildAuditHeaders({ changeReason }),
        }
      )
    );
  },

  /**
   * Promotes the reviewed candidate items to a non-published DRAFT version.
   */
  promoteCandidate(candidateId: string, changeReason: string) {
    return unwrapResponse(
      openApiClient.POST(
        "/api/v1/designer/ingestion/candidates/{candidate_id}/promote",
        {
          params: { path: { candidate_id: candidateId } },
          body: { change_reason: changeReason },
          headers: buildAuditHeaders({ changeReason }),
        }
      )
    );
  },
};
