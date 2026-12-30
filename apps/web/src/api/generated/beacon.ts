/**
 * Generated from docs/openapi/beacon_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/beacon/studies/{studyKey}/templates": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          locale?: string;
        };
        header?: never;
        path: {
          studyKey: string;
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
            "application/json": components["schemas"]["Platform_ConsentTemplateSummary"][];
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
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          studyKey: string;
        };
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Platform_ConsentTemplateSummary"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Platform_ConsentTemplateSummary"];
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
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/reconsent": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          studyKey: string;
          participantKey: string;
        };
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Platform_RequireReconsentRequest"];
        };
      };
      responses: {
        /** @description No Content */
        204: {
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
      };
    };
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/revoke-eligibility": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          studyKey: string;
          participantKey: string;
        };
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Platform_ReasonRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Platform_ParticipantEligibilityStatus"];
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
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/eligibility": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          studyKey: string;
          participantKey: string;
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
            "application/json": components["schemas"]["Platform_ParticipantEligibilityStatus"];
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
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/studies/{studyKey}/epro/submissions": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query: {
          participantKey: string;
          limit?: number | string;
          cursor?: string;
        };
        header?: never;
        path: {
          studyKey: string;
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
            "application/json": components["schemas"]["Platform_BeaconEproSubmissionSummary"][];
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
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/studies/{studyKey}/epro/quarantined": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          participantKey?: string;
          limit?: number | string;
          cursor?: string;
        };
        header?: never;
        path: {
          studyKey: string;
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
            "application/json": components["schemas"]["Platform_BeaconEproQuarantineSummary"][];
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
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/studies/{studyKey}/epro/defeated": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          participantKey?: string;
          limit?: number | string;
          cursor?: string;
        };
        header?: never;
        path: {
          studyKey: string;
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
            "application/json": components["schemas"]["Platform_BeaconEproDefeatedSummary"][];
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
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/consent/liveness-fallback": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: {
      parameters: {
        query?: never;
        header?: never;
        path: {
          studyKey: string;
          participantKey: string;
        };
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Platform_CoordinatorFallbackBody"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Platform_ParticipantLivenessVerificationOutcome"];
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
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/subjects": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["BeaconListSubjects"];
    put?: never;
    post: operations["BeaconCreateSubject"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/subjects/{subjectId}/consent": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BeaconRecordConsentLegacy"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/subjects/{subjectId}/consents": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BeaconRecordConsent"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/subjects/{subjectId}/state": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch: operations["BeaconUpdateSubjectState"];
    trace?: never;
  };
  "/api/v1/beacon/subjects/{subjectId}/site": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch: operations["BeaconAssignSubjectSite"];
    trace?: never;
  };
  "/api/v1/beacon/subjects/counts": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["BeaconGetSubjectCounts"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/subjects/{subjectId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["BeaconGetSubjectDetail"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/subjects/{subjectId}/demographics": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put: operations["BeaconUpdateDemographics"];
    post?: never;
    delete: operations["BeaconDeleteDemographics"];
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/subjects/{subjectId}/demographics/reveal": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BeaconRevealDemographics"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/amendments/reconsent": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BeaconAmendmentReconsent"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/studies/{studyKey}/consent-disclosures/evaluate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BeaconEvaluateConsentDisclosure"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/beacon/studies/{studyKey}/consent-disclosures/audit": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["BeaconQueryConsentDisclosureAudit"];
    put?: never;
    post?: never;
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
    Platform_BeaconEproDefeatedSummary: {
      /** Format: uuid */
      id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      diary_id: string;
      idempotency_key: string;
      /** Format: uuid */
      winning_submission_id: string;
      /** Format: date-time */
      device_timestamp_utc: string;
      status: string;
      /** Format: date-time */
      created_at_utc: string;
    };
    Platform_BeaconEproQuarantineSummary: {
      /** Format: uuid */
      id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      diary_id: string;
      idempotency_key: string;
      /** Format: date-time */
      device_timestamp_utc: string;
      validation_errors_json: string;
      status: string;
      /** Format: date-time */
      updated_at_utc: string;
    };
    Platform_BeaconEproSubmissionSummary: {
      /** Format: uuid */
      id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      diary_id: string;
      idempotency_key: string;
      consent_revision: string;
      /** Format: date-time */
      device_timestamp_utc: string;
      /** Format: date-time */
      server_timestamp_utc: string;
      answers_json: string;
      sync_status: string;
    };
    Platform_ClinicalParticipantId: unknown;
    Platform_ClinicalTenantId: unknown;
    Platform_ConsentClause: {
      clause_id: string;
      title: string;
      text: string;
      /**
       * Format: int32
       * @default 1
       */
      version_index: number | string;
    };
    Platform_ConsentComprehensionQuestion: {
      id: string;
      text: string;
      options: string[];
    };
    Platform_ConsentDisclosureAuditRecord: {
      /** Format: uuid */
      decision_id: string;
      /** Format: uuid */
      audit_entry_id: string;
      tenant_id: components["schemas"]["Platform_ClinicalTenantId"];
      /** Format: uuid */
      study_key: string;
      /** Format: uuid */
      site_key: null | string;
      /** Format: uuid */
      participant_key: string;
      actor_id: string;
      delegated_client_id: null | string;
      recipient_id: string;
      outcome: components["schemas"]["Platform_ConsentDisclosureOutcome"];
      policy_context: components["schemas"]["Platform_ConsentDisclosurePolicyContext"];
      reason_for_change: string;
      /** Format: date-time */
      evaluated_at_utc: string;
      predecessor_hash: string;
      block_hash: string;
    };
    Platform_ConsentDisclosureOutcome: number;
    Platform_ConsentDisclosurePolicyContext: {
      policy_id: string;
      policy_version: string;
      purpose_of_use: string;
      consent_directive_id?: null | string;
      data_categories?: null | string[];
      denial_code?: null | string;
    };
    Platform_ConsentTemplateSummary: {
      template_code: string;
      consent_revision: string;
      locale: string;
      protocol_version: string;
      document_digest_sha256: string;
      /** Format: int32 */
      minimum_comprehension_score: number | string;
      requires_reconsent: boolean;
      /** Format: date-time */
      published_at_utc: string;
      comprehension_answer_key?: null | {
        [key: string]: string;
      };
      template_title?: null | string;
      clauses?: null | components["schemas"]["Platform_ConsentClause"][];
      comprehension_questions?:
        null | components["schemas"]["Platform_ConsentComprehensionQuestion"][];
      change_summary?: null | string;
    };
    Platform_CoordinatorFallbackBody: {
      /** Format: uuid */
      site_key: string;
      reason: string;
      /** Format: uuid */
      tenant_key?: null | string;
    };
    Platform_DemographicsPayload: {
      name: null | string;
      birthdate: null | string;
      gender: null | string;
      race: null | string;
    };
    Platform_DisclosureAuditResponse: {
      items: components["schemas"]["Platform_ConsentDisclosureAuditRecord"][];
    };
    Platform_EvaluateConsentDisclosureRequest: {
      /** Format: uuid */
      participant_key: string;
      /** Format: uuid */
      site_key: null | string;
      recipient_id: string;
      policy_id: string;
      policy_version: string;
      purpose_of_use: string;
      reason_for_change: string;
      data_categories?: null | string[];
      delegated_client_id?: null | string;
    };
    Platform_ParticipantEligibilityStatus: {
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      is_eligible: boolean;
      has_active_consent: boolean;
      is_withdrawn: boolean;
      active_consent_revision: null | string;
      pending_reconsent_revisions: string[];
      /** Format: int32 */
      prior_signed_evidence_count: number | string;
    };
    Platform_ParticipantLivenessVerificationOutcome: {
      is_live: boolean;
      /** Format: double */
      anti_spoof_score: number | string;
      liveness_token: null | string;
      /** Format: date-time */
      expires_at_utc: null | string;
      status: string;
      failure_code?: null | string;
      failure_detail?: null | string;
    };
    Platform_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    Platform_ProtocolVersionPayload: unknown;
    Platform_ReasonRequest: {
      reason: string;
    };
    Platform_RequireReconsentRequest: {
      template_code: string;
      required_revision: string;
      reason: string;
    };
    Platform_SubjectConsentRequest: {
      protocol_version: components["schemas"]["Platform_ProtocolVersionPayload"];
      icf_signed: boolean;
      /** Format: date-time */
      icf_signed_date?: null | string;
      /** @default false */
      requires_reconsent: boolean;
      /** @default false */
      is_paper_override: boolean;
    };
    Platform_SubjectConsentResponse: unknown;
    Platform_SubjectCreateRequest: unknown;
    Platform_SubjectDemographicsRevealResponse: {
      /** Format: uuid */
      subject_id: string;
      subject_key: string;
      study_key: string;
      site_key: null | string;
      demographics: Record<string, never>;
      disclosed_fields: string[];
      /** Format: date-time */
      revealed_at: string;
    };
    Platform_SubjectDemographicsUpdateRequest: {
      demographics:
        null | components["schemas"]["Platform_DemographicsPayload"];
      strat_factors: null | Record<string, never>;
    };
    Platform_SubjectReconsentRequest: unknown;
    Platform_SubjectSiteAssignmentRequest: unknown;
    Platform_SubjectStateUpdateRequest: {
      status: null | string;
      state: null | string;
      target?: null | string;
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
  BeaconListSubjects: {
    parameters: {
      query?: {
        study_id?: string;
        study_key?: string;
        site_id?: string;
        site_key?: string;
        status?: string;
        limit?: number | string;
        offset?: number | string;
        q?: string;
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
        content?: never;
      };
    };
  };
  BeaconCreateSubject: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SubjectCreateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  BeaconRecordConsentLegacy: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        subjectId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SubjectConsentRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SubjectConsentResponse"];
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
    };
  };
  BeaconRecordConsent: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        subjectId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SubjectConsentRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SubjectConsentResponse"];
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
    };
  };
  BeaconUpdateSubjectState: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        subjectId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SubjectStateUpdateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  BeaconAssignSubjectSite: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        subjectId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SubjectSiteAssignmentRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  BeaconGetSubjectCounts: {
    parameters: {
      query?: {
        study_id?: string;
        study_key?: string;
        site_id?: string;
        site_key?: string;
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
        content?: never;
      };
    };
  };
  BeaconGetSubjectDetail: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        subjectId: string;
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
    };
  };
  BeaconUpdateDemographics: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        subjectId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SubjectDemographicsUpdateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  BeaconDeleteDemographics: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        subjectId: string;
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
    };
  };
  BeaconRevealDemographics: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        subjectId: string;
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
          "application/json": components["schemas"]["Platform_SubjectDemographicsRevealResponse"];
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
    };
  };
  BeaconAmendmentReconsent: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SubjectReconsentRequest"];
      };
    };
    responses: {
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_ProblemDetails"];
        };
      };
    };
  };
  BeaconEvaluateConsentDisclosure: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyKey: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_EvaluateConsentDisclosureRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_ConsentDisclosureAuditRecord"];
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
  BeaconQueryConsentDisclosureAudit: {
    parameters: {
      query?: {
        siteKey?: string;
        participantKey?: string;
        from?: string;
        to?: string;
        limit?: number | string;
      };
      header?: never;
      path: {
        studyKey: string;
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
          "application/json": components["schemas"]["Platform_DisclosureAuditResponse"];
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
    };
  };
}
