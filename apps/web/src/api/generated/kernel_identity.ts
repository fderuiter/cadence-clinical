/**
 * Generated from docs/openapi/kernel_identity_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/kernel/identifier-types": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists active configurable patient identifier types for the caller's tenant. */
    get: operations["KernelListIdentifierTypes"];
    put?: never;
    /** Configures or updates a tenant-scoped patient identifier type validation and uniqueness policy (identifier_type.configure). */
    post: operations["KernelConfigureIdentifierType"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/patients": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Registers a new patient with vault-sealed direct identifiers and blind-indexed search tokens (patient.register). */
    post: operations["KernelRegisterPatient"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/patients/{participantId}/preferred-identifier": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    /** Promotes one active patient identifier to preferred while demoting any prior preferred identifier (patient.identifier.manage). */
    put: operations["KernelSetPreferredPatientIdentifier"];
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/patients/{participantId}/identifiers/{identifierId}/withdraw": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Withdraws (voids) an active patient identifier with an audited reason, releasing its uniqueness slot (patient.identifier.withdraw). */
    post: operations["KernelWithdrawPatientIdentifier"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/patients/consolidate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Consolidates a duplicate patient record into a surviving patient record while preserving moved-record provenance (patient.consolidate). */
    post: operations["KernelConsolidateDuplicatePatients"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/patients/{participantId}/reveal": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Audits and reveals a single patient's direct display name and active identifier values (identity.person.reveal). */
    post: operations["KernelRevealPatientIdentity"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/patients/search": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Searches active patients by blind-indexed name tokens or identifier values with INodeVisibility filtering before counting/pagination and returns pseudonymous candidates (patient.search). */
    get: operations["KernelSearchPatients"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/identity-vault/residency": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Evaluates whether the caller's tenant data residency matches this deployment's active IdentityVault region. */
    get: operations["KernelGetIdentityResidency"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/identity-vault/persons/{personId}/erase": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Crypto-shreds a person's direct identifiers after verifying fail-closed legal-hold clearance (identity.erase.person). */
    post: operations["KernelErasePersonIdentity"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/identity-vault/participants/{participantId}/erase": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Crypto-shreds a participant's site-local identifier after verifying fail-closed legal-hold clearance (identity.erase.site_local). */
    post: operations["KernelEraseSiteLocalIdentity"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/identity-vault/links": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Links a study participant to a person across studies within approved jurisdictional residency (identity.link.cross_study). */
    post: operations["KernelLinkParticipantToPerson"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/identity-vault/persons/{personId}/links/reveal": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Audits and reveals a person's cross-study linked participants, rejecting replayed idempotency keys (identity.reveal.links). */
    post: operations["KernelRevealPersonLinks"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/privacy/inventory": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists tenant-scoped GDPR/HIPAA personal-field inventory entries. */
    get: operations["KernelListPersonalFieldInventory"];
    put?: never;
    /** Registers or updates a tenant-scoped GDPR/HIPAA personal-field inventory entry (privacy.inventory.manage). */
    post: operations["KernelRegisterPersonalFieldInventory"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/privacy/dispositions": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Creates a tenant-scoped DSAR privacy disposition workflow record (privacy.disposition.manage). */
    post: operations["KernelCreatePrivacyDisposition"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/privacy/dispositions/{dispositionId}/complete": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Completes or refuses a DSAR privacy disposition with fail-closed legal-hold enforcement and a SHA-256 verification receipt (privacy.disposition.approve). */
    post: operations["KernelCompletePrivacyDisposition"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/privacy/dispositions/{dispositionId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Retrieves a tenant-scoped DSAR privacy disposition record and its immutable verification receipt. */
    get: operations["KernelGetPrivacyDisposition"];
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
    /** @description Check-digit verification algorithm configured on an identifier type policy (`WORK-FEAT-740`). */
    Kernel_CheckDigitAlgorithm: number;
    /** @description Lifecycle state machine for a DSAR disposition. */
    Kernel_DsarDispositionStatus: number;
    /**
     * @description Distinguishes whether a terminal DSAR disposition receipt attests automated vault execution
     *     (e.g., crypto-shredding) or privacy-officer-attested out-of-band fulfillment performed outside
     *     the IdentityVault (e.g., delivering an access/portability export or rectifying records).
     */
    Kernel_DsarFulfillmentMode: number;
    /** @description Jurisdictional framework governing a DSAR disposition. */
    Kernel_DsarJurisdictionalFramework: number;
    /** @description Legal-hold evaluation status recorded on a DSAR disposition. */
    Kernel_DsarLegalHoldStatus: number;
    /** @description DSAR request types supported by `identity_vault.privacy_dispositions`. */
    Kernel_DsarRequestType: number;
    /** @description Subject reference kind for a DSAR disposition. */
    Kernel_DsarSubjectKind: number;
    /** @description Read model of a configured tenant identifier type policy. */
    Kernel_IdentifierTypePolicyView: {
      /** Format: uuid */
      id: string;
      tenant_id: components["schemas"]["Kernel_TenantId"];
      code: string;
      display_name: string;
      regex_pattern: null | string;
      check_digit_algorithm: components["schemas"]["Kernel_CheckDigitAlgorithm"];
      uniqueness_scope: components["schemas"]["Kernel_IdentifierUniquenessScope"];
      /** Format: int32 */
      min_search_length: number | string;
      is_required_for_registration: boolean;
      is_active: boolean;
    };
    /** @description Uniqueness enforcement scope for active values of an identifier type (`WORK-FEAT-741`). */
    Kernel_IdentifierUniquenessScope: number;
    Kernel_KernelCompletePrivacyDispositionRequest: {
      outcome_status: string;
      outcome_notes?: null | string;
      reason?: null | string;
    };
    Kernel_KernelConfigureIdentifierTypeRequest: {
      /** Format: uuid */
      identifier_type_id: null | string;
      code: string;
      display_name: string;
      regex_pattern: null | string;
      check_digit_algorithm: null | string;
      uniqueness_scope: null | string;
      /** Format: int32 */
      min_search_length: null | number | string;
      is_required_for_registration: null | boolean;
      is_active: null | boolean;
      reason: null | string;
    };
    Kernel_KernelConsolidatePatientsRequest: {
      /** Format: uuid */
      surviving_participant_id: string;
      /** Format: uuid */
      duplicate_participant_id: string;
      reason: null | string;
    };
    Kernel_KernelCreatePrivacyDispositionRequest: {
      request_type: string;
      subject_kind: string;
      /** Format: uuid */
      subject_id: string;
      jurisdictional_framework: string;
      /** Format: uuid */
      disposition_id?: null | string;
      reason?: null | string;
    };
    Kernel_KernelEraseIdentityRequest: {
      reason?: null | string;
    };
    Kernel_KernelEraseIdentityResponse: {
      /** Format: uuid */
      subject_id: string;
      layer: string;
      erased: boolean;
    };
    Kernel_KernelIdentifierTypeListResponse: {
      items: components["schemas"]["Kernel_IdentifierTypePolicyView"][];
    };
    Kernel_KernelIdentityResidencyResponse: {
      /** Format: uuid */
      tenant_id: string;
      tenant_residency: null | string;
      vault_region: null | string;
      is_allowed: boolean;
      reason: null | string;
    };
    Kernel_KernelLinkParticipantRequest: {
      /** Format: uuid */
      participant_id: string;
      /** Format: uuid */
      person_id: string;
      reason?: null | string;
    };
    Kernel_KernelLinkParticipantResponse: {
      /** Format: uuid */
      participant_id: string;
      /** Format: uuid */
      person_id: string;
    };
    Kernel_KernelPatientIdentifierRequest: {
      /** Format: uuid */
      identifier_type_id: string;
      value: string;
      /** Format: uuid */
      location_id: null | string;
      is_preferred: boolean;
    };
    Kernel_KernelPatientIdentifierSummary: {
      /** Format: uuid */
      identifier_id: string;
      /** Format: uuid */
      identifier_type_id: string;
      identifier_type_code: string;
      identifier_type_name: string;
      /** Format: uuid */
      location_id: null | string;
      is_preferred: boolean;
      value: null | string;
    };
    Kernel_KernelPatientSearchCandidate: {
      /** Format: uuid */
      participant_id: string;
      participant_ref: string;
      display_name: null | string;
      preferred_identifier:
        null | components["schemas"]["Kernel_KernelPatientIdentifierSummary"];
      /** Format: int32 */
      active_identifier_count: number | string;
    };
    Kernel_KernelPatientSearchResponse: {
      items: components["schemas"]["Kernel_KernelPatientSearchCandidate"][];
      /** Format: int32 */
      total_distinct_patients: number | string;
      /** Format: int32 */
      limit: number | string;
      identity_revealed: boolean;
    };
    Kernel_KernelPersonalFieldInventoryListResponse: {
      entries: components["schemas"]["Kernel_PersonalFieldInventoryEntry"][];
    };
    Kernel_KernelRegisterPatientRequest: {
      /** Format: uuid */
      participant_id: null | string;
      given_name: string;
      family_name: string;
      /** Format: date */
      birth_date: null | string;
      email: null | string;
      phone: null | string;
      identifiers: components["schemas"]["Kernel_KernelPatientIdentifierRequest"][];
      reason: null | string;
    };
    Kernel_KernelRegisterPersonalFieldInventoryRequest: {
      field_key: string;
      data_domain: string;
      processing_purpose: string;
      regulatory_regime: string;
      gdpr_lawful_basis: null | string;
      hipaa_authorization_ref: null | string;
      retention_period: string;
      retention_trigger: string;
      required_access_capability: string;
      disposition_method: string;
      /** Format: uuid */
      entry_id?: null | string;
      reason?: null | string;
    };
    Kernel_KernelRevealedPatientIdentityResponse: {
      /** Format: uuid */
      participant_id: string;
      participant_ref: string;
      display_name: null | string;
      identifiers: components["schemas"]["Kernel_KernelPatientIdentifierSummary"][];
      /** Format: date-time */
      revealed_at: string;
    };
    Kernel_KernelRevealedPersonLinksResponse: {
      /** Format: uuid */
      person_id: string;
      participant_ids: string[];
      /** Format: date-time */
      revealed_at_utc: string;
    };
    Kernel_KernelRevealPatientIdentityRequest: {
      reason: null | string;
    };
    Kernel_KernelRevealPersonLinksRequest: {
      reason?: null | string;
    };
    Kernel_KernelSetPreferredIdentifierRequest: {
      /** Format: uuid */
      identifier_id: string;
      reason: null | string;
    };
    Kernel_KernelWithdrawIdentifierRequest: {
      reason: null | string;
    };
    /** @description Strongly-typed UUIDv7 identifier for a Participant (pseudonymous clinical trial subject across EDC, eCOA, RTSM). */
    Kernel_ParticipantId: string;
    /** @description Outcome of consolidating a duplicate patient into a survivor via the kernel command pipeline. */
    Kernel_PatientConsolidationResult: {
      survivor_id: components["schemas"]["Kernel_ParticipantId"];
      duplicate_id: components["schemas"]["Kernel_ParticipantId"];
      /** Format: int32 */
      moved_link_count: number | string;
    };
    /** @description A tenant-scoped GDPR/HIPAA personal-field inventory entry stored in `identity_vault.personal_field_inventory`. */
    Kernel_PersonalFieldInventoryEntry: {
      /** Format: uuid */
      id: string;
      tenant_id: components["schemas"]["Kernel_TenantId"];
      field_key: string;
      data_domain: string;
      processing_purpose: string;
      regulatory_regime: string;
      gdpr_lawful_basis: null | string;
      hipaa_authorization_ref: null | string;
      retention_period: string;
      retention_trigger: string;
      required_access_capability: string;
      disposition_method: string;
      /** Format: int32 */
      version_index: number | string;
      recorded_by: string;
      /** Format: date-time */
      recorded_at_utc: string;
    };
    /** @description Immutable tamper-evident receipt emitted when a DSAR disposition reaches a terminal state. */
    Kernel_PrivacyDispositionReceipt: {
      verification_digest: string;
      /** Format: date-time */
      completed_at_utc: string;
      completed_by: string;
      linked_audit_event_id: string;
      outcome_notes: null | string;
      fulfillment_mode: components["schemas"]["Kernel_DsarFulfillmentMode"];
    };
    /** @description A tenant-scoped DSAR disposition record stored in `identity_vault.privacy_dispositions`. */
    Kernel_PrivacyDispositionRecord: {
      /** Format: uuid */
      id: string;
      tenant_id: components["schemas"]["Kernel_TenantId"];
      request_type: components["schemas"]["Kernel_DsarRequestType"];
      subject_kind: components["schemas"]["Kernel_DsarSubjectKind"];
      /** Format: uuid */
      subject_id: string;
      jurisdictional_framework: components["schemas"]["Kernel_DsarJurisdictionalFramework"];
      legal_hold_status: components["schemas"]["Kernel_DsarLegalHoldStatus"];
      status: components["schemas"]["Kernel_DsarDispositionStatus"];
      requested_by: string;
      /** Format: date-time */
      requested_at_utc: string;
      receipt: null | components["schemas"]["Kernel_PrivacyDispositionReceipt"];
    };
    Kernel_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    /** @description Metadata of a registered patient identifier returned to authorized callers. */
    Kernel_RegisteredPatientIdentifier: {
      /** Format: uuid */
      identifier_id: string;
      /** Format: uuid */
      identifier_type_id: string;
      identifier_type_code: string;
      /** Format: uuid */
      location_id: null | string;
      is_preferred: boolean;
      is_voided: boolean;
    };
    /** @description Result of registering a new patient identity (`WORK-FEAT-739`). */
    Kernel_RegisteredPatientIdentity: {
      participant_id: components["schemas"]["Kernel_ParticipantId"];
      /** Format: uuid */
      preferred_identifier_id: null | string;
      identifiers: components["schemas"]["Kernel_RegisteredPatientIdentifier"][];
    };
    /** @description Strongly-typed UUIDv7 identifier for a Tenant (isolation and customer contractual boundary). */
    Kernel_TenantId: string;
  };
  responses: never;
  parameters: never;
  requestBodies: never;
  headers: never;
  pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
  KernelListIdentifierTypes: {
    parameters: {
      query?: never;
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
          "application/json": components["schemas"]["Kernel_KernelIdentifierTypeListResponse"];
        };
      };
    };
  };
  KernelConfigureIdentifierType: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelConfigureIdentifierTypeRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_IdentifierTypePolicyView"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.PatientIdentity.IdentifierTypeCodeRequired`, `K.PatientIdentity.IdentifierTypeMinSearchLengthInvalid`, `K.PatientIdentity.IdentifierTypeNameRequired`, `K.PatientIdentity.IdentifierTypeRegexInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelRegisterPatient: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelRegisterPatientRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_RegisteredPatientIdentity"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.IdentityVault.ResidencyMismatch`, `K.PatientIdentity.DuplicateIdentifier`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.IdentityVault.DetailsInvalid`, `K.IdentityVault.DetailsRequired`, `K.PatientIdentity.IdentifierRequired`, `K.PatientIdentity.IdentifierTypeUnknown`, `K.PatientIdentity.IdentifierValueInvalid`, `K.PatientIdentity.LocationRequiredForScopedIdentifier`, `K.PatientIdentity.MultiplePreferredIdentifiers`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelSetPreferredPatientIdentifier: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        participantId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelSetPreferredIdentifierRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_RegisteredPatientIdentifier"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.PatientIdentity.IdentifierNotFound`, `K.PatientIdentity.PatientNotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelWithdrawPatientIdentifier: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        participantId: string;
        identifierId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelWithdrawIdentifierRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_RegisteredPatientIdentifier"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.PatientIdentity.IdentifierNotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.PatientIdentity.WithdrawalReasonRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelConsolidateDuplicatePatients: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelConsolidatePatientsRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_PatientConsolidationResult"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.PatientIdentity.PatientNotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.PatientIdentity.ConsolidationCycleForbidden`, `K.PatientIdentity.DuplicateAlreadyVoided`, `K.PatientIdentity.SurvivorNotActive`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.PatientIdentity.SelfConsolidationForbidden`, `K.PatientIdentity.WithdrawalReasonRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelRevealPatientIdentity: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        participantId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelRevealPatientIdentityRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelRevealedPatientIdentityResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Identity.TenantUnknown`, `K.IdentityVault.NotRecorded`, `K.PatientIdentity.PatientNotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.IdentityVault.Erased`, `K.IdentityVault.ResidencyMismatch`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelSearchPatients: {
    parameters: {
      query?: {
        q?: string;
        identifierType?: string;
        locationId?: string;
        limit?: number | string;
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
          "application/json": components["schemas"]["Kernel_KernelPatientSearchResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelGetIdentityResidency: {
    parameters: {
      query?: never;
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
          "application/json": components["schemas"]["Kernel_KernelIdentityResidencyResponse"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelErasePersonIdentity: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        personId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelEraseIdentityRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelEraseIdentityResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.IdentityVault.NotRecorded`, `K.IdentityVault.SubjectUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.IdentityVault.Erased`, `K.LegalHold.DispositionBlocked`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Service Unavailable. Kernel errors: `K.LegalHold.StateUnconfirmed`. */
      503: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelEraseSiteLocalIdentity: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        participantId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelEraseIdentityRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelEraseIdentityResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.IdentityVault.NotRecorded`, `K.IdentityVault.SubjectUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.IdentityVault.Erased`, `K.LegalHold.DispositionBlocked`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Service Unavailable. Kernel errors: `K.LegalHold.StateUnconfirmed`. */
      503: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelLinkParticipantToPerson: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelLinkParticipantRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelLinkParticipantResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Identity.TenantUnknown`, `K.IdentityVault.SubjectUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.IdentityVault.AlreadyLinked`, `K.IdentityVault.Erased`, `K.IdentityVault.ResidencyMismatch`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelRevealPersonLinks: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        personId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelRevealPersonLinksRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelRevealedPersonLinksResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Identity.TenantUnknown`, `K.IdentityVault.SubjectUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.IdentityVault.ResidencyMismatch`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelListPersonalFieldInventory: {
    parameters: {
      query?: {
        data_domain?: string;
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
          "application/json": components["schemas"]["Kernel_KernelPersonalFieldInventoryListResponse"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelRegisterPersonalFieldInventory: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelRegisterPersonalFieldInventoryRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_PersonalFieldInventoryEntry"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Privacy.FieldInventoryInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelCreatePrivacyDisposition: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelCreatePrivacyDispositionRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_PrivacyDispositionRecord"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.IdentityVault.SubjectUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Privacy.DispositionAlreadyExists`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Privacy.DispositionInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelCompletePrivacyDisposition: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        dispositionId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelCompletePrivacyDispositionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_PrivacyDispositionRecord"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Identity.TenantUnknown`, `K.IdentityVault.NotRecorded`, `K.IdentityVault.SubjectUnknown`, `K.Privacy.DispositionNotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.IdentityVault.Erased`, `K.IdentityVault.ResidencyMismatch`, `K.LegalHold.DispositionBlocked`, `K.Privacy.DispositionAlreadyTerminal`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Privacy.DispositionInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Service Unavailable. Kernel errors: `K.LegalHold.StateUnconfirmed`. */
      503: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelGetPrivacyDisposition: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        dispositionId: string;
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
          "application/json": components["schemas"]["Kernel_PrivacyDispositionRecord"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
}
