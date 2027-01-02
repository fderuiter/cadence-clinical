import { ApiError, createOpenApiClient, unwrapResponse } from "../api/client";
import type { components, paths } from "../api/generated/assure";

export type KriPolicyRequest =
  components["schemas"]["Platform_KriPolicyRequest"];
export type KriPolicySummary =
  components["schemas"]["Platform_KriPolicySummary"];
export type KriMeasureMappingRequest =
  components["schemas"]["Platform_KriMeasureMappingRequest"];
export type KriMeasureMappingSummary =
  components["schemas"]["Platform_KriMeasureMappingSummary"];
export type KriObservationInput =
  components["schemas"]["Platform_KriObservationInput"];
export type KriSignalEvaluationRequest =
  components["schemas"]["Platform_KriSignalEvaluationRequest"];
export type KriSignalEvaluationSummary =
  components["schemas"]["Platform_KriSignalEvaluationSummary"];
export type KriGroupSignalResult =
  components["schemas"]["Platform_KriGroupSignalResult"];
export type KriSignalReviewRequest =
  components["schemas"]["Platform_KriSignalReviewRequest"];
export type KriSignalReviewSummary =
  components["schemas"]["Platform_KriSignalReviewSummary"];

export interface CreateKriPolicyInput {
  tenantKey: string;
  studyKey: string;
  policyCode: string;
  title: string;
  measureType: string;
  denominatorUnit: string;
  groupingLevel: string;
  comparisonMethod: string;
  warningThreshold: number;
  severeThreshold: number;
  minimumAccrualSupport: number;
  weight: number;
  reasonForChange: string;
  idempotencyKey?: string;
}

export interface CreateKriMeasureMappingInput {
  tenantKey: string;
  studyKey: string;
  policyId: string;
  mappingCode: string;
  inputDomain: string;
  participantIdField: string;
  groupField: string;
  numeratorExpression: string;
  denominatorExpression: string;
  fieldTransformationsJson?: string;
  reasonForChange: string;
  idempotencyKey?: string;
}

export interface EvaluateKriSignalsInput {
  tenantKey: string;
  studyKey: string;
  policyId: string;
  snapshotLabel: string;
  observations: KriObservationInput[];
  reasonForChange: string;
  idempotencyKey?: string;
}

export interface RecordKriSignalReviewInput {
  evaluationId: string;
  tenantKey: string;
  studyKey: string;
  groupCode: string;
  decision: string;
  rationale: string;
  linkedCapaId?: string | null;
  reasonForChange: string;
  idempotencyKey?: string;
}

export const assureKriClient = createOpenApiClient<paths>();

