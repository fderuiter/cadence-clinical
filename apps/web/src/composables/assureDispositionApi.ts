import { createOpenApiClient, unwrapResponse } from "../api/client";
import type { components, paths } from "../api/generated/assure";

export type ReleaseDispositionRequest =
  components["schemas"]["Platform_ReleaseDispositionRequest"];
export type ReleaseDispositionSummary =
  components["schemas"]["Platform_ReleaseDispositionSummary"];

export interface RecordReleaseDispositionInput {
  tenantKey: string;
  studyKey: string;
  useRevision: string;
  riskLevel: string;
  controlEvidenceSummary?: string | null;
  residualRiskRationale: string;
  requiredActivitiesSatisfied: boolean;
  linkedCapaIds?: string[] | null;
  linkedKriEvaluationIds?: string[] | null;
  reasonForChange: string;
  sigToken: string;
  idempotencyKey?: string;
}

export const assureDispositionClient = createOpenApiClient<paths>();

function createIdempotencyKey(prefix: string): string {
  if (
    typeof crypto !== "undefined" &&
    typeof crypto.randomUUID === "function"
  ) {
    return `${prefix}-${crypto.randomUUID()}`;
  }
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

export const assureDispositionApi = {
  listDispositions(studyKey: string): Promise<ReleaseDispositionSummary[]> {
    return unwrapResponse<ReleaseDispositionSummary[]>(
      assureDispositionClient.GET("/api/v1/assure/release-dispositions", {
        params: { query: { studyKey } },
      })
    );
  },

  recordDisposition(
    input: RecordReleaseDispositionInput
  ): Promise<ReleaseDispositionSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createIdempotencyKey("assure-release-disposition");
    const body: ReleaseDispositionRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      use_revision: input.useRevision.trim(),
      risk_level: input.riskLevel.trim(),
      control_evidence_summary: input.controlEvidenceSummary?.trim() || null,
      residual_risk_rationale: input.residualRiskRationale.trim(),
      required_activities_satisfied: input.requiredActivitiesSatisfied,
      linked_capa_ids: input.linkedCapaIds ?? null,
      linked_kri_evaluation_ids: input.linkedKriEvaluationIds ?? null,
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<ReleaseDispositionSummary>(
      assureDispositionClient.POST("/api/v1/assure/release-dispositions", {
        body,
        headers: {
          "X-Change-Reason": input.reasonForChange.trim(),
          "Idempotency-Key": idempotencyKey,
          "X-Sig-Token": input.sigToken.trim(),
        },
      })
    );
  },
};
