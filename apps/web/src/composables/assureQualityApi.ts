import {
  createOpenApiClient,
  requestGatewayJson,
  unwrapResponse,
} from "../api/client";
import type { components, paths } from "../api/generated/assure";

export interface CoreAuthorityBatchEvaluateResponse {
  actor_id?: string;
  tenant_code?: string;
  scope_key?: string | null;
  capabilities?: Record<string, boolean>;
}

export type CtqFactorSummary =
  components["schemas"]["Platform_CtqFactorSummary"];
export type CtqFactorRegistration =
  components["schemas"]["Platform_CtqFactorRegistration"];
export type AssureCapaSummary =
  components["schemas"]["Platform_AssureCapaSummary"];
export type AssureCapaRequest =
  components["schemas"]["Platform_AssureCapaRequest"];
export type CloseCapaRequest =
  components["schemas"]["Platform_CloseCapaRequest"];
export type LockReadinessRequest =
  components["schemas"]["Platform_LockReadinessRequest"];
export type LockReadinessSnapshot =
  components["schemas"]["Platform_LockReadinessSnapshot"];
export type LockBlockerItem = components["schemas"]["Platform_LockBlockerItem"];
export type StudyLockRequest =
  components["schemas"]["Platform_StudyLockRequest"];
export type StudyLockEnforcementResult =
  components["schemas"]["Platform_StudyLockEnforcementResult"];
export type InspectionBinderRequest =
  components["schemas"]["Platform_InspectionBinderRequest"];
export type InspectionBinderSummary =
  components["schemas"]["Platform_InspectionBinderSummary"];

export interface RegisterCtqFactorInput {
  tenantKey: string;
  studyKey: string;
  factorCode: string;
  title: string;
  riskLevel: string;
  toleranceLimit: string;
  reasonForChange: string;
  idempotencyKey?: string;
}

export interface OpenAssureCapaInput {
  tenantKey: string;
  studyKey: string;
  ctqFactorId: string;
  capaCode: string;
  severity: string;
  summary: string;
  reasonForChange: string;
  idempotencyKey?: string;
}

export interface CloseAssureCapaInput {
  capaId: string;
  tenantKey: string;
  studyKey: string;
  resolutionReason: string;
  idempotencyKey?: string;
}

export interface EvaluateLockReadinessInput {
  tenantKey: string;
  studyKey: string;
  reasonForChange: string;
  idempotencyKey?: string;
}

export interface LockStudyInput {
  tenantKey: string;
  studyKey: string;
  signerDisplayName?: string | null;
  reasonForChange: string;
  sigToken: string;
  idempotencyKey?: string;
}

export interface AssembleAssureInspectionBinderInput {
  tenantKey: string;
  studyKey: string;
  studyCode?: string | null;
  signerDisplayName?: string | null;
  reasonForChange: string;
  sigToken: string;
  idempotencyKey?: string;
}

export const assureQualityClient = createOpenApiClient<paths>();

function createIdempotencyKey(prefix: string): string {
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
  idempotencyKey: string,
  sigToken?: string
): Record<string, string> {
  const headers: Record<string, string> = {
    "X-Change-Reason": reasonForChange.trim(),
    "Idempotency-Key": idempotencyKey.trim(),
  };
  if (sigToken && sigToken.trim()) {
    headers["X-Sig-Token"] = sigToken.trim();
  }
  return headers;
}

