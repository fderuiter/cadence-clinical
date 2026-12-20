import { createOpenApiClient, unwrapResponse } from "./client";
import { encodeChangeReason } from "./changeReason";
import type { components, paths } from "./generated/blueprint";
import {
  buildProductGovernanceHeaders,
  createProductIdempotencyKey,
} from "./productGovernanceHeaders";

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

export type BlueprintAssuranceDiagnostic =
  components["schemas"]["Platform_BlueprintAssuranceDiagnostic"];
export type BlueprintSpecificationValidationRequest =
  components["schemas"]["Platform_BlueprintSpecificationValidationRequest"];
export type BlueprintSpecificationValidationResponse =
  components["schemas"]["Platform_BlueprintSpecificationValidationResponse"];
export type BlueprintRuleValidationRequest =
  components["schemas"]["Platform_BlueprintRuleValidationRequest"];
export type BlueprintRuleValidationResponse =
  components["schemas"]["Platform_BlueprintRuleValidationResponse"];
export type BlueprintRulePreviewResponse =
  components["schemas"]["Platform_BlueprintRulePreviewResponse"];
export type BlueprintTerminologySearchResponse =
  components["schemas"]["Platform_BlueprintTerminologySearchResponse"];
export type BlueprintTerminologyCompatibilityRequest =
  components["schemas"]["Platform_BlueprintTerminologyCompatibilityRequest"];
export type BlueprintTerminologyCompatibilityResponse =
  components["schemas"]["Platform_BlueprintTerminologyCompatibilityResponse"];

export interface ValidateSpecificationInput {
  specificationJson: string;
  studyKey?: string | null;
  expectedRevision?: number | null;
  validateTerminology?: boolean;
  reasonForChange?: string;
}

export interface SearchBlueprintTerminologyInput {
  term: string;
  fromRecord?: number;
  pageSize?: number;
  reasonForChange?: string;
}

export const blueprintClient = createOpenApiClient<paths>();

export const buildBlueprintGovernanceHeaders = buildProductGovernanceHeaders;

function buildOptionalReasonHeaders(
  reasonForChange?: string
): Record<string, string> | undefined {
  if (!reasonForChange?.trim()) {
    return undefined;
  }
  return { "X-Change-Reason": encodeChangeReason(reasonForChange.trim()) };
}

export const blueprintApi = {
  validateSpecification(
    input: ValidateSpecificationInput
  ): Promise<BlueprintSpecificationValidationResponse> {
    const body: BlueprintSpecificationValidationRequest = {
      specification_json: input.specificationJson,
      study_key: input.studyKey ?? null,
      expected_revision: input.expectedRevision ?? null,
      validate_terminology: input.validateTerminology ?? true,
    };
    return unwrapResponse<BlueprintSpecificationValidationResponse>(
      blueprintClient.POST("/api/v1/blueprint/specifications/validate", {
        body,
        headers: buildOptionalReasonHeaders(input.reasonForChange),
      })
    );
  },

  validateRule(
    body: BlueprintRuleValidationRequest,
    reasonForChange?: string
  ): Promise<BlueprintRuleValidationResponse> {
    return unwrapResponse<BlueprintRuleValidationResponse>(
      blueprintClient.POST("/api/v1/blueprint/rules/validate", {
        body,
        headers: buildOptionalReasonHeaders(reasonForChange),
      })
    );
  },

  previewRule(
    body: BlueprintRuleValidationRequest,
    reasonForChange?: string
  ): Promise<BlueprintRulePreviewResponse> {
    return unwrapResponse<BlueprintRulePreviewResponse>(
      blueprintClient.POST("/api/v1/blueprint/rules/preview", {
        body,
        headers: buildOptionalReasonHeaders(reasonForChange),
      })
    );
  },

  searchTerminology(
    input: SearchBlueprintTerminologyInput
  ): Promise<BlueprintTerminologySearchResponse> {
    return unwrapResponse<BlueprintTerminologySearchResponse>(
      blueprintClient.GET("/api/v1/blueprint/terminology/search", {
        params: {
          query: {
            term: input.term.trim(),
            ...(input.fromRecord !== undefined
              ? { fromRecord: input.fromRecord }
              : {}),
            ...(input.pageSize !== undefined
              ? { pageSize: input.pageSize }
              : {}),
          },
        },
        headers: buildOptionalReasonHeaders(input.reasonForChange),
      })
    );
  },

  checkTerminologyCompatibility(
    body: BlueprintTerminologyCompatibilityRequest,
    reasonForChange?: string
  ): Promise<BlueprintTerminologyCompatibilityResponse> {
    return unwrapResponse<BlueprintTerminologyCompatibilityResponse>(
      blueprintClient.POST("/api/v1/blueprint/terminology/compatibility", {
        body,
        headers: buildOptionalReasonHeaders(reasonForChange),
      })
    );
  },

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
      input.idempotencyKey?.trim() ||
      createProductIdempotencyKey("blueprint-compile");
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
      createProductIdempotencyKey("blueprint-amendment-impact");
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
