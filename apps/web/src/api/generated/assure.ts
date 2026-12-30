/**
 * Generated from docs/openapi/assure_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/assure/ctq": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureListCtq"];
    put?: never;
    post: operations["AssureRegisterCtq"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/capas": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureListCapas"];
    put?: never;
    post: operations["AssureOpenCapa"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/capas/{capaId}/close": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AssureCloseCapa"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/lock-readiness": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AssureEvaluateLockReadiness"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/lock": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AssureLockStudy"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/inspection-binder": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AssureAssembleInspectionBinder"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/inspection-binders": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureListInspectionBinders"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/inspection-binders/{binderId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureGetInspectionBinder"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/inspection-binders/{binderId}/download": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureDownloadInspectionBinder"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/inspection-binders/{binderId}/verify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureVerifyInspectionBinder"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/inspection-binders/{binderId}/proofs": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureGetInspectionBinderProofs"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/binders/{binderId}/proofs": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureGetBinderProofs"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/release-dispositions": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureListReleaseDispositions"];
    put?: never;
    post: operations["AssureRecordReleaseDisposition"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/kri/policies": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureListKriPolicies"];
    put?: never;
    post: operations["AssureCreateKriPolicy"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/kri/mappings": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureListKriMeasureMappings"];
    put?: never;
    post: operations["AssureCreateKriMeasureMapping"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/kri/evaluations": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureListKriSignalEvaluations"];
    put?: never;
    post: operations["AssureEvaluateKriSignals"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/assure/kri/evaluations/{evaluationId}/reviews": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AssureListKriSignalReviews"];
    put?: never;
    post: operations["AssureRecordKriSignalReview"];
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
    Platform_AssureCapaRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      ctq_factor_id: string;
      capa_code: string;
      severity: string;
      summary: string;
      reason_for_change: string;
    };
    Platform_AssureCapaSummary: {
      /** Format: uuid */
      capa_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      ctq_factor_id: string;
      capa_code: string;
      severity: string;
      status: string;
      summary: string;
      audit_block_hash: string;
      /** Format: date-time */
      opened_at_utc: string;
      /** Format: date-time */
      closed_at_utc: null | string;
    };
    Platform_ClinicalStudyId: unknown;
    Platform_ClinicalTenantId: unknown;
    Platform_CloseCapaRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      resolution_reason: null | string;
    };
    Platform_CtqFactorRegistration: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      factor_code: string;
      title: string;
      risk_level: string;
      tolerance_limit: string;
      reason_for_change: string;
    };
    Platform_CtqFactorSummary: {
      /** Format: uuid */
      factor_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      factor_code: string;
      title: string;
      risk_level: string;
      tolerance_limit: string;
      audit_block_hash: string;
      /** Format: date-time */
      registered_at_utc: string;
    };
    Platform_InspectionBinderDetail: {
      summary: components["schemas"]["Platform_InspectionBinderSummary"];
      lock_certificate_ref: null | string;
      casebook_digests: string[];
      csa_manifest_json: string;
      merkle_proofs: components["schemas"]["Platform_InspectionBinderMerkleProof"][];
      reason_for_change: string;
    };
    Platform_InspectionBinderListPage: {
      items: components["schemas"]["Platform_InspectionBinderSummary"][];
      /** Format: int32 */
      total_count: number | string;
      /** Format: int32 */
      page: number | string;
      /** Format: int32 */
      page_size: number | string;
    };
    Platform_InspectionBinderMerkleProof: {
      /** Format: int32 */
      leaf_index: number | string;
      /** Format: int32 */
      tree_size: number | string;
      leaf_hash: string;
      root_hash: string;
      audit_path: string[];
    };
    Platform_InspectionBinderMerkleProofPage: {
      /** Format: uuid */
      binder_id: string;
      merkle_root_sha256: string;
      /** Format: int32 */
      total_count: number | string;
      /** Format: int32 */
      page: number | string;
      /** Format: int32 */
      page_size: number | string;
      items: components["schemas"]["Platform_InspectionBinderMerkleProof"][];
    };
    Platform_InspectionBinderRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      signer_display_name: null | string;
      reason_for_change: string;
      study_code?: null | string;
      /** Format: date-time */
      pinned_cut_at_utc?: null | string;
    };
    Platform_InspectionBinderSummary: {
      /** Format: uuid */
      binder_id: string;
      binder_code: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      study_code: string;
      format: string;
      /** Format: int32 */
      ctq_factor_count: number | string;
      /** Format: int32 */
      capa_count: number | string;
      /** Format: int32 */
      open_capa_count: number | string;
      is_study_locked: boolean;
      merkle_chain_valid: boolean;
      /** Format: int64 */
      verified_audit_entries: number | string;
      /** Format: int64 */
      latest_kernel_seal_sequence: number | string;
      merkle_root_sha256: string;
      binder_digest_sha256: string;
      signer_display_name: string;
      signature_receipt_id: string;
      signature_hash: string;
      /** Format: date-time */
      assembled_at_utc: string;
    };
    Platform_InspectionBinderVerificationResult: {
      verified: boolean;
      /** Format: uuid */
      binder_id: string;
      binder_code: string;
      pdf_sha256_valid: boolean;
      signature_receipt_valid: boolean;
      merkle_proofs_valid: boolean;
      kernel_seal_anchor_valid: boolean;
      csa_manifest_valid: boolean;
      expected_sha256: string;
      actual_sha256: string;
      /** Format: int64 */
      latest_kernel_seal_sequence: number | string;
      signer_display_name: string;
      /** Format: date-time */
      verified_at_utc: string;
      failure_reason: null | string;
    };
    Platform_KriGroupSignalResult: {
      group_code: string;
      /** Format: int32 */
      eligible_participant_count: number | string;
      /** Format: double */
      numerator: number | string;
      /** Format: double */
      denominator: number | string;
      /** Format: double */
      rate: number | string;
      /** Format: double */
      comparison_score: number | string;
      risk_classification: string;
      meets_minimum_accrual: boolean;
      /** Format: double */
      weighted_contribution: number | string;
      evidence_cohort_participants: string[];
    };
    Platform_KriMeasureMappingRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      policy_id: string;
      mapping_code: string;
      input_domain: string;
      participant_id_field: string;
      group_field: string;
      numerator_expression: string;
      denominator_expression: string;
      field_transformations_json: string;
      reason_for_change: string;
    };
    Platform_KriMeasureMappingSummary: {
      /** Format: uuid */
      mapping_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      policy_id: string;
      mapping_code: string;
      input_domain: string;
      participant_id_field: string;
      group_field: string;
      numerator_expression: string;
      denominator_expression: string;
      field_transformations_json: string;
      audit_block_hash: string;
      /** Format: date-time */
      created_at_utc: string;
    };
    Platform_KriObservationInput: {
      participant_key: string;
      group_code: string;
      qualifies: boolean;
      /** Format: double */
      numerator_contribution: number | string;
      /** Format: double */
      denominator_contribution: number | string;
    };
    Platform_KriPolicyRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      policy_code: string;
      title: string;
      measure_type: string;
      denominator_unit: string;
      grouping_level: string;
      comparison_method: string;
      /** Format: double */
      warning_threshold: number | string;
      /** Format: double */
      severe_threshold: number | string;
      /** Format: double */
      minimum_accrual_support: number | string;
      /** Format: double */
      weight: number | string;
      reason_for_change: string;
    };
    Platform_KriPolicySummary: {
      /** Format: uuid */
      policy_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      policy_code: string;
      title: string;
      measure_type: string;
      denominator_unit: string;
      grouping_level: string;
      comparison_method: string;
      /** Format: double */
      warning_threshold: number | string;
      /** Format: double */
      severe_threshold: number | string;
      /** Format: double */
      minimum_accrual_support: number | string;
      /** Format: double */
      weight: number | string;
      audit_block_hash: string;
      /** Format: date-time */
      created_at_utc: string;
    };
    Platform_KriSignalEvaluationRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      policy_id: string;
      snapshot_label: string;
      observations: components["schemas"]["Platform_KriObservationInput"][];
      reason_for_change: string;
    };
    Platform_KriSignalEvaluationSummary: {
      /** Format: uuid */
      evaluation_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      policy_id: string;
      snapshot_label: string;
      /** Format: double */
      study_mean_rate: number | string;
      /** Format: double */
      composite_risk_score: number | string;
      /** Format: int32 */
      warning_group_count: number | string;
      /** Format: int32 */
      severe_group_count: number | string;
      /** Format: int32 */
      insufficient_accrual_group_count: number | string;
      /** Format: double */
      delta_from_prior_composite_score: null | number | string;
      group_results: components["schemas"]["Platform_KriGroupSignalResult"][];
      audit_block_hash: string;
      /** Format: date-time */
      evaluated_at_utc: string;
    };
    Platform_KriSignalReviewRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      evaluation_id: string;
      group_code: string;
      decision: string;
      rationale: string;
      /** Format: uuid */
      linked_capa_id: null | string;
      reason_for_change: string;
    };
    Platform_KriSignalReviewSummary: {
      /** Format: uuid */
      review_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      evaluation_id: string;
      group_code: string;
      decision: string;
      rationale: string;
      /** Format: uuid */
      linked_capa_id: null | string;
      reviewed_by: string;
      audit_block_hash: string;
      /** Format: date-time */
      reviewed_at_utc: string;
    };
    Platform_LockBlockerItem: {
      blocker_code: string;
      category: string;
      /** Format: int32 */
      count: number | string;
      description: string;
    };
    Platform_LockReadinessRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      reason_for_change: string;
    };
    Platform_LockReadinessSnapshot: {
      /** Format: uuid */
      snapshot_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: int32 */
      readiness_score_percent: number | string;
      is_lock_ready: boolean;
      blockers: components["schemas"]["Platform_LockBlockerItem"][];
      audit_block_hash: string;
      /** Format: date-time */
      evaluated_at_utc: string;
    };
    Platform_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    Platform_ReleaseDispositionRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      use_revision: string;
      risk_level: string;
      control_evidence_summary: null | string;
      residual_risk_rationale: string;
      required_activities_satisfied: boolean;
      linked_capa_ids: null | string[];
      linked_kri_evaluation_ids: null | string[];
      reason_for_change: string;
    };
    Platform_ReleaseDispositionSummary: {
      /** Format: uuid */
      disposition_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      use_revision: string;
      risk_level: string;
      disposition_status: string;
      release_approved: boolean;
      /** Format: int32 */
      open_blocking_capa_count: number | string;
      /** Format: int32 */
      unresolved_severe_kri_count: number | string;
      control_evidence_summary: null | string;
      residual_risk_rationale: string;
      hold_or_pending_basis: null | string;
      approver_display_name: string;
      signature_receipt_id: null | string;
      audit_block_hash: string;
      /** Format: date-time */
      decided_at_utc: string;
    };
    Platform_StudyLockEnforcementResult: {
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      is_locked: boolean;
      write_allowed: boolean;
      error_code: null | string;
      message: string;
      signature_receipt_id: null | string;
      /** Format: date-time */
      locked_at_utc: null | string;
    };
    Platform_StudyLockRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      signer_display_name: null | string;
      reason_for_change: string;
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
  AssureListCtq: {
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
          "application/json": components["schemas"]["Platform_CtqFactorSummary"][];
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
  AssureRegisterCtq: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CtqFactorRegistration"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_CtqFactorSummary"];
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
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AssureListCapas: {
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
          "application/json": components["schemas"]["Platform_AssureCapaSummary"][];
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
  AssureOpenCapa: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_AssureCapaRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_AssureCapaSummary"];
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
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AssureCloseCapa: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        capaId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CloseCapaRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_AssureCapaSummary"];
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
    };
  };
  AssureEvaluateLockReadiness: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_LockReadinessRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_LockReadinessSnapshot"];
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
  AssureLockStudy: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_StudyLockRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_StudyLockEnforcementResult"];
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
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  AssureAssembleInspectionBinder: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_InspectionBinderRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_InspectionBinderSummary"];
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
  AssureListInspectionBinders: {
    parameters: {
      query: {
        studyKey: string;
        page?: number | string;
        pageSize?: number | string;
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
          "application/json": components["schemas"]["Platform_InspectionBinderListPage"];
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
  AssureGetInspectionBinder: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        binderId: string;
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
          "application/json": components["schemas"]["Platform_InspectionBinderDetail"];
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
  AssureDownloadInspectionBinder: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        binderId: string;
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
  AssureVerifyInspectionBinder: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        binderId: string;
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
          "application/json": components["schemas"]["Platform_InspectionBinderVerificationResult"];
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
  AssureGetInspectionBinderProofs: {
    parameters: {
      query?: {
        page?: number | string;
        pageSize?: number | string;
      };
      header?: never;
      path: {
        binderId: string;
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
          "application/json": components["schemas"]["Platform_InspectionBinderMerkleProofPage"];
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
  AssureGetBinderProofs: {
    parameters: {
      query?: {
        page?: number | string;
        pageSize?: number | string;
      };
      header?: never;
      path: {
        binderId: string;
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
          "application/json": components["schemas"]["Platform_InspectionBinderMerkleProofPage"];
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
  AssureListReleaseDispositions: {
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
          "application/json": components["schemas"]["Platform_ReleaseDispositionSummary"][];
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
  AssureRecordReleaseDisposition: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_ReleaseDispositionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_ReleaseDispositionSummary"];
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
  AssureListKriPolicies: {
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
          "application/json": components["schemas"]["Platform_KriPolicySummary"][];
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
  AssureCreateKriPolicy: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_KriPolicyRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_KriPolicySummary"];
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
  AssureListKriMeasureMappings: {
    parameters: {
      query: {
        studyKey: string;
        policyId?: string;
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
          "application/json": components["schemas"]["Platform_KriMeasureMappingSummary"][];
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
  AssureCreateKriMeasureMapping: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_KriMeasureMappingRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_KriMeasureMappingSummary"];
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
  AssureListKriSignalEvaluations: {
    parameters: {
      query: {
        studyKey: string;
        policyId?: string;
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
          "application/json": components["schemas"]["Platform_KriSignalEvaluationSummary"][];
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
  AssureEvaluateKriSignals: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_KriSignalEvaluationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_KriSignalEvaluationSummary"];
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
  AssureListKriSignalReviews: {
    parameters: {
      query: {
        studyKey: string;
      };
      header?: never;
      path: {
        evaluationId: string;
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
          "application/json": components["schemas"]["Platform_KriSignalReviewSummary"][];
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
  AssureRecordKriSignalReview: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        evaluationId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_KriSignalReviewRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_KriSignalReviewSummary"];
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
}
