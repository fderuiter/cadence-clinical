import { buildAuditHeaders } from "ui/transport";
import {
  createOpenApiClient,
  requestGatewayJson,
  unwrapResponse,
} from "../client";
import type { components, paths } from "../generated/lens";

type Schemas = components["schemas"];

export type BulkLabRangeDryRunResponse =
  Schemas["Platform_BulkLabRangeDryRunResponse"];
export type BulkLabRangeImportJobResponse =
  Schemas["Platform_BulkLabRangeImportJobResponse"];
export interface LabReferenceRangeResponse {
  id: string;
  study_id: string;
  test_code: string;
  test_name: string;
  source: string;
  site_id: null | string;
  unit: string;
  normalized_unit: string;
  sex_applicability: string;
  age_low: null | number | string;
  age_high: null | number | string;
  low_bound: null | number | string;
  high_bound: null | number | string;
  critical_low: null | number | string;
  critical_high: null | number | string;
  loinc_code: null | string;
  is_active: boolean;
  version: number | string;
  created_at: string;
  created_by: string;
}
export type LabToxicityEvaluateRequest =
  Schemas["Platform_LabToxicityEvaluateRequest"];
export type LabToxicityEvaluateResponse =
  Schemas["Platform_LabToxicityEvaluateResponse"];
export type LoincCatalogResponse = Schemas["Platform_LoincCatalogResponse"];
export type StagedAdverseEventActionRequest =
  Schemas["Platform_StagedAdverseEventActionRequest"];
export type StagedAdverseEventActionResponse =
  Schemas["Platform_StagedAdverseEventActionResponse"];
export type StagedAdverseEventReviewResponse =
  Schemas["Platform_StagedAdverseEventReviewResponse"];
export type UnitConversionRequest = Schemas["Platform_UnitConversionRequest"];
export type UnitConversionResponse = Schemas["Platform_UnitConversionResponse"];

const client = createOpenApiClient<paths>();

export const executionLabsApi = {
  listReferenceRanges(query?: {
    study_id?: string;
    site_id?: string;
  }): Promise<LabReferenceRangeResponse[]> {
    return unwrapResponse(
      client.GET("/api/v1/lens/reference-ranges", {
        params: {
          query: (query ?? {}) as { study_id: string; site_id?: string },
        },
      })
    ) as unknown as Promise<LabReferenceRangeResponse[]>;
  },

  deleteReferenceRange(id: string, changeReason: string): Promise<unknown> {
    return unwrapResponse(
      client.DELETE("/api/v1/lens/reference-ranges/{id}", {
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
      client.GET("/api/v1/lens/labs/toxicity/review-queue", {
        params: query ? { query } : undefined,
      })
    );
  },

  actionToxicityReview(
    reviewId: string,
    body: StagedAdverseEventActionRequest
  ): Promise<StagedAdverseEventActionResponse> {
    return unwrapResponse(
      client.POST("/api/v1/lens/labs/toxicity/review/{review_id}/action", {
        params: { path: { review_id: reviewId } },
        body,
      })
    );
  },

  evaluateLabToxicity(
    body: LabToxicityEvaluateRequest
  ): Promise<LabToxicityEvaluateResponse> {
    return unwrapResponse(
      client.POST("/api/v1/lens/labs/toxicity/evaluate", {
        body,
      })
    );
  },

  listBatchStatuses(query?: {
    study_id?: string;
  }): Promise<BulkLabRangeImportJobResponse[]> {
    return unwrapResponse(
      client.GET("/api/v1/lens/labs/batch-status", {
        params: {
          query: (query ?? {}) as { study_id: string },
        },
      })
    );
  },

  getLoincCatalog(): Promise<LoincCatalogResponse> {
    return unwrapResponse(client.GET("/api/v1/lens/labs/loinc-catalog"));
  },

  convertLabUnit(body: UnitConversionRequest): Promise<UnitConversionResponse> {
    return unwrapResponse(
      client.POST("/api/v1/lens/labs/convert-unit", {
        body,
      })
    );
  },

  dryRunLabImport(
    payload: FormData | Record<string, unknown>
  ): Promise<BulkLabRangeDryRunResponse & Record<string, unknown>> {
    return requestGatewayJson<
      BulkLabRangeDryRunResponse & Record<string, unknown>
    >("/api/v1/lens/labs/import/dry-run", {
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
    >("/api/v1/lens/labs/import/commit", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  listLabCertifications<T = Record<string, unknown>>(): Promise<T[]> {
    return requestGatewayJson<T[]>("/api/v1/lens/labs/certifications");
  },

  ingestLabBatch<T = Record<string, unknown>>(
    payload: Record<string, unknown>
  ): Promise<T> {
    return requestGatewayJson<T>("/api/v1/lens/labs/ingest", {
      method: "POST",
      body: payload,
    });
  },
};
