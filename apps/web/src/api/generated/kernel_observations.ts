/**
 * Generated from docs/openapi/kernel_observations_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/kernel/observations/{observationRef}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** An observation with its revisions, the locks covering it, the assertions about it and its kernel audit entries. */
    get: operations["KernelGetObservation"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/observations": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Records an observation for the participant of an enrollment (observation.record). */
    post: operations["KernelRecordObservation"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/observations/{observationRef}/corrections": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Corrects an observation's value with the signed reason for change (observation.correct). */
    post: operations["KernelCorrectObservation"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/observations/{observationRef}/verifications": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Verifies the current revision of an observation against source with the signed reason for change (observation.verify). */
    post: operations["KernelVerifyObservation"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/observations/{observationRef}/reviews": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Records medical or source data review of the current revision of an observation with the signed reason for change (observation.review). */
    post: operations["KernelReviewObservation"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/observations/groups": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Atomically records a valueless observation group and its typed child members or nested groups (observation.record). */
    post: operations["KernelRecordObservationGroup"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/observations/{observationRef}/members": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists the descendant members and nested child groups of an observation group. */
    get: operations["KernelListObservationGroupMembers"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/observations/{observationRef}/history": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns the predecessor-only revision history of an observation, optionally anchored at revision N via @N or asOfRevision. */
    get: operations["KernelGetObservationHistory"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/assertions/{assertionRef}/retraction": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Retracts a verification, review, answer or query assertion with the signed reason for change (assertion.retract). */
    post: operations["KernelRetractAssertion"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/encounters/{encounterRef}/observations": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists observations associated with a persisted clinical encounter, filtered by caller visibility and blinding. */
    get: operations["KernelListEncounterObservations"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/enrollments/screen": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Registers a pseudonymous participant when needed and starts a screening enrollment at a study site (participant.screen). */
    post: operations["KernelScreenEnrollment"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/enrollments/{enrollmentId}/status": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Transitions an enrollment along EnrollmentTransitions and assigns a gap-free enrollment number on Enrolled (enrollment.change_status). */
    post: operations["KernelChangeEnrollmentStatus"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/enrollments/{enrollmentId}/withdraw": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Withdraws a participant from an active enrollment with a signed attestation (participant.withdraw). */
    post: operations["KernelWithdrawParticipant"];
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
    /**
     * @description Strongly-typed identifier for an Assertion (spec §8.2): a statement by an actor with authority about an observation,
     *     another assertion or a lock scope, such as Verified, Queried or Locked (ADR-2621).
     */
    Kernel_AssertionId: string;
    /**
     * @description What an Assertion states (spec §8.2). Assertions are append-only: a later assertion of the same kind retracts an
     *     earlier one, and nothing about the observation changes (ADR-2621).
     * @enum {unknown}
     */
    Kernel_AssertionKind:
      | "Verified"
      | "Reviewed"
      | "Queried"
      | "QueryAnswered"
      | "CodedAs"
      | "Adjudicated"
      | "Frozen"
      | "Locked";
    /** @description One assertion about an observation, or about another assertion about it (spec §8.2). */
    Kernel_AssertionView: {
      assertion_id: components["schemas"]["Kernel_AssertionId"];
      kind: components["schemas"]["Kernel_AssertionKind"];
      target: components["schemas"]["Kernel_NodeRef"];
      /** Format: int32 */
      revision: null | number | string;
      text: null | string;
      asserted_by: string;
      /** Format: date-time */
      asserted_at: string;
      reason_for_change: string;
      retracted_by: null | components["schemas"]["Kernel_AssertionId"];
      /** Format: date-time */
      retracted_at: null | string;
      /** @default false */
      masked: boolean;
    };
    /** @description Strongly-typed UUIDv7 identifier for an Attestation (21 CFR Part 11 electronic signature ceremony and audit manifest). */
    Kernel_AttestationId: string;
    /** @description One option in a collection item's governed codelist. */
    Kernel_CodelistOptionView: {
      /** @description The code recorded in string CodedValue.Code. */
      code: string;
      /** @description Human-readable label for the code. */
      display: string;
      /** @description Optional standards submission value (for example CDISC CT submission value). */
      submission_value?: null | string;
    };
    /** @description Strongly-typed UUIDv7 identifier for an immutable, checksum-verified release of a code system in the Concept Registry. */
    Kernel_CodeSystemVersionId: string;
    /** @enum {unknown} */
    Kernel_DateTimePrecision:
      "Year" | "Month" | "Day" | "Minute" | "Second" | null;
    Kernel_KernelAssertionStateResponse: {
      ref: string;
      kind: string;
      target: string;
      /** Format: int32 */
      revision: null | number | string;
      retracts: null | string;
      /** Format: date-time */
      asserted_at: string;
      asserted_by: string;
    };
    Kernel_KernelChangeEnrollmentStatusRequest: {
      status: string;
      /** Format: date-time */
      effective_at: string;
      time_zone?: null | string;
    };
    Kernel_KernelCorrectObservationRequest: {
      enrollment_ref: string;
      value: null | components["schemas"]["Kernel_ObservationValue"];
      /** Format: int64 */
      expected_version: number | string;
    };
    Kernel_KernelEncounterObservationItemResponse: {
      ref: null | string;
      enrollment_ref: string;
      participant_ref: string;
      concept: string;
      value: components["schemas"]["Kernel_ObservationValue"];
      /** Format: date-time */
      observed_at: string;
      /** Format: int64 */
      version: number | string;
      /** Format: int32 */
      revision: number | string;
      is_group: boolean;
      parent_group_ref: null | string;
      /** Format: int16 */
      observed_offset_minutes?: null | number | string;
      observed_time_zone?: null | string;
    };
    Kernel_KernelEncounterObservationsResponse: {
      encounter: components["schemas"]["Kernel_KernelObservationEncounterSummaryResponse"];
      items: components["schemas"]["Kernel_KernelEncounterObservationItemResponse"][];
      /** Format: int32 */
      total_count: number | string;
    };
    Kernel_KernelEnrollmentStateResponse: {
      ref: string;
      /** Format: uuid */
      enrollment_id: string;
      /** Format: uuid */
      participant_id: string;
      /** Format: uuid */
      study_id: string;
      /** Format: uuid */
      study_site_id: string;
      subject_code: string;
      enrollment_status: string;
      /** Format: date-time */
      status_since: string;
      /** Format: int32 */
      enrollment_number: null | number | string;
      content_hash: string;
    };
    Kernel_KernelObservationEncounterSummaryResponse: {
      encounter_ref: string;
      participant_ref: string;
      encounter_type: string;
      /** Format: date-time */
      occurred_at: string;
    };
    Kernel_KernelObservationGroupMemberRequest: {
      /** Format: uuid */
      observation_id: null | string;
      concept: string;
      value?: null | components["schemas"]["Kernel_ObservationValue"];
      /** Format: date-time */
      observed_at?: null | string;
      observed_time_zone?: null | string;
      /** @default false */
      is_group: boolean;
      parent_group_ref?: null | string;
      members?:
        | null
        | components["schemas"]["Kernel_KernelObservationGroupMemberRequest"][];
    };
    Kernel_KernelObservationGroupMemberResponse: {
      ref: string;
      parent_group_ref: string;
      enrollment_ref: string;
      participant_ref: string;
      concept: string;
      value: components["schemas"]["Kernel_ObservationValue"];
      /** Format: date-time */
      observed_at: string;
      /** Format: int64 */
      version: number | string;
      /** Format: int32 */
      revision: number | string;
      is_group: boolean;
      /** Format: int32 */
      depth: number | string;
      /** Format: int16 */
      observed_offset_minutes?: null | number | string;
      observed_time_zone?: null | string;
    };
    Kernel_KernelObservationGroupMembersResponse: {
      group_ref: string;
      members: components["schemas"]["Kernel_KernelObservationGroupMemberResponse"][];
    };
    Kernel_KernelObservationGroupStateResponse: {
      group: components["schemas"]["Kernel_KernelObservationStateResponse"];
      members: components["schemas"]["Kernel_KernelObservationStateResponse"][];
    };
    Kernel_KernelObservationHistoryResponse: {
      ref: string;
      enrollment_ref: string;
      /** Format: int64 */
      current_version: number | string;
      /** Format: int32 */
      as_of_revision: number | string;
      revisions: components["schemas"]["Kernel_ObservationRevisionView"][];
    };
    Kernel_KernelObservationResponse: {
      ref: string;
      enrollment_ref: string;
      concept: string;
      value: components["schemas"]["Kernel_ObservationValue"];
      /** Format: date-time */
      observed_at: string;
      /** Format: int64 */
      version: number | string;
      locks: components["schemas"]["Kernel_LockView"][];
      revisions: components["schemas"]["Kernel_ObservationRevisionView"][];
      assertions: components["schemas"]["Kernel_AssertionView"][];
      audit: components["schemas"]["Kernel_ObservationAuditView"][];
      form_ref?: null | string;
      item_id?: null | string;
      expected_value_kind?: null | string;
      expected_unit?: null | string;
      /** Format: uuid */
      expected_code_system_version_id?: null | string;
      expected_codelist?: null | string;
      expected_codelist_options?:
        null | components["schemas"]["Kernel_CodelistOptionView"][];
      /** @default true */
      sdv_required: boolean;
      /** @default false */
      medical_review_required: boolean;
      /** Format: int16 */
      observed_offset_minutes?: null | number | string;
      observed_time_zone?: null | string;
      /** @default false */
      is_group: boolean;
      parent_group_ref?: null | string;
      encounter_ref?: null | string;
      /** Format: int32 */
      as_of_revision?: null | number | string;
      encounter?:
        | null
        | components["schemas"]["Kernel_KernelObservationEncounterSummaryResponse"];
    };
    Kernel_KernelObservationStateResponse: {
      ref: string;
      enrollment_ref: string;
      value: components["schemas"]["Kernel_ObservationValue"];
      /** Format: int64 */
      version: number | string;
      /** Format: int32 */
      revision: number | string;
      /** @default false */
      is_group: boolean;
      parent_group_ref?: null | string;
      encounter_ref?: null | string;
      participant_ref?: null | string;
    };
    Kernel_KernelRecordObservationGroupRequest: {
      /** Format: uuid */
      group_observation_id: null | string;
      enrollment_ref: string;
      concept: string;
      /** Format: date-time */
      observed_at: string;
      members: components["schemas"]["Kernel_KernelObservationGroupMemberRequest"][];
      observed_time_zone?: null | string;
      parent_group_ref?: null | string;
      encounter_ref?: null | string;
      participant_ref?: null | string;
    };
    Kernel_KernelRecordObservationRequest: {
      /** Format: uuid */
      observation_id: null | string;
      enrollment_ref: string;
      concept: string;
      value: null | components["schemas"]["Kernel_ObservationValue"];
      /** Format: date-time */
      observed_at: string;
      observed_time_zone?: null | string;
      encounter_ref?: null | string;
      parent_group_ref?: null | string;
      participant_ref?: null | string;
    };
    Kernel_KernelRetractAssertionRequest: {
      enrollment_ref: string;
      /** Format: uuid */
      assertion_id?: null | string;
    };
    Kernel_KernelReviewObservationRequest: {
      enrollment_ref: string;
      /** Format: int32 */
      revision: number | string;
      /** Format: uuid */
      assertion_id?: null | string;
    };
    Kernel_KernelScreenEnrollmentRequest: {
      /** Format: uuid */
      participant_id: null | string;
      /** Format: uuid */
      enrollment_id: null | string;
      study_code: string;
      site_code: string;
      subject_code: string;
      /** Format: date-time */
      screened_at: string;
      time_zone?: null | string;
    };
    Kernel_KernelVerifyObservationRequest: {
      enrollment_ref: string;
      /** Format: int32 */
      revision: number | string;
      /** Format: uuid */
      assertion_id?: null | string;
    };
    Kernel_KernelWithdrawParticipantRequest: {
      kind: string;
      /** Format: uuid */
      attestation_id: string;
      /** Format: date-time */
      effective_at: string;
      time_zone?: null | string;
    };
    /**
     * @description The two kinds of lock (spec §10.5).
     * @enum {unknown}
     */
    Kernel_LockKind: "Frozen" | "Locked";
    /** @description A lock in force (spec §10.5). */
    Kernel_LockView: {
      lock_id: components["schemas"]["Kernel_AssertionId"];
      kind: components["schemas"]["Kernel_LockKind"];
      scope: components["schemas"]["Kernel_NodeRef"];
      attestation_id: components["schemas"]["Kernel_AttestationId"];
      /** Format: date-time */
      locked_at: string;
      locked_by: string;
      reason_for_change: string;
      /** @default false */
      masked: boolean;
    };
    /**
     * @description The public reference to any kernel object (ADR-2481, spec §3.4): `kind:id` or `kind:id@version`, for
     *                 example `study_site:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d6e@3`. The same string is used in URLs, the command
     *                 palette, trace links and event envelopes.
     *                 * kind is a registered NodeKinds value.
     *     * id is the object's UUID in lower-case hyphenated form (never empty).
     *     * version is the object's positive version index. Without it the reference means "the object as of
     *                 the read's (valid_at, known_at)".
     *                 Each reference has exactly one string form: parsing rejects upper case, braces, leading zeros and unregistered
     *                 kinds, so two different strings never name the same object version.
     */
    Kernel_NodeRef: unknown;
    /**
     * @description Why a value is missing (HL7 null flavors, narrowed to the ones clinical data collection uses).
     * @enum {unknown}
     */
    Kernel_NullFlavor:
      | "NotDone"
      | "Unknown"
      | "AskedButUnknown"
      | "NotAsked"
      | "NotApplicable"
      | "Masked";
    /** @description One kernel audit-chain entry about an observation or an assertion covering it. */
    Kernel_ObservationAuditView: {
      /** Format: int64 */
      sequence: number | string;
      /** Format: date-time */
      recorded_at: string;
      actor_id: string;
      action: string;
      subject: string;
      /** Format: int64 */
      version: null | number | string;
      reason_for_change: string;
    };
    /** @description One revision of an observation's value. */
    Kernel_ObservationRevisionView: {
      /** Format: int32 */
      number: number | string;
      value: components["schemas"]["Kernel_ObservationValue"];
      reason_for_change: string;
      recorded_by: string;
      /** Format: date-time */
      recorded_at: string;
      /** Format: date-time */
      recorded_until: null | string;
      /** Format: int16 */
      recorded_at_offset_minutes?: null | number | string;
      recorded_at_time_zone?: null | string;
      /** Format: uuid */
      revision_id?: null | string;
      /** Format: uuid */
      predecessor_revision_id?: null | string;
      /** Format: int32 */
      predecessor_revision_number?: null | number | string;
      superseded_by_reason?: null | string;
    };
    /**
     * @description The value of a recorded clinical fact (spec §8.1, K-FACT-2, K-FACT-3, ADR-2623): exactly one of a quantity with its
     *     UCUM unit, a code from a pinned code-system version, text, a boolean, an ISO 8601 date or time at the precision it was
     *     known, or a reasoned absence. It is the value <em>as entered</em>: a normalised unit, a standardised result or a
     *     decoded label is a derivation of it, never a replacement (K-FACT-2).
     */
    Kernel_ObservationValue:
      | components["schemas"]["Kernel_ObservationValueQuantityValue"]
      | components["schemas"]["Kernel_ObservationValueCodedValue"]
      | components["schemas"]["Kernel_ObservationValueTextValue"]
      | components["schemas"]["Kernel_ObservationValueBooleanValue"]
      | components["schemas"]["Kernel_ObservationValueDateTimeValue"]
      | components["schemas"]["Kernel_ObservationValueMissingValue"];
    /** @description A yes or no answer. */
    Kernel_ObservationValueBooleanValue: {
      /** @enum {string} */
      type?: "boolean";
      /** @description The answer. */
      value: boolean;
    };
    /**
     * @description A code from one pinned code-system version (spec §6.1), such as an NCI CT submission value in CDISC CT 2025-09-26 or
     *     a LOINC answer code. The version is part of the value, so the same code read years later still means what it meant.
     */
    Kernel_ObservationValueCodedValue: {
      /** @enum {string} */
      type?: "coded";
      /** @description The code-system version the code was chosen from. */
      code_system_version_id: components["schemas"]["Kernel_CodeSystemVersionId"];
      /** @description The code, exactly as the code system writes it. */
      code: string;
    };
    /**
     * @description An ISO 8601 date or date and time at the precision it was known (ISO 8601-1 reduced precision): `2026`,
     *     `2026-03`, `2026-03-14`, `2026-03-14T09:30` or `2026-03-14T09:30:15`. A time may carry <!-- deid-ignore: ISO 8601 format examples, not PHI -->`Z` or an offset; without one it is the local time where it was observed. An optional IANA TimeZone
     *     qualifies the local time and enforces DST gap rejection, fall-back fold disambiguation, and historic offset agreement
     *     (`CORE-NFR-713`, `PLAT-NFR-708`). A partial date is never padded to a full one.
     */
    Kernel_ObservationValueDateTimeValue: {
      /** @enum {string} */
      type?: "dateTime";
      /** @description The ISO 8601 text. */
      value: string;
      /** @description Optional IANA timezone identifier (e.g. `America/New_York`). */
      time_zone?: null | string;
      precision?: null | components["schemas"]["Kernel_DateTimePrecision"];
    };
    /**
     * @description A value that was not obtained, with why (K-FACT-3): the test was not done, the answer is unknown, the question does
     *     not apply, and so on. It is a recorded fact in its own right, corrected like any other value.
     */
    Kernel_ObservationValueMissingValue: {
      /** @enum {string} */
      type?: "missing";
      /** @description Why there is no value. */
      reason: components["schemas"]["Kernel_NullFlavor"];
      /** @description More about why, such as the reason a test was not done (SDTM `--REASND`); optional. */
      detail?: null | string;
    };
    /**
     * @description A measured amount in the UCUM unit it was entered in (K-FACT-2), such as 120 `mm[Hg]`, with an optional
     *     comparator for a bound such as &lt;0.5 `mg/dL`. The decimal keeps the precision it was entered with (1.50 stays
     *     1.50).
     */
    Kernel_ObservationValueQuantityValue: {
      /** @enum {string} */
      type?: "quantity";
      /**
       * Format: double
       * @description The amount as entered.
       */
      value: number | string;
      /** @description The UCUM unit expression, case-sensitive; `1` for a dimensionless quantity. */
      unit: string;
      comparator?: null | components["schemas"]["Kernel_QuantityComparator"];
    };
    /** @description Free text as entered, such as a verbatim adverse event term. */
    Kernel_ObservationValueTextValue: {
      /** @enum {string} */
      type?: "text";
      /** @description The text. */
      value: string;
    };
    Kernel_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    /** @enum {unknown} */
    Kernel_QuantityComparator: "<" | "<=" | ">" | ">=" | null;
  };
  responses: never;
  parameters: never;
  requestBodies: never;
  headers: never;
  pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
  KernelGetObservation: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        observationRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelObservationResponse"];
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
  KernelRecordObservation: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelRecordObservationRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelObservationStateResponse"];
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
      /** @description Not Found. Kernel errors: `K.Observation.EncounterUnknown`, `K.Observation.EnrollmentUnknown`, `K.Observation.GroupParentUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Observation.ParticipantWithdrawn`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Observation.EncounterSubjectMismatch`, `K.Observation.GroupCycleDetected`, `K.Observation.GroupParentEnrollmentMismatch`, `K.Observation.GroupParentNotGroup`, `K.Observation.ObservedAtInvalid`, `K.Observation.ValueInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Locked. Kernel errors: `K.Observation.Locked`. */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelCorrectObservation: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        observationRef: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelCorrectObservationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelObservationStateResponse"];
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
      /** @description Not Found. Kernel errors: `K.Aggregate.NotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Observation.VersionStale`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Collection.ValuesInvalid`, `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Observation.ValueInvalid`, `K.Observation.ValueUnchanged`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Locked. Kernel errors: `K.Observation.Locked`. */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelVerifyObservation: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        observationRef: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelVerifyObservationRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelAssertionStateResponse"];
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
      /** @description Not Found. Kernel errors: `K.Aggregate.NotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Assertion.AlreadyVerified`, `K.Assertion.QueryOpen`, `K.Assertion.RevisionStale`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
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
      /** @description Locked. Kernel errors: `K.Assertion.Locked`. */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelReviewObservation: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        observationRef: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelReviewObservationRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelAssertionStateResponse"];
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
      /** @description Not Found. Kernel errors: `K.Aggregate.NotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Assertion.AlreadyReviewed`, `K.Assertion.QueryOpen`, `K.Assertion.RevisionStale`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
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
      /** @description Locked. Kernel errors: `K.Assertion.Locked`. */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelRecordObservationGroup: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelRecordObservationGroupRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelObservationGroupStateResponse"];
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
      /** @description Not Found. Kernel errors: `K.Observation.EncounterUnknown`, `K.Observation.EnrollmentUnknown`, `K.Observation.GroupParentUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Observation.ParticipantWithdrawn`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Observation.EncounterSubjectMismatch`, `K.Observation.GroupCycleDetected`, `K.Observation.GroupMembersRequired`, `K.Observation.GroupParentEnrollmentMismatch`, `K.Observation.GroupParentNotGroup`, `K.Observation.ObservedAtInvalid`, `K.Observation.ValueInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Locked. Kernel errors: `K.Observation.Locked`. */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelListObservationGroupMembers: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        observationRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelObservationGroupMembersResponse"];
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
  KernelGetObservationHistory: {
    parameters: {
      query?: {
        asOfRevision?: number | string;
      };
      header?: never;
      path: {
        observationRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelObservationHistoryResponse"];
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
  KernelRetractAssertion: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        assertionRef: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelRetractAssertionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelAssertionStateResponse"];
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
      /** @description Not Found. Kernel errors: `K.Aggregate.NotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Assertion.AlreadyRetracted`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Assertion.NotRetractable`, `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Locked. Kernel errors: `K.Assertion.Locked`. */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelListEncounterObservations: {
    parameters: {
      query?: {
        skip?: number | string;
        take?: number | string;
      };
      header?: never;
      path: {
        encounterRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelEncounterObservationsResponse"];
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
  KernelScreenEnrollment: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelScreenEnrollmentRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelEnrollmentStateResponse"];
        };
      };
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelEnrollmentStateResponse"];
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
      /** @description Not Found. Kernel errors: `K.Execution.ParticipantUnknown`, `K.Execution.StudySiteUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Execution.AlreadyActiveAtSite`, `K.Execution.SubjectCodeTaken`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Execution.SubjectCodeInvalid`, `K.Execution.TransitionTimeInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Locked. Kernel errors: `K.Observation.Locked`. */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelChangeEnrollmentStatus: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        enrollmentId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelChangeEnrollmentStatusRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelEnrollmentStateResponse"];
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
      /** @description Not Found. Kernel errors: `K.Aggregate.NotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Execution.InvalidTransition`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Execution.TransitionTimeInvalid`, `K.Execution.WithdrawalRequiresCommand`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Locked. Kernel errors: `K.Observation.Locked`. */
      423: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelWithdrawParticipant: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        enrollmentId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelWithdrawParticipantRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelEnrollmentStateResponse"];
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
      /** @description Not Found. Kernel errors: `K.Aggregate.NotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Execution.InvalidTransition`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Execution.AttestationRejected`, `K.Execution.TransitionTimeInvalid`, `K.Execution.WithdrawalKindInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Locked. Kernel errors: `K.Observation.Locked`. */
      423: {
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