export function createIdempotencyKey(prefix: string): string {
  if (
    typeof crypto !== "undefined" &&
    typeof crypto.randomUUID === "function"
  ) {
    return `${prefix}-${crypto.randomUUID()}`;
  }
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

function buildGovernanceHeaders(
  reasonForChange: string,
  idempotencyKey: string
): Record<string, string> {
  return {
    "X-Change-Reason": reasonForChange.trim(),
    "Idempotency-Key": idempotencyKey.trim(),
  };
}

export function formatAssureAccessError(
  err: unknown,
  fallback: string
): string {
  if (err instanceof ApiError) {
    if (err.status === 403) {
      return "Your current study role does not permit this quality governance action. Contact your Study Administrator if access is required.";
    }
    if (err.status === 423) {
      return "This study is currently locked and cannot accept new quality modifications.";
    }
  }
  if (err instanceof Error && err.message) {
    const lower = err.message.toLowerCase();
    if (lower.includes("403") || lower.includes("forbidden")) {
      return "Your current study role does not permit this quality governance action. Contact your Study Administrator if access is required.";
    }
    return err.message;
  }
  return fallback;
}

export const assureKriApi = {
  listPolicies(studyKey: string): Promise<KriPolicySummary[]> {
    return unwrapResponse<KriPolicySummary[]>(
      assureKriClient.GET("/api/v1/assure/kri/policies", {
        params: { query: { studyKey } },
      })
    );
  },

  createPolicy(input: CreateKriPolicyInput): Promise<KriPolicySummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() || createIdempotencyKey("assure-kri-policy");
    const body: KriPolicyRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      policy_code: input.policyCode.trim(),
      title: input.title.trim(),
      measure_type: input.measureType.trim(),
      denominator_unit: input.denominatorUnit.trim(),
      grouping_level: input.groupingLevel.trim(),
      comparison_method: input.comparisonMethod.trim(),
      warning_threshold: input.warningThreshold,
      severe_threshold: input.severeThreshold,
      minimum_accrual_support: input.minimumAccrualSupport,
      weight: input.weight,
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<KriPolicySummary>(
      assureKriClient.POST("/api/v1/assure/kri/policies", {
        body,
        headers: buildGovernanceHeaders(input.reasonForChange, idempotencyKey),
      })
    );
  },

  listMeasureMappings(
    studyKey: string,
    policyId?: string
  ): Promise<KriMeasureMappingSummary[]> {
    return unwrapResponse<KriMeasureMappingSummary[]>(
      assureKriClient.GET("/api/v1/assure/kri/mappings", {
        params: { query: { studyKey, ...(policyId ? { policyId } : {}) } },
      })
    );
  },

  createMeasureMapping(
    input: CreateKriMeasureMappingInput
  ): Promise<KriMeasureMappingSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createIdempotencyKey("assure-kri-mapping");
    const body: KriMeasureMappingRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      policy_id: input.policyId,
      mapping_code: input.mappingCode.trim(),
      input_domain: input.inputDomain.trim(),
      participant_id_field: input.participantIdField.trim(),
      group_field: input.groupField.trim(),
      numerator_expression: input.numeratorExpression.trim(),
      denominator_expression: input.denominatorExpression.trim(),
      field_transformations_json:
        input.fieldTransformationsJson?.trim() || "{}",
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<KriMeasureMappingSummary>(
      assureKriClient.POST("/api/v1/assure/kri/mappings", {
        body,
        headers: buildGovernanceHeaders(input.reasonForChange, idempotencyKey),
      })
    );
  },

  listSignalEvaluations(
    studyKey: string,
    policyId?: string
  ): Promise<KriSignalEvaluationSummary[]> {
    return unwrapResponse<KriSignalEvaluationSummary[]>(
      assureKriClient.GET("/api/v1/assure/kri/evaluations", {
        params: { query: { studyKey, ...(policyId ? { policyId } : {}) } },
      })
    );
  },

  evaluateSignals(
    input: EvaluateKriSignalsInput
  ): Promise<KriSignalEvaluationSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createIdempotencyKey("assure-kri-evaluate");
    const body: KriSignalEvaluationRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      policy_id: input.policyId,
      snapshot_label: input.snapshotLabel.trim(),
      observations: input.observations,
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<KriSignalEvaluationSummary>(
      assureKriClient.POST("/api/v1/assure/kri/evaluations", {
        body,
        headers: buildGovernanceHeaders(input.reasonForChange, idempotencyKey),
      })
    );
  },

  listSignalReviews(
    evaluationId: string,
    studyKey: string
  ): Promise<KriSignalReviewSummary[]> {
    return unwrapResponse<KriSignalReviewSummary[]>(
      assureKriClient.GET(
        "/api/v1/assure/kri/evaluations/{evaluationId}/reviews",
        {
          params: { path: { evaluationId }, query: { studyKey } },
        }
      )
    );
  },

  recordSignalReview(
    input: RecordKriSignalReviewInput
  ): Promise<KriSignalReviewSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() || createIdempotencyKey("assure-kri-review");
    const body: KriSignalReviewRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      evaluation_id: input.evaluationId,
      group_code: input.groupCode.trim(),
      decision: input.decision.trim(),
      rationale: input.rationale.trim(),
      linked_capa_id: input.linkedCapaId?.trim() || null,
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<KriSignalReviewSummary>(
      assureKriClient.POST(
        "/api/v1/assure/kri/evaluations/{evaluationId}/reviews",
        {
          params: { path: { evaluationId: input.evaluationId } },
          body,
          headers: buildGovernanceHeaders(
            input.reasonForChange,
            idempotencyKey
          ),
        }
      )
    );
  },
};
