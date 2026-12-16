/**
 * Generated from docs/openapi/vigil_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/safety-cases": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["VigilRegisterSafetyCase"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/safety-cases/{caseId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["VigilGetSafetyCase"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/safety-cases/{caseId}/reconciliation": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["VigilReconcileSae"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec/dossiers": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["VigilRegisterCecDossier"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec/dossiers/{dossierId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["VigilGetCecDossier"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec/dossiers/{dossierId}/chair-adjudicate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["VigilChairAdjudicateDossier"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/vigil/cec/dossiers/{id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["VigilGetCecDossierDirect"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/vigil/cec/dossiers/{id}/chair-adjudicate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["VigilChairAdjudicateDossierDirect"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/vigil/icsr/render": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["VigilRenderIcsrReport"];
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
    Platform_CecDetermination: {
      final_classification: string;
      final_subtype: null | string;
      /** Format: date */
      final_onset_date: string;
      rationale: string;
      signer_id: string;
      signing_intent: string;
      /** Format: date-time */
      signed_at_utc: string;
      record_digest: string;
    };
    Platform_CecDossierSummary: {
      dossier_id: string;
      masked_subject_code: string;
      reported_term: string;
      /** Format: date */
      reported_onset_date: string;
      workflow_status: string;
      /** Format: int64 */
      version_index: number | string;
      determination: null | components["schemas"]["Platform_CecDetermination"];
    };
    Platform_ChairAdjudication: {
      final_classification: string;
      final_subtype: null | string;
      /** Format: date */
      final_onset_date: string;
      rationale: string;
      signing_intent: string;
      /** Format: int64 */
      expected_version_index: number | string;
    };
    Platform_ClinicalParticipantId: {
      /** Format: uuid */
      value?: string;
      is_empty?: boolean;
    };
    Platform_HttpValidationProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
      errors?: {
        [key: string]: string[];
      };
    };
    Platform_IcsrDrug: {
      drug_role: string;
      drug_name: string;
      active_substance_name?: null | string;
      dosage_text?: null | string;
      route_of_administration?: null | string;
      action_taken_with_drug?: null | string;
    };
    Platform_IcsrHeader: {
      batch_number: string;
      batch_sender_identifier: string;
      batch_receiver_identifier: string;
      batch_transmission_date: string;
      message_identifier: string;
      message_sender_identifier: string;
      message_receiver_identifier: string;
    };
    Platform_IcsrMeddraCoding: {
      version: string;
      llt_code: string;
    };
    Platform_IcsrOtherCaseIdentifier: {
      source: string;
      case_identifier: string;
    };
    Platform_IcsrPatient: {
      patient_id?: null | string;
      sex?: null | string;
      /** Format: int32 */
      age?: null | number | string;
      age_unit?: null | string;
      birth_date?: null | string;
    };
    Platform_IcsrPrimarySource: {
      qualification: string;
      country_code?: null | string;
      /** @default false */
      primary_for_regulatory_purposes: boolean;
    };
    Platform_IcsrReaction: {
      meddra_coding: components["schemas"]["Platform_IcsrMeddraCoding"];
      outcome: string;
      reaction_term?: null | string;
      reaction_term_language?: null | string;
      start_date?: null | string;
      end_date?: null | string;
      /** @default false */
      results_in_death: boolean;
      /** @default false */
      life_threatening: boolean;
      /** @default false */
      caused_or_prolonged_hospitalisation: boolean;
      /** @default false */
      disabling_incapacitating: boolean;
      /** @default false */
      congenital_anomaly_birth_defect: boolean;
      /** @default false */
      other_medically_important_condition: boolean;
    };
    Platform_IcsrReport: {
      header: components["schemas"]["Platform_IcsrHeader"];
      safety_report: components["schemas"]["Platform_IcsrSafetyReport"];
      primary_sources: components["schemas"]["Platform_IcsrPrimarySource"][];
      sender: components["schemas"]["Platform_IcsrSender"];
      patient: components["schemas"]["Platform_IcsrPatient"];
      reactions: components["schemas"]["Platform_IcsrReaction"][];
      drugs: components["schemas"]["Platform_IcsrDrug"][];
      narrative: string;
      study?: null | components["schemas"]["Platform_IcsrStudy"];
    };
    Platform_IcsrSafetyReport: {
      sender_safety_report_id: string;
      creation_date: string;
      report_type: string;
      first_received_date: string;
      most_recent_information_date: string;
      fulfils_local_criteria_for_expedited_report: null | boolean;
      worldwide_unique_case_id: string;
      first_sender: string;
      documents_held_by_sender?: null | string[];
      other_case_identifiers?:
        null | components["schemas"]["Platform_IcsrOtherCaseIdentifier"][];
    };
    Platform_IcsrSender: {
      sender_type: string;
      organisation?: null | string;
    };
    Platform_IcsrStudy: {
      study_type: string;
      sponsor_study_number?: null | string;
      study_name?: null | string;
    };
    Platform_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    Platform_ReconcileSae: {
      /** Format: uuid */
      folio_form_id: string;
      /** Format: int64 */
      expected_folio_revision: number | string;
      reason: string;
    };
    Platform_RegisterCecDossier: {
      dossier_id: string;
      /** Format: uuid */
      safety_case_id: string;
      masked_subject_code: string;
      reader_one_classification: string;
      reader_two_classification: string;
      reason: string;
    };
    Platform_RegisterSafetyCase: {
      event_code: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      reported_term: string;
      /** Format: date */
      onset_date: string;
      is_serious: boolean;
      reason: string;
    };
    Platform_SaeDiscrepancy: {
      field: string;
    };
    Platform_SaeReconciliationSummary: {
      /** Format: uuid */
      id: string;
      /** Format: uuid */
      safety_case_id: string;
      /** Format: uuid */
      folio_form_id: string;
      /** Format: int64 */
      folio_revision: number | string;
      comparison_version: string;
      discrepancies: components["schemas"]["Platform_SaeDiscrepancy"][];
    };
    Platform_SafetyCaseSummary: {
      /** Format: uuid */
      id: string;
      event_code: string;
      reported_term: string;
      /** Format: date */
      onset_date: string;
      is_serious: boolean;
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
  VigilRegisterSafetyCase: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyKey: string;
        siteKey: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RegisterSafetyCase"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SafetyCaseSummary"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  VigilGetSafetyCase: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyKey: string;
        siteKey: string;
        caseId: string;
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
          "application/json": components["schemas"]["Platform_SafetyCaseSummary"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  VigilReconcileSae: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyKey: string;
        siteKey: string;
        caseId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_ReconcileSae"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SaeReconciliationSummary"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  VigilRegisterCecDossier: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyKey: string;
        siteKey: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RegisterCecDossier"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_CecDossierSummary"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  VigilGetCecDossier: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyKey: string;
        siteKey: string;
        dossierId: string;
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
          "application/json": components["schemas"]["Platform_CecDossierSummary"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  VigilChairAdjudicateDossier: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyKey: string;
        siteKey: string;
        dossierId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_ChairAdjudication"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_CecDossierSummary"];
        };
      };
      /** @description Bad Request */
      400: {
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
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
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
  VigilGetCecDossierDirect: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        id: string;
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
          "application/json": components["schemas"]["Platform_CecDossierSummary"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
    };
  };
  VigilChairAdjudicateDossierDirect: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        id: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_ChairAdjudication"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_CecDossierSummary"];
        };
      };
      /** @description Bad Request */
      400: {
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
        content?: never;
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content?: never;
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
  VigilRenderIcsrReport: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_IcsrReport"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/xml": string;
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Platform_HttpValidationProblemDetails"];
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
      /** @description Internal Server Error */
      500: {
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
