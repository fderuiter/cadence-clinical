/**
 * Generated from docs/openapi/platform_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/healthz": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Cadence Platform modular monolith health probe. */
    get: operations["PlatformHealthCheck"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/platform/status": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns the Cadence Platform Host operational status. */
    get: operations["PlatformStatus"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/modules": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists active Cadence product modules registered in the platform host. */
    get: operations["ListPlatformModules"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/audit/verify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Verifies cryptographic integrity of the caller's durable PostgreSQL Merkle audit chain. */
    get: operations["VerifyCoreAuditChain"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/audit/integrity": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Verifies cryptographic integrity of the caller's durable PostgreSQL audit ledger and Kernel seals. */
    get: operations["GetCoreAuditIntegrity"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/authority/check": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Evaluates whether the caller holds the specified GxP capability. */
    get: operations["CheckCoreAuthority"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/authority/evaluate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Evaluates a bounded batch of GxP capabilities for the authenticated caller within an optional study, site, or scope key. */
    post: operations["EvaluateCoreAuthorityBatch"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/enrollments/{enrollmentId}/status": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Transitions a Core enrollment lifecycle status with gap-free enrollment numbering on Enrolled. */
    post: operations["CoreChangeEnrollmentStatus"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/operations/readiness": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns authorized per-operation-family readiness and active deployment identity. */
    get: operations["GetCoreOperationalReadiness"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/operations/incidents": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns authorized tenant-scoped historical operational incidents with privacy-safe correlation IDs. */
    get: operations["ListCoreOperationalIncidents"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/operations/requalify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Triggers fresh readiness requalification for a degraded operation family. */
    post: operations["RequalifyCoreOperationFamily"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/signatures/receipts": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists tenant-scoped 21 CFR Part 11 electronic signature receipts with bounded filtering. */
    get: operations["ListCoreSignatureReceipts"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/signatures/receipts/{signatureId}/verify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Verifies keyed HMAC-SHA256 integrity of a persisted 21 CFR Part 11 signature receipt. */
    get: operations["VerifyCoreSignatureReceipt"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/core/telemetry/signals": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns authorized, tenant-scoped, post-sanitization operational telemetry correlation signals. */
    get: operations["GetCoreTelemetrySignals"];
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
    Platform_AnonymousTypeOfstringAndstring: {
      status: null | string;
      service: null | string;
    };
    Platform_ClinicalParticipantId: unknown;
    Platform_ClinicalSiteId: unknown;
    Platform_ClinicalStudyId: unknown;
    Platform_ClinicalTenantId: unknown;
    Platform_CoreAuditIntegrityResponse: {
      verified: boolean;
      status: string;
      message: string;
      /** Format: int64 */
      verified_count: number | string;
      /** Format: int64 */
      latest_seal_sequence: number | string;
      merkle_root_sha256: string;
      /** Format: date-time */
      verified_at_utc: string;
      /** Format: int64 */
      broken_at_sequence: null | number | string;
      failure_reason: null | string;
      /** Format: int64 */
      kernel_entries_verified: number | string;
      /** Format: int64 */
      assure_entries_verified: number | string;
      schema_results?:
        | null
        | components["schemas"]["Platform_GxPSchemaAuditVerificationResult"][];
    };
    Platform_CoreAuthorityBatchEvaluateRequest: {
      capabilities: string[];
      scope_key?: null | string;
      study_code?: null | string;
      site_code?: null | string;
    };
    Platform_CoreAuthorityBatchEvaluateResponse: {
      actor_id: string;
      tenant_code: string;
      scope_key: null | string;
      capabilities: {
        [key: string]: boolean;
      };
    };
    Platform_CoreAuthorityCheckResponse: {
      actor_id: string;
      tenant_code: string;
      capability: string;
      scope_key: null | string;
      permitted: boolean;
    };
    Platform_CoreChangeEnrollmentStatusHttpRequest: {
      target_status: components["schemas"]["Platform_GxPEnrollmentStatus"];
      reason_for_change: string;
      /** Format: date-time */
      effective_at_utc?: null | string;
    };
    Platform_CoreModulesResponse: {
      modules: components["schemas"]["Platform_GxPModuleDescriptor"][];
    };
    Platform_CoreSignatureReceiptDto: {
      /** Format: uuid */
      signature_id: string;
      signer_id: string;
      signer_display_name: string;
      intent: string;
      target_entity: string;
      target_entity_key: string;
      /** Format: int32 */
      target_revision: number | string;
      record_digest: string;
      reason_for_change: string;
      key_id: string;
      signature_hash: string;
      /** Format: date-time */
      signed_at_utc: string;
      verified: boolean;
    };
    Platform_CoreSignatureReceiptsPageResponse: {
      items: components["schemas"]["Platform_CoreSignatureReceiptDto"][];
      /** Format: int32 */
      total_count: number | string;
      /** Format: int32 */
      limit: number | string;
    };
    Platform_CoreSignatureReceiptVerificationResponse: {
      /** Format: uuid */
      signature_id: string;
      verified: boolean;
      status: string;
      signer_id: string;
      signer_display_name: string;
      intent: string;
      target_entity: string;
      target_entity_key: string;
      /** Format: int32 */
      target_revision: number | string;
      record_digest: string;
      signature_hash: string;
      key_id: string;
      /** Format: date-time */
      signed_at_utc: string;
      /** Format: date-time */
      verified_at_utc: string;
      failure_reason: null | string;
    };
    Platform_CoreTelemetrySignalsResponse: {
      correlation_id: string;
      tenant_scope: string;
      trace_id_filter: null | string;
      signal_type_filter: null | string;
      /** Format: int32 */
      count: number | string;
      signals: components["schemas"]["Platform_TelemetryCorrelationSignal"][];
    };
    /** @description Result of a fresh runtime dependency probe. */
    Platform_DependencyProbeResult: {
      /** @description Stable identifier of the probed dependency (e.g., `postgres-connectivity`). */
      name: string;
      /** @description Whether the fresh dependency probe succeeded. */
      is_healthy: boolean;
      /** @description Human-readable operational summary free of secrets or PHI. */
      reason: string;
      /**
       * Format: date-time
       * @description UTC timestamp when the fresh probe completed.
       */
      checked_at_utc: string;
      /** @description Optional non-sensitive diagnostic detail (e.g., applied migration version). */
      detail?: null | string;
    };
    Platform_GxPDurableAuditVerificationResult: {
      verified: boolean;
      status: string;
      message: string;
      /** Format: int64 */
      verified_count: number | string;
      /** Format: int64 */
      latest_seal_sequence: number | string;
      merkle_root_sha256: string;
      /** Format: date-time */
      verified_at_utc: string;
      /** Format: int64 */
      broken_at_sequence?: null | number | string;
      failure_reason?: null | string;
      /**
       * Format: int64
       * @default 0
       */
      kernel_entries_verified: number | string;
      /**
       * Format: int64
       * @default 0
       */
      assure_entries_verified: number | string;
      schema_results?:
        | null
        | components["schemas"]["Platform_GxPSchemaAuditVerificationResult"][];
    };
    Platform_GxPEnrollmentRecord: {
      /** Format: uuid */
      enrollment_id: string;
      tenant_id: components["schemas"]["Platform_ClinicalTenantId"];
      study_id: components["schemas"]["Platform_ClinicalStudyId"];
      site_id: components["schemas"]["Platform_ClinicalSiteId"];
      participant_id: components["schemas"]["Platform_ClinicalParticipantId"];
      subject_code: string;
      status: components["schemas"]["Platform_GxPEnrollmentStatus"];
      /** Format: int32 */
      enrollment_number: null | number | string;
      /** Format: date-time */
      status_since_utc: string;
      audit_block_hash: string;
      /** Format: int64 */
      version_index: number | string;
    };
    Platform_GxPEnrollmentStatus: number;
    Platform_GxPModuleDescriptor: {
      module_name: string;
      schema_name: string;
      route_prefix: string;
    };
    Platform_GxPSchemaAuditVerificationResult: {
      schema_name: string;
      verified: boolean;
      status: string;
      /** Format: int64 */
      verified_count: number | string;
      schema_merkle_root_sha256: string;
      failure_reason?: null | string;
    };
    /** @description Logical operation family evaluated independently for readiness and request admission (`CORE-FEAT-749`, `CORE-FEAT-750`). */
    Platform_OperationFamily: number;
    /** @description Readiness snapshot for a single OperationFamily. */
    Platform_OperationFamilyReadiness: {
      /** @description The evaluated operation family. */
      family: components["schemas"]["Platform_OperationFamily"];
      /** @description Current readiness and admission state. */
      status: components["schemas"]["Platform_OperationFamilyStatus"];
      /** @description True when the family previously degraded and must pass an explicit fresh requalification pass before writes resume. */
      requires_requalification: boolean;
      /** @description Summary explaining the current readiness status. */
      reason: string;
      /**
       * Format: date-time
       * @description UTC timestamp of the evaluation.
       */
      evaluated_at_utc: string;
      /** @description Fresh dependency probe results contributing to this family's status. */
      dependencies: components["schemas"]["Platform_DependencyProbeResult"][];
      /** @description True only when the family is OperationFamilyStatus.Ready and does not require requalification. */
      is_admissible?: boolean;
    };
    /** @description Current readiness state for a single OperationFamily. */
    Platform_OperationFamilyStatus: number;
    Platform_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    Platform_RequalifyOperationFamilyRequest: {
      family: string;
      reason?: null | string;
    };
    Platform_ScopedOperationalReadinessResponse: {
      correlation_id: string;
      tenant_scope: string;
      host_name: string;
      active_release_digest: null | string;
      active_config_revision_id: null | string;
      overall_ready: boolean;
      /** Format: date-time */
      evaluated_at_utc: string;
      families: components["schemas"]["Platform_OperationFamilyReadiness"][];
    };
    /** @description Post-sanitization operational telemetry correlation record exposed to authorized tenant-scoped queries. */
    Platform_TelemetryCorrelationSignal: {
      signal_id: string;
      tenant_id: components["schemas"]["Platform_TenantId"];
      trace_id: string;
      span_id: null | string;
      parent_span_id: null | string;
      signal_type: string;
      operation_name: string;
      service_name: string;
      status: string;
      /** Format: date-time */
      recorded_at_utc: string;
      attributes: {
        [key: string]: string;
      };
    };
    /** @description Strongly-typed UUIDv7 identifier for a Tenant (isolation and customer contractual boundary). */
    Platform_TenantId: string;
  };
  responses: never;
  parameters: never;
  requestBodies: never;
  headers: never;
  pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
  PlatformHealthCheck: {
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
          "application/json": components["schemas"]["Platform_AnonymousTypeOfstringAndstring"];
        };
      };
    };
  };
  PlatformStatus: {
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
          "application/json": components["schemas"]["Platform_AnonymousTypeOfstringAndstring"];
        };
      };
    };
  };
  ListPlatformModules: {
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
          "application/json": components["schemas"]["Platform_CoreModulesResponse"];
        };
      };
    };
  };
  VerifyCoreAuditChain: {
    parameters: {
      query?: {
        entityName?: string;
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
          "application/json": components["schemas"]["Platform_GxPDurableAuditVerificationResult"];
        };
      };
    };
  };
  GetCoreAuditIntegrity: {
    parameters: {
      query?: {
        entityName?: string;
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
          "application/json": components["schemas"]["Platform_CoreAuditIntegrityResponse"];
        };
      };
    };
  };
  CheckCoreAuthority: {
    parameters: {
      query: {
        capability: string;
        scopeKey?: string;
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
          "application/json": components["schemas"]["Platform_CoreAuthorityCheckResponse"];
        };
      };
    };
  };
  EvaluateCoreAuthorityBatch: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CoreAuthorityBatchEvaluateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_CoreAuthorityBatchEvaluateResponse"];
        };
      };
    };
  };
  CoreChangeEnrollmentStatus: {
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
        "application/json": components["schemas"]["Platform_CoreChangeEnrollmentStatusHttpRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_GxPEnrollmentRecord"];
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
  GetCoreOperationalReadiness: {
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
          "application/json": components["schemas"]["Platform_ScopedOperationalReadinessResponse"];
        };
      };
    };
  };
  ListCoreOperationalIncidents: {
    parameters: {
      query?: {
        family?: string;
        scopeKey?: string;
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
        content?: never;
      };
    };
  };
  RequalifyCoreOperationFamily: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RequalifyOperationFamilyRequest"];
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
  ListCoreSignatureReceipts: {
    parameters: {
      query?: {
        target_entity?: string;
        target_entity_key?: string;
        signer_id?: string;
        from?: string;
        to?: string;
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
          "application/json": components["schemas"]["Platform_CoreSignatureReceiptsPageResponse"];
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
    };
  };
  VerifyCoreSignatureReceipt: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        signatureId: string;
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
          "application/json": components["schemas"]["Platform_CoreSignatureReceiptVerificationResponse"];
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
  GetCoreTelemetrySignals: {
    parameters: {
      query?: {
        trace_id?: string;
        signal_type?: string;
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
          "application/json": components["schemas"]["Platform_CoreTelemetrySignalsResponse"];
        };
      };
    };
  };
}
