/**
 * Generated from docs/openapi/kernel_locks_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/kernel/locks": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Applies a Frozen or Locked assertion to a study, study site, enrollment, form instance or observation (lock.apply). */
    post: operations["KernelApplyLock"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/locks/{lockRef}/release": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Releases a Frozen or Locked assertion with a signed retracting assertion (lock.release). */
    post: operations["KernelReleaseLock"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/locks/in-force": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Checks whether any active write-denying lock (Frozen or Locked) covers a study, study site, or enrollment scope. */
    get: operations["KernelGetScopeWriteLock"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/locks/in-force/batch": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Checks in one batch pass whether any active write-denying lock (Frozen or Locked) covers a study or any supplied study sites. */
    post: operations["KernelGetBatchScopeWriteLocks"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/locks": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists Frozen and Locked assertions recorded for a study at an optional bitemporal as_of cut. */
    get: operations["KernelListStudyLocks"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/locks/readiness": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Evaluates lock readiness across queries, missing required items, unverified revisions, unsigned forms, unopened scheduled visits, and Error validation findings. */
    get: operations["KernelGetStudyLockReadiness"];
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
    Kernel_KernelApplyLockRequest: {
      study_ref: string;
      scope_ref: string;
      kind: string;
      meaning?: null | string;
      /** Format: uuid */
      lock_id?: null | string;
      /** Format: uuid */
      attestation_id?: null | string;
      milestone?: null | string;
    };
    Kernel_KernelBatchScopeWriteLockRequest: {
      study_code: null | string;
      site_codes?: null | string[];
    };
    Kernel_KernelConditionResponse: {
      code: string;
      description: string;
      met: boolean;
      evidence: string[];
    };
    Kernel_KernelDatabaseLockCertificateResponse: {
      certificate_id: string;
      study_ref: string;
      study_code: string;
      lock_ref: string;
      milestone: string;
      attestation_ref: string;
      signed_by: string;
      /** Format: date-time */
      issued_at: string;
      key_id: string;
      algorithm: string;
      payload_sha256: string;
      fingerprint_sha256: string;
      signature_base64: string;
      revoked: boolean;
      /** Format: date-time */
      revoked_at: null | string;
      revoked_by: null | string;
      /** @default  */
      tenant_code: string;
    };
    Kernel_KernelExplanationResponse: {
      subject: null | string;
      claim: string;
      producer: string;
      steps: components["schemas"]["Kernel_KernelExplanationStepResponse"][];
      conditions: components["schemas"]["Kernel_KernelConditionResponse"][];
      next_actions: components["schemas"]["Kernel_KernelNextActionResponse"][];
    };
    Kernel_KernelExplanationStepResponse: {
      claim: string;
      evidence: string[];
    };
    Kernel_KernelHiddenContentResponse: {
      more_exist: boolean;
      reasons: string[];
    };
    Kernel_KernelLockBlockerResponse: {
      kind: string;
      owner: string;
      target_ref: null | string;
      target_kind: string;
      subject_code: null | string;
      collection_spec_id: null | string;
      collection_title: null | string;
      item_id: null | string;
      item_label: null | string;
      query_ref: null | string;
      query_text: null | string;
      answered: boolean;
      next_action: string;
      next_capability: string;
      masked: boolean;
      mask: null | string;
      finding_ref?: null | string;
      rule_id?: null | string;
      detail?: null | string;
      /** Format: int32 */
      current_revision?: null | number | string;
      /** @default false */
      signature_superseded: boolean;
      planned_activity_id?: null | string;
      planned_activity_name?: null | string;
      /** Format: date */
      planned_date?: null | string;
      /** Format: date */
      window_end?: null | string;
      form_ref?: null | string;
      enrollment_ref?: null | string;
    };
    Kernel_KernelLockReadinessResponse: {
      study_ref: string;
      study_code: string;
      scope_ref: string;
      scope_kind: string;
      ready_for_lock: boolean;
      can_freeze: boolean;
      /** Format: int32 */
      open_query_count: number | string;
      /** Format: int32 */
      missing_required_item_count: number | string;
      /** Format: int32 */
      open_error_finding_count: number | string;
      /** Format: int32 */
      blocker_count: number | string;
      blockers: components["schemas"]["Kernel_KernelLockBlockerResponse"][];
      explanation: components["schemas"]["Kernel_KernelExplanationResponse"];
      /**
       * Format: int32
       * @default 0
       */
      unverified_value_count: number | string;
      /**
       * Format: int32
       * @default 0
       */
      unsigned_form_count: number | string;
      /**
       * Format: int32
       * @default 0
       */
      unopened_visit_count: number | string;
      /** @default InterimCut */
      milestone: string;
      /**
       * Format: int32
       * @default 0
       */
      screening_enrollment_count: number | string;
      /**
       * Format: int32
       * @default 0
       */
      pending_scheduled_visit_count: number | string;
      /**
       * Format: int32
       * @default 0
       */
      unreviewed_value_count: number | string;
    };
    Kernel_KernelLockResponse: {
      ref: null | string;
      study_ref: string;
      scope_ref: null | string;
      scope_kind: null | string;
      study_site_ref: null | string;
      enrollment_ref: null | string;
      subject_code: null | string;
      kind: null | string;
      attestation_ref: null | string;
      attestation_meaning: null | string;
      /** Format: date-time */
      locked_at: null | string;
      locked_by: null | string;
      reason_for_change: null | string;
      released: null | boolean;
      release_ref: null | string;
      /** Format: date-time */
      released_at: null | string;
      released_by: null | string;
      release_reason: null | string;
      masked: boolean;
      mask: null | string;
      milestone?: null | string;
      certificate?:
        | null
        | components["schemas"]["Kernel_KernelDatabaseLockCertificateResponse"];
    };
    Kernel_KernelNextActionResponse: {
      description: string;
      capability: null | string;
      target: null | string;
    };
    Kernel_KernelReleaseLockRequest: {
      study_ref?: null | string;
      meaning?: null | string;
      /** Format: uuid */
      assertion_id?: null | string;
      /** Format: uuid */
      attestation_id?: null | string;
    };
    Kernel_KernelScopeWriteLockResponse: {
      study_exists: boolean;
      locked: boolean;
      lock_kind: null | string;
      scope_kind: null | string;
    };
    Kernel_KernelStudyLocksResponse: {
      study_ref: string;
      study_code: string;
      /** Format: date-time */
      valid_at: string;
      /** Format: date-time */
      known_at: string;
      locks: components["schemas"]["Kernel_KernelLockResponse"][];
      hidden: components["schemas"]["Kernel_KernelHiddenContentResponse"];
    };
    Kernel_ProblemDetails: {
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
  KernelApplyLock: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelApplyLockRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelLockResponse"];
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
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`, `K.Trust.AuthenticationStale`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`, `K.Trust.PersonRequired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Assertion.ScopeUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Assertion.AlreadyLocked`, `K.Assertion.ScopeNotReady`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Assertion.AttestationRejected`, `K.Assertion.ScopeInvalid`, `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Trust.MethodRequired`. */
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
  KernelReleaseLock: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        lockRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelReleaseLockRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelLockResponse"];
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
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`, `K.Trust.AuthenticationStale`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`, `K.Trust.PersonRequired`. */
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
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Assertion.AlreadyRetracted`, `K.Assertion.SelfReleaseDenied`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Assertion.AttestationRejected`, `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Trust.MethodRequired`. */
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
  KernelGetScopeWriteLock: {
    parameters: {
      query?: {
        study_code?: string;
        site_code?: string;
        subject_code?: string;
        enrollment_id?: string;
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
          "application/json": components["schemas"]["Kernel_KernelScopeWriteLockResponse"];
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
  KernelGetBatchScopeWriteLocks: {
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
          | components["schemas"]["Kernel_KernelBatchScopeWriteLockRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelScopeWriteLockResponse"];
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
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`. */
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
    };
  };
  KernelListStudyLocks: {
    parameters: {
      query?: {
        as_of?: string;
        valid_at?: string;
        known_at?: string;
        active_only?: boolean;
      };
      header?: never;
      path: {
        studyRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelStudyLocksResponse"];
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
  KernelGetStudyLockReadiness: {
    parameters: {
      query?: {
        scope_ref?: string;
        milestone?: string;
        limit?: number | string;
        offset?: number | string;
      };
      header?: never;
      path: {
        studyRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelLockReadinessResponse"];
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
}
