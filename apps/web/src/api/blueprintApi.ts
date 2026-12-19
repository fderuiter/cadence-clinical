import { createOpenApiClient, unwrapResponse } from "./client";
import type { components, paths } from "./generated/blueprint";

export type BlueprintCompilationArtifact =
  components["schemas"]["Platform_BlueprintCompilationArtifact"];
export type BlueprintCompilationRequest =
  components["schemas"]["Platform_BlueprintCompilationRequest"];
export type AmendmentBlastRadiusReport =
  components["schemas"]["Platform_AmendmentBlastRadiusReport"];
export type AmendmentImpactRequest =
  components["schemas"]["Platform_AmendmentImpactRequest"];
export type EditCheckRegressionCase =
  components["schemas"]["Platform_EditCheckRegressionCase"];

export interface CompileProtocolInput {
  tenantKey: string;
  studyKey: string;
  protocolVersion: string;
  usdmCanonicalJson: string;
  scheduleOfActivities: string[];
  editCheckRuleIds: string[];
  reasonForChange: string;
  payloadFormat?: string | null;
  fileName?: string | null;
  idempotencyKey?: string;
  sigToken?: string;
}

export interface AnalyzeAmendmentImpactInput {
  tenantKey: string;
  studyKey: string;
  baselineVersion: string;
  targetVersion: string;
  baselineVisits: string[];
  targetVisits: string[];
  baselineForms: string[];
  targetForms: string[];
  baselineEditChecks: string[];
  targetEditChecks: string[];
  regressionCases: EditCheckRegressionCase[];
  reasonForChange: string;
  kernelProtocolVersionId?: string | null;
  validAt?: string | null;
  knownAt?: string | null;
  saveSimulationReport?: boolean;
  idempotencyKey?: string;
  sigToken?: string;
}

export const blueprintClient = createOpenApiClient<paths>();

function createIdempotencyKey(prefix: string): string {
  if (
    typeof crypto !== "undefined" &&
    typeof crypto.randomUUID === "function"
  ) {
    return `${prefix}-${crypto.randomUUID()}`;
  }
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

export function buildBlueprintGovernanceHeaders(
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

export const blueprintApi = {
  listCompilations(
    studyKey: string,
    protocolVersion?: string
  ): Promise<BlueprintCompilationArtifact[]> {
    return unwrapResponse<BlueprintCompilationArtifact[]>(
      blueprintClient.GET("/api/v1/blueprint/compilations", {
        params: {
          query: {
            studyKey: studyKey.trim(),
            ...(protocolVersion?.trim()
              ? { protocolVersion: protocolVersion.trim() }
              : {}),
          },
        },
      })
    );
  },

  compileProtocol(
    input: CompileProtocolInput
  ): Promise<BlueprintCompilationArtifact> {
    const idempotencyKey =
      input.idempotencyKey?.trim() || createIdempotencyKey("blueprint-compile");
    const body: BlueprintCompilationRequest = {
      tenant_key: input.tenantKey.trim(),
      study_key: input.studyKey.trim(),
      protocol_version: input.protocolVersion.trim(),
      usdm_canonical_json: input.usdmCanonicalJson,
      schedule_of_activities: input.scheduleOfActivities,
      edit_check_rule_ids: input.editCheckRuleIds,
      reason_for_change: input.reasonForChange.trim(),
      payload_format: input.payloadFormat ?? null,
      file_name: input.fileName ?? null,
    };
    return unwrapResponse<BlueprintCompilationArtifact>(
      blueprintClient.POST("/api/v1/blueprint/compilations", {
        body,
        headers: buildBlueprintGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey,
          input.sigToken
        ),
      })
    );
  },

  listAmendmentImpacts(
    studyKey: string
  ): Promise<AmendmentBlastRadiusReport[]> {
    return unwrapResponse<AmendmentBlastRadiusReport[]>(
      blueprintClient.GET("/api/v1/blueprint/amendments/impact", {
        params: {
          query: { studyKey: studyKey.trim() },
        },
      })
    );
  },

  analyzeAmendmentImpact(
    input: AnalyzeAmendmentImpactInput
  ): Promise<AmendmentBlastRadiusReport> {
    const idempotencyKey =
      input.idempotencyKey?.trim() ||
      createIdempotencyKey("blueprint-amendment-impact");
    const body: AmendmentImpactRequest = {
      tenant_key: input.tenantKey.trim(),
      study_key: input.studyKey.trim(),
      baseline_version: input.baselineVersion.trim(),
      target_version: input.targetVersion.trim(),
      baseline_visits: input.baselineVisits,
      target_visits: input.targetVisits,
      baseline_forms: input.baselineForms,
      target_forms: input.targetForms,
      baseline_edit_checks: input.baselineEditChecks,
      target_edit_checks: input.targetEditChecks,
      regression_cases: input.regressionCases,
      reason_for_change: input.reasonForChange.trim(),
      kernel_protocol_version_id: input.kernelProtocolVersionId ?? null,
      valid_at: input.validAt ?? null,
      known_at: input.knownAt ?? null,
      save_simulation_report: input.saveSimulationReport ?? false,
      idempotency_key: idempotencyKey,
    };
    return unwrapResponse<AmendmentBlastRadiusReport>(
      blueprintClient.POST("/api/v1/blueprint/amendments/impact", {
        body,
        headers: buildBlueprintGovernanceHeaders(
          input.reasonForChange,
          idempotencyKey,
          input.sigToken
        ),
      })
    );
  },
};
