/**
 * Generated from docs/openapi/kernel_trust_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/kernel/roles": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists canonical roles defined in the caller's tenant (role.list). */
    get: operations["KernelListRoles"];
    put?: never;
    /** Defines an immutable capability bundle role in the caller's tenant (role.define). */
    post: operations["KernelDefineRole"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/roles/{roleRef}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Retrieves a single canonical role by NodeRef, UUID, or code in the caller's tenant (role.read). */
    get: operations["KernelGetRole"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/grants": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Queries canonical grants and delegations with bitemporal valid_at and known_at evaluation (K-TIME-1). */
    get: operations["KernelListGrants"];
    put?: never;
    /** Issues a canonical bitemporal grant to an actor within a scope (grant.issue). */
    post: operations["KernelIssueGrant"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/grants/{grantRef}/delegate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Delegates authority bounded by a parent grant carrying withGrantOption (grant.delegate). */
    post: operations["KernelDelegateGrant"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/grants/{grantRef}/revoke": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Ends a grant or delegation's bitemporal validity at effective_at without erasing prior periods (grant.revoke). */
    post: operations["KernelRevokeGrant"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/qualifications": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Queries canonical qualifications with bitemporal valid_at and known_at evaluation (K-TIME-1). */
    get: operations["KernelListQualifications"];
    put?: never;
    /** Records an artifact-backed bitemporal qualification for an actor (qualification.record). */
    post: operations["KernelRecordQualification"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/qualifications/{qualificationRef}/revoke": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Ends a qualification's bitemporal validity at effective_at (qualification.revoke). */
    post: operations["KernelRevokeQualification"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/qualification-requirements": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Queries canonical qualification requirements with bitemporal valid_at and known_at evaluation (K-TIME-1). */
    get: operations["KernelListQualificationRequirements"];
    put?: never;
    /** Defines a bitemporal qualification requirement gating a capability within a scope (qualification_requirement.define). */
    post: operations["KernelDefineQualificationRequirement"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/qualification-requirements/{requirementRef}/retire": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Retires a qualification requirement at effective_at while preserving earlier periods (qualification_requirement.retire). */
    post: operations["KernelRetireQualificationRequirement"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/accounts": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Atomically creates a delegated account with an initial role assignment within the administrator's privilege ceiling (account.create). */
    post: operations["KernelCreateDelegatedAccount"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/accounts/{accountId}/lockout": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Evaluates an account's timed lockout status deterministically against IClock (account.lockout.read). */
    get: operations["KernelGetAccountLockout"];
    put?: never;
    /** Records a timed lockout window on an account (account.security_state.update). */
    post: operations["KernelRecordAccountLockout"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/accounts/{accountId}/unlock": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Clears an account lockout and resets failed attempts when authorized for the stored role (account.lockout.clear). */
    post: operations["KernelClearAccountLockout"];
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
     * @description Strongly-typed UUIDv7 identifier for one immutable version of an Artifact (spec §8.3). Evidence references and
     *     attestations name a version, never the artifact alone.
     */
    Kernel_ArtifactVersionId: string;
    /**
     * @description Strongly-typed UUIDv7 identifier for a Grant: an actor's authority to exercise a capability, or a role's
     *     capabilities, within a scope for a period (spec §9.3). A delegation is a grant issued under another grant.
     */
    Kernel_GrantId: string;
    Kernel_KernelAccountLockoutStatusResponse: {
      /** Format: uuid */
      account_id: string;
      is_locked: boolean;
      /** Format: date-time */
      locked_until_utc: null | string;
      /** Format: int32 */
      remaining_window_seconds: number | string;
      /** Format: int32 */
      lockout_window_seconds: number | string;
      /** Format: int32 */
      failed_attempt_count: number | string;
      /** Format: date-time */
      evaluated_at_utc: string;
    };
    Kernel_KernelAccountSecurityResponse: {
      /** Format: uuid */
      account_id: string;
      stored_role: string;
      role_id: null | components["schemas"]["Kernel_RoleId"];
      username: null | string;
      email: null | string;
      is_locked: boolean;
      /** Format: int32 */
      failed_attempt_count: number | string;
      /** Format: date-time */
      locked_until_utc: null | string;
      /** Format: int32 */
      lockout_window_seconds: number | string;
      /** Format: int64 */
      security_revision: number | string;
    };
    Kernel_KernelBitemporalPeriodResponse: {
      /** Format: date-time */
      valid_from: string;
      /** Format: date-time */
      valid_to: null | string;
      /** Format: date-time */
      recorded_from: string;
      /** Format: date-time */
      recorded_to: null | string;
    };
    Kernel_KernelClearAccountLockoutRequest: {
      role_description?: null | string;
      reason_for_change?: null | string;
    };
    Kernel_KernelCreateDelegatedAccountRequest: {
      /** Format: uuid */
      account_id: null | string;
      role_code: null | string;
      username?: null | string;
      email?: null | string;
      /** @default false */
      target_role_is_privileged: boolean;
      reason_for_change?: null | string;
    };
    Kernel_KernelDefineQualificationRequirementRequest: {
      capability: null | string;
      qualification_code: null | string;
      protocol_version_ref?: null | string;
      protocol_version_id?: null | string;
      scope_level?: null | string;
      scope_target_ref?: null | string;
      /** Format: uuid */
      scope_target_id?: null | string;
      scope_country?: null | string;
      study_code?: null | string;
      site_code?: null | string;
      /** Format: date-time */
      valid_from?: null | string;
      /** Format: date-time */
      valid_to?: null | string;
      requirement_id?: null | string;
    };
    Kernel_KernelDefineRoleRequest: {
      code: null | string;
      name: null | string;
      capabilities: null | string[];
      role_id?: null | string;
    };
    Kernel_KernelDelegateGrantRequest: {
      grantee_id: null | string;
      grantee_kind?: null | string;
      capability?: null | string;
      role_id?: null | string;
      role_code?: null | string;
      scope_level?: null | string;
      scope_target_ref?: null | string;
      /** Format: uuid */
      scope_target_id?: null | string;
      scope_country?: null | string;
      study_code?: null | string;
      site_code?: null | string;
      /** Format: date-time */
      valid_from?: null | string;
      /** Format: date-time */
      valid_to?: null | string;
      /** @default false */
      with_grant_option: boolean;
      grant_id?: null | string;
      study_id?: null | string;
      site_id?: null | string;
    };
    Kernel_KernelGrantResponse: {
      ref: string;
      grant_id: components["schemas"]["Kernel_GrantId"];
      parent_grant_ref: null | string;
      parent_grant_id: null | components["schemas"]["Kernel_GrantId"];
      grantee_kind: string;
      grantee_id: string;
      capability: null | string;
      role_id: null | components["schemas"]["Kernel_RoleId"];
      role_code: null | string;
      role_name: null | string;
      capabilities: string[];
      scope_level: string;
      /** Format: uuid */
      scope_target_id: null | string;
      scope_country: null | string;
      study_id: null | components["schemas"]["Kernel_StudyId"];
      study_code: null | string;
      site_id: null | components["schemas"]["Kernel_SiteId"];
      site_code: null | string;
      study_site_id: null | components["schemas"]["Kernel_StudySiteId"];
      with_grant_option: boolean;
      issued_by: null | string;
      in_effect: boolean;
      /** Format: date-time */
      valid_from: null | string;
      /** Format: date-time */
      valid_to: null | string;
      revoked: boolean;
      periods: components["schemas"]["Kernel_KernelBitemporalPeriodResponse"][];
    };
    Kernel_KernelIssueGrantRequest: {
      grantee_id: null | string;
      grantee_kind?: null | string;
      capability?: null | string;
      role_id?: null | string;
      role_code?: null | string;
      scope_level?: null | string;
      scope_target_ref?: null | string;
      /** Format: uuid */
      scope_target_id?: null | string;
      scope_country?: null | string;
      study_code?: null | string;
      site_code?: null | string;
      /** Format: date-time */
      valid_from?: null | string;
      /** Format: date-time */
      valid_to?: null | string;
      /** @default false */
      with_grant_option: boolean;
      grant_id?: null | string;
      study_id?: null | string;
      site_id?: null | string;
    };
    Kernel_KernelQualificationRequirementResponse: {
      ref: string;
      requirement_id: components["schemas"]["Kernel_QualificationRequirementId"];
      capability: string;
      qualification_code: string;
      protocol_version_ref: null | string;
      protocol_version_id:
        null | components["schemas"]["Kernel_ProtocolVersionId"];
      /** Format: int32 */
      protocol_version_number: null | number | string;
      scope_level: string;
      /** Format: uuid */
      scope_target_id: null | string;
      scope_country: null | string;
      study_id: null | components["schemas"]["Kernel_StudyId"];
      study_code: null | string;
      defined_by: null | string;
      in_effect: boolean;
      /** Format: date-time */
      valid_from: null | string;
      /** Format: date-time */
      valid_to: null | string;
      retired: boolean;
      periods: components["schemas"]["Kernel_KernelBitemporalPeriodResponse"][];
    };
    Kernel_KernelQualificationResponse: {
      ref: string;
      qualification_id: components["schemas"]["Kernel_QualificationId"];
      holder_kind: string;
      holder_id: string;
      kind: string;
      code: string;
      protocol_version_ref: null | string;
      protocol_version_id:
        null | components["schemas"]["Kernel_ProtocolVersionId"];
      /** Format: int32 */
      protocol_version_number: null | number | string;
      study_id: null | components["schemas"]["Kernel_StudyId"];
      study_code: null | string;
      evidence_artifact_ref: null | string;
      evidence_artifact_version_ref: string;
      evidence_artifact_version_id: components["schemas"]["Kernel_ArtifactVersionId"];
      recorded_by: null | string;
      in_effect: boolean;
      /** Format: date-time */
      valid_from: null | string;
      /** Format: date-time */
      valid_to: null | string;
      revoked: boolean;
      periods: components["schemas"]["Kernel_KernelBitemporalPeriodResponse"][];
    };
    Kernel_KernelRecordAccountLockoutRequest: {
      /** Format: int32 */
      failed_attempt_count: number | string;
      /** Format: int32 */
      lockout_window_seconds?: null | number | string;
      reason_for_change?: null | string;
    };
    /**
     * @description Shared typed wire request for `POST /api/v1/kernel/qualifications` (RecordQualification).
     *     Use KernelRecordQualificationContract KernelRecordQualificationContract.ForProtocolTraining(string holderId, string studyCode, int protocolVersionNumber, string evidenceRef, DateTimeOffset validFrom, string code = "protocol_training", string holderKind = "Person", DateTimeOffset? validTo = null, QualificationId? qualificationId = null) to construct protocol-version-bound training qualifications safely.
     */
    Kernel_KernelRecordQualificationContract: {
      holder_id: null | string;
      holder_kind?: null | string;
      kind?: null | string;
      code?: null | string;
      evidence_ref?: null | string;
      evidence_artifact_version_id?: null | string;
      protocol_version_ref?: null | string;
      protocol_version_id?: null | string;
      study_code?: null | string;
      /** Format: int32 */
      protocol_version_number?: null | number | string;
      /** Format: date-time */
      valid_from?: null | string;
      /** Format: date-time */
      valid_to?: null | string;
      qualification_id?: null | string;
    };
    Kernel_KernelRetireQualificationRequirementRequest: {
      /** Format: date-time */
      effective_at?: null | string;
    };
    Kernel_KernelRevokeGrantRequest: {
      /** Format: date-time */
      effective_at?: null | string;
    };
    /**
     * @description Shared typed wire request for `POST /api/v1/kernel/qualifications/{qualificationRef}/revoke`
     *     (RevokeQualification).
     */
    Kernel_KernelRevokeQualificationContract: {
      /** Format: date-time */
      effective_at?: null | string;
    };
    Kernel_KernelRoleResponse: {
      ref: string;
      role_id: components["schemas"]["Kernel_RoleId"];
      code: string;
      name: string;
      capabilities: string[];
    };
    Kernel_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    Kernel_ProtocolVersionId: null | string;
    /**
     * @description Strongly-typed UUIDv7 identifier for a Qualification: evidence about an actor, such as completed training, a
     *     credential or a certificate, with its validity period and evidence artifact (spec §9.3, K-AUTH-5).
     */
    Kernel_QualificationId: string;
    /**
     * @description Strongly-typed UUIDv7 identifier for a QualificationRequirement: a rule that exercising a capability within a scope
     *     needs a current qualification of a given code (spec §9.3, K-AUTH-5).
     */
    Kernel_QualificationRequirementId: string;
    /**
     * @description Strongly-typed UUIDv7 identifier for a Role: a tenant's named bundle of capabilities, an administrative
     *     convenience for issuing grants (spec §9.3).
     */
    Kernel_RoleId: string;
    Kernel_SiteId: null | string;
    Kernel_StudyId: null | string;
    Kernel_StudySiteId: null | string;
  };
  responses: never;
  parameters: never;
  requestBodies: never;
  headers: never;
  pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
  KernelListRoles: {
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
          "application/json": components["schemas"]["Kernel_KernelRoleResponse"][];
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
  KernelDefineRole: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelDefineRoleRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelRoleResponse"];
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
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Authority.RoleCodeTaken`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Authority.CapabilityInvalid`, `K.Authority.RoleCodeInvalid`, `K.Authority.RoleNameInvalid`, `K.Authority.UnblindingNotBundled`, `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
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
  KernelGetRole: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        roleRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelRoleResponse"];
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
  KernelListGrants: {
    parameters: {
      query?: {
        study_code?: string;
        site_code?: string;
        grantee_id?: string;
        role_code?: string;
        valid_at?: string;
        known_at?: string;
        include_inactive?: boolean;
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
          "application/json": components["schemas"]["Kernel_KernelGrantResponse"][];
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
  KernelIssueGrant: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelIssueGrantRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelGrantResponse"];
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
      /** @description Not Found. Kernel errors: `K.Authority.RoleUnknown`, `K.Authority.ScopeUnknown`. */
      404: {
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
      /** @description Unprocessable Entity. Kernel errors: `K.Authority.AgentGrantNotPermitted`, `K.Authority.CapabilityInvalid`, `K.Authority.GrantTargetInvalid`, `K.Authority.ScopeInvalid`, `K.Authority.ValidityInvalid`, `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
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
  KernelDelegateGrant: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        grantRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelDelegateGrantRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelGrantResponse"];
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
      /** @description Forbidden. Kernel errors: `K.Authority.GrantOptionRequired`, `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Aggregate.NotFound`, `K.Authority.RoleUnknown`, `K.Authority.ScopeUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Authority.ParentInactive`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Authority.AgentGrantNotPermitted`, `K.Authority.CapabilityInvalid`, `K.Authority.DelegationExceedsParent`, `K.Authority.GrantTargetInvalid`, `K.Authority.ScopeInvalid`, `K.Authority.SelfDelegation`, `K.Authority.ValidityInvalid`, `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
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
  KernelRevokeGrant: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        grantRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelRevokeGrantRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelGrantResponse"];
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
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Authority.RevocationInvalid`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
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
  KernelListQualifications: {
    parameters: {
      query?: {
        holder_id?: string;
        code?: string;
        study_code?: string;
        valid_at?: string;
        known_at?: string;
        include_inactive?: boolean;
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
          "application/json": components["schemas"]["Kernel_KernelQualificationResponse"][];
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
  KernelRecordQualification: {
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
          | components["schemas"]["Kernel_KernelRecordQualificationContract"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelQualificationResponse"];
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
      /** @description Not Found. Kernel errors: `K.Qualification.ProtocolVersionUnknown`. */
      404: {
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
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Qualification.CodeInvalid`, `K.Qualification.EvidenceInvalid`, `K.Qualification.ProtocolVersionMismatch`, `K.Qualification.ValidityInvalid`. */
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
  KernelRevokeQualification: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        qualificationRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelRevokeQualificationContract"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelQualificationResponse"];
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
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Qualification.RevocationInvalid`, `K.Recovery.WriteAuthorityFenced`. */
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
  KernelListQualificationRequirements: {
    parameters: {
      query?: {
        study_code?: string;
        capability?: string;
        qualification_code?: string;
        valid_at?: string;
        known_at?: string;
        include_inactive?: boolean;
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
          "application/json": components["schemas"]["Kernel_KernelQualificationRequirementResponse"][];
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
  KernelDefineQualificationRequirement: {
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
          | components["schemas"]["Kernel_KernelDefineQualificationRequirementRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelQualificationRequirementResponse"];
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
      /** @description Not Found. Kernel errors: `K.Authority.ScopeUnknown`, `K.Qualification.ProtocolVersionUnknown`. */
      404: {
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
      /** @description Unprocessable Entity. Kernel errors: `K.Authority.CapabilityInvalid`, `K.Authority.ScopeInvalid`, `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Qualification.CodeInvalid`, `K.Qualification.ValidityInvalid`. */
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
  KernelRetireQualificationRequirement: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        requirementRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelRetireQualificationRequirementRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelQualificationRequirementResponse"];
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
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Qualification.RevocationInvalid`, `K.Recovery.WriteAuthorityFenced`. */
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
  KernelCreateDelegatedAccount: {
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
          | components["schemas"]["Kernel_KernelCreateDelegatedAccountRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelAccountSecurityResponse"];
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
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity */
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
  KernelGetAccountLockout: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        accountId: string;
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
          "application/json": components["schemas"]["Kernel_KernelAccountLockoutStatusResponse"];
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
  KernelRecordAccountLockout: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        accountId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelRecordAccountLockoutRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelAccountLockoutStatusResponse"];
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
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity */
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
  KernelClearAccountLockout: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        accountId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelClearAccountLockoutRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelAccountSecurityResponse"];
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
      /** @description Conflict */
      409: {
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
