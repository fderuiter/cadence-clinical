import { buildAuditHeaders } from "ui";
import {
  createOpenApiClient,
  requestGatewayJson,
  unwrapResponse,
} from "../client";
import type { components, paths } from "../generated/execution";

type Schemas = components["schemas"];

export type BulkLabRangeDryRunResponse =
  Schemas["Execution_BulkLabRangeDryRunResponse"];
export type BulkLabRangeImportJobResponse =
  Schemas["Execution_BulkLabRangeImportJobResponse"];
export type LabReferenceRangeResponse =
  Schemas["Execution_LabReferenceRangeResponse"];
export type LabToxicityEvaluateRequest =
  Schemas["Execution_LabToxicityEvaluateRequest"];
export type LabToxicityEvaluateResponse =
  Schemas["Execution_LabToxicityEvaluateResponse"];
export type LoincCatalogResponse = Schemas["Execution_LoincCatalogResponse"];
export type StagedAdverseEventActionRequest =
  Schemas["Execution_StagedAdverseEventActionRequest"];
export type StagedAdverseEventActionResponse =
  Schemas["Execution_StagedAdverseEventActionResponse"];
export type StagedAdverseEventReviewResponse =
  Schemas["Execution_StagedAdverseEventReviewResponse"];
export type UnitConversionRequest = Schemas["Execution_UnitConversionRequest"];
export type UnitConversionResponse =
  Schemas["Execution_UnitConversionResponse"];

const client = createOpenApiClient<paths>();

export const executionLabsApi = {
  listReferenceRanges(query?: {
    study_id?: string;
    site_id?: string;
  }): Promise<LabReferenceRangeResponse[]> {
    return unwrapResponse(
      client.GET("/api/v1/execution/lab-ranges", {
        params: query ? { query } : undefined,
      })
    );
  },

  deleteReferenceRange(id: string, changeReason: string): Promise<unknown> {
    return unwrapResponse(
      client.DELETE("/api/v1/execution/lab-ranges/{id}", {
        params: { path: { id } },
        headers: buildAuditHeaders({ changeReason }),
      })
    );
  },

  listToxicityReviewQueue(query?: {
    study_id?: string;
    site_id?: string;
    review_status?: string;
  }): Promise<StagedAdverseEventReviewResponse[]> {
    return unwrapResponse(
      client.GET("/api/v1/execution/labs/toxicity/review-queue", {
        params: query ? { query } : undefined,
      })
    );
  },

  actionToxicityReview(
    reviewId: string,
    body: StagedAdverseEventActionRequest
  ): Promise<StagedAdverseEventActionResponse> {
    return unwrapResponse(
      client.POST("/api/v1/execution/labs/toxicity/review/{review_id}/action", {
        params: { path: { review_id: reviewId } },
        body,
      })
    );
  },

  evaluateLabToxicity(
    body: LabToxicityEvaluateRequest
  ): Promise<LabToxicityEvaluateResponse> {
    return unwrapResponse(
      client.POST("/api/v1/execution/labs/toxicity/evaluate", {
        body,
      })
    );
  },

  listBatchStatuses(query?: {
    study_id?: string;
  }): Promise<BulkLabRangeImportJobResponse[]> {
    return unwrapResponse(
      client.GET("/api/v1/execution/labs/batch-status", {
        params: query ? { query } : undefined,
      })
    );
  },

  getLoincCatalog(): Promise<LoincCatalogResponse> {
    return unwrapResponse(client.GET("/api/v1/execution/labs/loinc-catalog"));
  },

  convertLabUnit(body: UnitConversionRequest): Promise<UnitConversionResponse> {
    return unwrapResponse(
      client.POST("/api/v1/execution/labs/convert-unit", {
        body,
      })
    );
  },

  dryRunLabImport(
    payload: FormData | Record<string, unknown>
  ): Promise<BulkLabRangeDryRunResponse & Record<string, unknown>> {
    return requestGatewayJson<
      BulkLabRangeDryRunResponse & Record<string, unknown>
    >("/api/v1/execution/labs/import/dry-run", {
      method: "POST",
      body: payload,
    });
  },

  commitLabImport(
    payload: FormData | Record<string, unknown>,
    changeReason: string
  ): Promise<BulkLabRangeImportJobResponse & Record<string, unknown>> {
    return requestGatewayJson<
      BulkLabRangeImportJobResponse & Record<string, unknown>
    >("/api/v1/execution/labs/import/commit", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  listLabCertifications<T = Record<string, unknown>>(): Promise<T[]> {
    return requestGatewayJson<T[]>("/api/v1/execution/labs/certifications");
  },

  ingestLabBatch<T = Record<string, unknown>>(
    payload: Record<string, unknown>
  ): Promise<T> {
    return requestGatewayJson<T>("/api/v1/execution/labs/ingest", {
      method: "POST",
      body: payload,
    });
  },
};