export const assureQualityApi = {
  async evaluateCapabilities(
    capabilities: readonly string[],
    scopeKey?: string | null
  ): Promise<Record<string, boolean>> {
    const response =
      await requestGatewayJson<CoreAuthorityBatchEvaluateResponse>(
        "/api/v1/core/authority/evaluate",
        {
          method: "POST",
          body: {
            capabilities: [...capabilities],
            scope_key: scopeKey ?? null,
          },
        }
      );
    return response?.capabilities ?? {};
  },

  listCtqFactors(studyKey: string): Promise<CtqFactorSummary[]> {
    return unwrapResponse<CtqFactorSummary[]>(
      assureQualityClient.GET("/api/v1/assure/ctq", {
        params: { query: { studyKey } },
      })
    );
  },

  registerCtqFactor(input: RegisterCtqFactorInput): Promise<CtqFactorSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() || createIdempotencyKey("assure-ctq");
    const body: CtqFactorRegistration = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      factor_code: input.factorCode.trim(),
      title: input.title.trim(),
      risk_level: input.riskLevel.trim(),
      tolerance_limit: input.toleranceLimit.trim(),
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<CtqFactorSummary>(
      assureQualityClient.POST("/api/v1/assure/ctq", {
        body,
        headers: buildGovernanceHeaders(input.reasonForChange, idempotencyKey),
      })
    );
  },

  listCapas(studyKey: string): Promise<AssureCapaSummary[]> {
    return unwrapResponse<AssureCapaSummary[]>(
      assureQualityClient.GET("/api/v1/assure/capas", {
        params: { query: { studyKey } },
      })
    );
  },

  openCapa(input: OpenAssureCapaInput): Promise<AssureCapaSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() || createIdempotencyKey("assure-capa-open");
    const body: AssureCapaRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      ctq_factor_id: input.ctqFactorId,
      capa_code: input.capaCode.trim(),
      severity: input.severity.trim(),
      summary: input.summary.trim(),
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<AssureCapaSummary>(
      assureQualityClient.POST("/api/v1/assure/capas", {
        body,
        headers: buildGovernanceHeaders(input.reasonForChange, idempotencyKey),
      })
    );
  },

  closeCapa(input: CloseAssureCapaInput): Promise<AssureCapaSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() || createIdempotencyKey("assure-capa-close");
    const body: CloseCapaRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      resolution_reason: input.resolutionReason.trim(),
    };
    return unwrapResponse<AssureCapaSummary>(
      assureQualityClient.POST("/api/v1/assure/capas/{capaId}/close", {
        params: { path: { capaId: input.capaId } },
        body,
        headers: buildGovernanceHeaders(input.resolutionReason, idempotencyKey),
      })
    );
  },

  evaluateLockReadiness(
    input: EvaluateLockReadinessInput
  ): Promise<LockReadinessSnapshot> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createIdempotencyKey("assure-lock-readiness");
    const body: LockReadinessRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<LockReadinessSnapshot>(
      assureQualityClient.POST("/api/v1/assure/lock-readiness", {
        body,
        headers: buildGovernanceHeaders(input.reasonForChange, idempotencyKey),
      })
    );
  },

  lockStudy(input: LockStudyInput): Promise<StudyLockEnforcementResult> {
    const idempotencyKey =
      input.idempotencyKey?.trim() || createIdempotencyKey("assure-study-lock");
    const body: StudyLockRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      signer_display_name: input.signerDisplayName ?? null,
      reason_for_change: input.reasonForChange.trim(),
    };
    return unwrapResponse<StudyLockEnforcementResult>(
      assureQualityClient.POST("/api/v1/assure/lock", {
        body,
        headers: buildGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey,
          input.sigToken
        ),
      })
    );
  },

  assembleInspectionBinder(
    input: AssembleAssureInspectionBinderInput
  ): Promise<InspectionBinderSummary> {
    const idempotencyKey =
      input.idempotencyKey?.trim() || createIdempotencyKey("assure-binder");
    const body: InspectionBinderRequest = {
      tenant_key: { value: input.tenantKey },
      study_key: { value: input.studyKey },
      signer_display_name: input.signerDisplayName ?? null,
      reason_for_change: input.reasonForChange.trim(),
      study_code: input.studyCode ?? null,
    };
    return unwrapResponse<InspectionBinderSummary>(
      assureQualityClient.POST("/api/v1/assure/inspection-binder", {
        body,
        headers: buildGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey,
          input.sigToken
        ),
      })
    );
  },
};
