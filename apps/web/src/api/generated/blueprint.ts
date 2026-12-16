/**
 * Generated from docs/openapi/blueprint_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/blueprint/compilations": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["BlueprintListCompilations"];
    put?: never;
    post: operations["BlueprintCompileProtocol"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/blueprint/amendments/impact": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["BlueprintListAmendmentImpacts"];
    put?: never;
    post: operations["BlueprintAnalyzeAmendmentImpact"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
}
export type webhooks = Record<string, never>;
export interface components {
  schemas: {
    Platform_AmendmentBlastRadiusReport: {
      /** Format: uuid */
      assessment_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      baseline_version: string;
      target_version: string;
      affected_visits: string[];
      affected_forms: string[];
      affected_edit_checks: string[];
      regressed_rule_ids: string[];
      preserves_prior_evidence: boolean;
      audit_block_hash: string;
      /** Format: date-time */
      evaluated_at_utc: string;
      /** Format: uuid */
      simulation_report_artifact_id?: null | string;
      /** Format: uuid */
      simulation_report_artifact_version_id?: null | string;
      simulation_result_hash?: null | string;
      /** Format: int32 */
      masked_dependents_count?: null | number | string;
      /** Format: int32 */
      structural_diff_count?: null | number | string;
      /** Format: int32 */
      affected_participant_count?: null | number | string;
      /** Format: int32 */
      reconsent_participant_count?: null | number | string;
    };
    Platform_AmendmentImpactRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      baseline_version: string;
      target_version: string;
      baseline_visits: string[];
      target_visits: string[];
      baseline_forms: string[];
      target_forms: string[];
      baseline_edit_checks: string[];
      target_edit_checks: string[];
      regression_cases: components["schemas"]["Platform_EditCheckRegressionCase"][];
      reason_for_change: string;
      /** Format: uuid */
      kernel_protocol_version_id?: null | string;
      /** Format: date-time */
      valid_at?: null | string;
      /** Format: date-time */
      known_at?: null | string;
      /** @default false */
      save_simulation_report: boolean;
      idempotency_key?: null | string;
    };
    Platform_BlueprintCompilationArtifact: {
      /** Format: uuid */
      build_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      protocol_version: string;
      build_fingerprint: string;
      /** Format: int32 */
      schedule_of_activities_count: number | string;
      /** Format: int32 */
      edit_check_count: number | string;
      audit_block_hash: string;
      /** Format: date-time */
      compiled_at_utc: string;
      compiled_form_id?: null | string;
      compiled_form_hash?: null | string;
      open_rosa_xml?: null | string;
      ddf_ir_json?: null | string;
      odm_xml?: null | string;
      import_notes?: null | string[];
    };
    Platform_BlueprintCompilationRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      protocol_version: string;
      usdm_canonical_json: string;
      schedule_of_activities: string[];
      edit_check_rule_ids: string[];
      reason_for_change: string;
      payload_format?: null | string;
      file_name?: null | string;
    };
    Platform_ClinicalStudyId: {
      /** Format: uuid */
      value?: string;
      is_empty?: boolean;
    };
    Platform_ClinicalTenantId: {
      /** Format: uuid */
      value?: string;
      is_empty?: boolean;
    };
    Platform_EditCheckRegressionCase: {
      rule_id: string;
      target_form_code: string;
      expected_triggered: boolean;
      observed_triggered: boolean;
    };
    Platform_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
  };
  responses: never;
  parameters: never;
  requestBodies: never;
  headers: never;
  pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
  BlueprintListCompilations: {
    parameters: {
      query: {
        studyKey: string;
        protocolVersion?: string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BlueprintCompilationArtifact"][];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  BlueprintCompileProtocol: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_BlueprintCompilationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BlueprintCompilationArtifact"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Payload Too Large */
      413: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  BlueprintListAmendmentImpacts: {
    parameters: {
      query: {
        studyKey: string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_AmendmentBlastRadiusReport"][];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  BlueprintAnalyzeAmendmentImpact: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_AmendmentImpactRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_AmendmentBlastRadiusReport"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
}
