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
  "/api/v1/blueprint/compilations/{buildId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["BlueprintGetCompilation"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/blueprint/compilations/{buildId}/artifacts/{artifactType}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["BlueprintDownloadCompilationArtifact"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/blueprint/compilations/{buildId}/promote": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BlueprintPromoteCompilation"];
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
  "/api/v1/blueprint/specifications/validate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BlueprintValidateSpecification"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/blueprint/rules/validate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BlueprintValidateRule"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/blueprint/rules/preview": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BlueprintPreviewRule"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/blueprint/terminology/search": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["BlueprintSearchTerminology"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/blueprint/terminology/compatibility": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BlueprintCheckTerminologyCompatibility"];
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
      evidence_risk_reasons?: null | string[];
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
      /** Format: uuid */
      target_build_id?: null | string;
    };
    Platform_BlueprintAmendmentClassification: number;
    Platform_BlueprintArtifactChecksums: {
      canonical_usdm_sha256: null | string;
      open_rosa_sha256: null | string;
      ddf_ir_sha256: null | string;
      odm_xml_sha256: null | string;
    };
    Platform_BlueprintAssuranceDiagnostic: {
      item_id: string;
      rule_type: string;
      severity: string;
      message: string;
      /** Format: int32 */
      line_number?: null | number | string;
      cycle_path?: null | string;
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
      /** Format: uuid */
      kernel_protocol_version_id?: null | string;
      /** Format: int32 */
      kernel_protocol_version_number?: null | number | string;
      /** Format: date-time */
      promoted_at_utc?: null | string;
      canonical_usdm_sha256?: null | string;
    };
    Platform_BlueprintCompilationDetail: {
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
      compiled_form_id: null | string;
      compiled_form_hash: null | string;
      /** Format: uuid */
      kernel_protocol_version_id: null | string;
      /** Format: int32 */
      kernel_protocol_version_number: null | number | string;
      /** Format: date-time */
      promoted_at_utc: null | string;
      promoted_by: null | string;
      promotion_signature_token_id: null | string;
      promotion_audit_block_hash: null | string;
      canonical_usdm_json: string;
      open_rosa_xml: null | string;
      ddf_ir_json: null | string;
      odm_xml: null | string;
      import_notes: string[];
      artifact_checksums: components["schemas"]["Platform_BlueprintArtifactChecksums"];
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
    Platform_BlueprintNumericBoundsInput: {
      /** Format: double */
      min?: null | number | string;
      /** Format: double */
      max?: null | number | string;
      answer_type?: null | string;
    };
    Platform_BlueprintPromotionAmendment: {
      intent: string;
      rationale: string;
      classification: components["schemas"]["Platform_BlueprintAmendmentClassification"];
      summary_of_changes: string;
      impacted_elements: string[];
      transition_policy: components["schemas"]["Platform_BlueprintTransitionPolicy"];
    };
    Platform_BlueprintPromotionMode: number;
    Platform_BlueprintPromotionRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      mode: components["schemas"]["Platform_BlueprintPromotionMode"];
      reason_for_change: string;
      /** Format: uuid */
      target_kernel_protocol_version_id?: null | string;
      /** Format: uuid */
      parent_kernel_protocol_version_id?: null | string;
      amendment?:
        null | components["schemas"]["Platform_BlueprintPromotionAmendment"];
      idempotency_key?: null | string;
    };
    Platform_BlueprintPromotionResult: {
      /** Format: uuid */
      build_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      protocol_version: string;
      /** Format: uuid */
      kernel_protocol_version_id: string;
      /** Format: int32 */
      kernel_protocol_version_number: number | string;
      kernel_status: string;
      canonical_usdm_sha256: string;
      promoted_by: string;
      promotion_signature_token_id: null | string;
      promotion_audit_block_hash: string;
      /** Format: date-time */
      promoted_at_utc: string;
      already_promoted: boolean;
    };
    Platform_BlueprintRuleEdgeInput: {
      rule_id: string;
      type: string;
      target_field: string;
      dependencies: string[];
    };
    Platform_BlueprintRulePreviewResponse: {
      valid: boolean;
      xpath: string;
      failures: string[];
      circular_cycles: string[];
      diagnostics: components["schemas"]["Platform_BlueprintAssuranceDiagnostic"][];
      topological_order: string[];
    };
    Platform_BlueprintRuleValidationRequest: {
      type: string;
      condition?: unknown;
      target_field?: null | string;
      target_form?: null | string;
      action?: null | string;
      query_message?: null | string;
      known_field_ids?: null | string[];
      numeric_bounds?:
        null | components["schemas"]["Platform_BlueprintNumericBoundsInput"];
      dependencies?: null | string[];
      existing_rules?:
        null | components["schemas"]["Platform_BlueprintRuleEdgeInput"][];
      sample_values?: null | Record<string, never>;
    };
    Platform_BlueprintRuleValidationResponse: {
      valid: boolean;
      xpath: string;
      diagnostics: components["schemas"]["Platform_BlueprintAssuranceDiagnostic"][];
      circular_cycles: string[];
      topological_order: string[];
    };
    Platform_BlueprintSpecificationValidationRequest: {
      specification_json: string;
      /** Format: uuid */
      study_key?: null | string;
      /** Format: int32 */
      expected_revision?: null | number | string;
      /** @default true */
      validate_terminology: boolean;
    };
    Platform_BlueprintSpecificationValidationResponse: {
      valid: boolean;
      certification_blocked: boolean;
      revision_token: string;
      /** Format: int32 */
      applied_revision: number | string;
      topological_order: string[];
      diagnostics: components["schemas"]["Platform_BlueprintAssuranceDiagnostic"][];
      /** Format: date-time */
      validated_at_utc: string;
    };
    Platform_BlueprintTerminologyBindingItem: {
      item_id: string;
      concept_code: string;
      answer_type?: null | string;
      unit?: null | string;
      code_system?: null | string;
      code_system_version?: null | string;
      codelist?: null | string;
    };
    Platform_BlueprintTerminologyCompatibilityRequest: {
      items: components["schemas"]["Platform_BlueprintTerminologyBindingItem"][];
    };
    Platform_BlueprintTerminologyCompatibilityResponse: {
      compatible: boolean;
      certified: boolean;
      service_available: boolean;
      diagnostics: components["schemas"]["Platform_BlueprintAssuranceDiagnostic"][];
    };
    Platform_BlueprintTerminologyConceptDto: {
      concept_code: string;
      preferred_name: string;
      definition: string;
      kind: string;
      status: string;
    };
    Platform_BlueprintTerminologySearchResponse: {
      results: components["schemas"]["Platform_BlueprintTerminologyConceptDto"][];
      /** Format: int32 */
      total_count: number | string;
      service_available: boolean;
    };
    Platform_BlueprintTransitionPolicy: number;
    Platform_ClinicalStudyId: unknown;
    Platform_ClinicalTenantId: unknown;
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
  BlueprintGetCompilation: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        buildId: string;
      };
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
          "application/json": components["schemas"]["Platform_BlueprintCompilationDetail"];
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
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  BlueprintDownloadCompilationArtifact: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        buildId: string;
        artifactType: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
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
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  BlueprintPromoteCompilation: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        buildId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_BlueprintPromotionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BlueprintPromotionResult"];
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
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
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
      /** @description Locked */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
      /** @description Service Unavailable */
      503: {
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
      /** @description Not Found */
      404: {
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
      /** @description Locked */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  BlueprintValidateSpecification: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_BlueprintSpecificationValidationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BlueprintSpecificationValidationResponse"];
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
    };
  };
  BlueprintValidateRule: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_BlueprintRuleValidationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BlueprintRuleValidationResponse"];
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
    };
  };
  BlueprintPreviewRule: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_BlueprintRuleValidationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BlueprintRulePreviewResponse"];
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
    };
  };
  BlueprintSearchTerminology: {
    parameters: {
      query: {
        term: string;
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
          "application/json": components["schemas"]["Platform_BlueprintTerminologySearchResponse"];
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
      /** @description Service Unavailable */
      503: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  BlueprintCheckTerminologyCompatibility: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_BlueprintTerminologyCompatibilityRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BlueprintTerminologyCompatibilityResponse"];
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
          "application/json": components["schemas"]["Platform_BlueprintTerminologyCompatibilityResponse"];
        };
      };
      /** @description Service Unavailable */
      503: {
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
