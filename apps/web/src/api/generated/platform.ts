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
  "/api/v1/allocate/schemes": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateRegisterScheme"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/randomizations": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateAssignParticipant"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/allocations": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListBlindedAllocations"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/unblinding/emergency": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateEmergencyUnblinding"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/unblinding/evidence/{unblindingEventId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetRestrictedUnblindingEvidence"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/supply/receive": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateReceiveSupplyKit"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/supply/dispense": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateDispenseSupplyKit"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/supply/{kitId}/reconcile": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateReconcileSupplyKit"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/supply": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListSupplyKits"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/subjects/{subjectId}/randomize": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateRandomizeSubject"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/randomization/schemes": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListRandomizationSchemes"];
    put?: never;
    post: operations["AllocateDraftRandomizationScheme"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/randomization/schemes/{schemeId}/approve": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateApproveRandomizationScheme"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/validate-scan": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateValidateIpKitScan"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/reconcile-batch": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateReconcileIpKitBatch"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/seed-inventory": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateSeedIpKitInventory"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/certificates/{certificateId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetIpKitCertificate"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/kits/inventory/{studyId}/{siteId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetIpKitSiteInventory"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/apheresis": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtApheresis"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/milestone": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtMilestone"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/manufacturing-bind": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtManufacturingBind"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/bedside-verify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtBedsideVerify"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/infuse": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtInfuse"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/returns": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtReturns"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/destruction-certificate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtDestructionCertificate"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/verify-barcode": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateCgtVerifyBarcode"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/chain-of-custody/{studyId}/{subjectId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateCgtGetChainOfCustody"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/certificates/{studyId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateCgtListCertificates"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/rtsm/cgt/reconciliations/{studyId}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateCgtListReconciliations"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/parse-udi": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateParseDeviceUdi"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/inventory": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListDeviceInventory"];
    put?: never;
    post: operations["AllocateRegisterDeviceInventory"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/dispense": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateDispenseDevice"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/deficiencies": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListDeviceDeficiencies"];
    put?: never;
    post: operations["AllocateLogDeviceDeficiency"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/deficiencies/{deficiency_id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetDeviceDeficiency"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/quarantine": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateListDeviceQuarantines"];
    put?: never;
    post: operations["AllocateInitiateDeviceQuarantine"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/quarantine/release": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AllocateReleaseDeviceQuarantine"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/allocate/devices/investigation-summary": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AllocateGetDeviceInvestigationSummary"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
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
  "/api/v1/atlas/startup/greenlight": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AtlasEvaluateSiteGreenlight"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/startup/greenlight/certify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AtlasCertifySiteGreenlight"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/startup/studies/{studyKey}/sites/{siteKey}/greenlight": {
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
          siteKey: string;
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
            "application/json": components["schemas"]["Platform_SiteGreenlightStatus"];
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
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/delegation/grant": {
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
        path?: never;
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Platform_DoaAssignmentRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Platform_DoaPropagationReceipt"];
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
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/delegation/revoke": {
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
        path?: never;
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Platform_DoaRevocationRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Platform_DoaPropagationReceipt"];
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
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/delegation/studies/{studyKey}/sites/{siteKey}": {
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
          siteKey: string;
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
            "application/json": components["schemas"]["Platform_DoaPropagationReceipt"][];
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
  "/api/v1/atlas/monitoring/visits": {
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
        path?: never;
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Platform_MonitoringVisitRequest"];
        };
      };
      responses: {
        /** @description Created */
        201: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Platform_MonitoringVisitSummary"];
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
  "/api/v1/atlas/monitoring/visits/{visitId}/report": {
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
          visitId: string;
        };
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Platform_FileMonitoringReportRequest"];
        };
      };
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Platform_MonitoringVisitSummary"];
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
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/monitoring/studies/{studyKey}/visits": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          siteKey?: string;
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
            "application/json": components["schemas"]["Platform_MonitoringVisitSummary"][];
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
  "/api/v1/atlas/documents": {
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
        path?: never;
        cookie?: never;
      };
      requestBody: {
        content: {
          "application/json": components["schemas"]["Platform_FileEssentialDocumentBody"];
        };
      };
      responses: {
        /** @description Created */
        201: {
          headers: {
            [name: string]: unknown;
          };
          content: {
            "application/json": components["schemas"]["Platform_EssentialDocumentDescriptor"];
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
      };
    };
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/documents/{documentId}": {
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
          documentId: string;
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
            "application/json": components["schemas"]["Platform_EssentialDocumentDescriptor"];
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
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/documents/studies/{studyKey}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: {
      parameters: {
        query?: {
          siteKey?: string;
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
            "application/json": components["schemas"]["Platform_EssentialDocumentDescriptor"][];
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
  "/api/v1/atlas/documents/studies/{studyKey}/completeness": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AtlasGetDocumentCompleteness"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/documents/{documentId}/signature-evidence": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AtlasGetDocumentSignatureEvidence"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/webhooks/etmf": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AtlasEtmfCompletenessWebhook"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/webhooks/etmf/batch": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AtlasEtmfCompletenessBatchWebhook"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/sites/{siteId}/activate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["AtlasActivateSite"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/atlas/sites/{siteId}/compliance-status": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["AtlasGetSiteComplianceStatus"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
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
  "/api/v1/folio/esource": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["FolioListESource"];
    put?: never;
    post: operations["FolioAttestESource"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/folio/subjects/screen": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["FolioScreenSubject"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/folio/subjects/status": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["FolioTransitionSubjectStatus"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/folio/subjects": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["FolioListEnrollments"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/folio/coding/synonyms/validate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["FolioValidateSynonyms"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/folio/coding/synonyms/import": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["FolioImportSynonyms"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/folio/coding/synonyms": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["FolioGetActiveSynonyms"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/folio/coding/synonyms/jobs": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["FolioGetSynonymImportJobs"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/folio/coding/synonyms/{id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post?: never;
    delete: operations["FolioDeactivateSynonym"];
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/reference-ranges": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["LensListReferenceRanges"];
    put?: never;
    post: operations["LensCreateReferenceRange"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/central-labs/flags": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["LensFlagLabObservation"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/imaging/reviews": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["LensRecordImagingReview"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/telemetry": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["LensRecordTelemetry"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/reference-ranges/{id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["LensGetReferenceRange"];
    put: operations["LensReviseReferenceRange"];
    post?: never;
    delete: operations["LensDeleteReferenceRange"];
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/reference-ranges/{id}/deactivate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["LensDeactivateReferenceRange"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/labs/import/dry-run": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["LensLabImportPreview"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/labs/import/commit": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["LensLabImportCommit"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/labs/batch-status": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["LensLabImportJobs"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/labs/batch-status/{id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["LensLabImportJob"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/labs/convert-unit": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["LensConvertLabUnit"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/labs/loinc-catalog": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["LensLoincCatalog"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/labs/toxicity/review-queue": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["LensListStagedAeReviewQueue"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/labs/toxicity/review/{review_id}/action": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["LensActionStagedAeReview"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/lens/labs/toxicity/evaluate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["LensEvaluateLabToxicity"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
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
    Platform_AnonymousTypeOfstringAndstring: {
      status: null | string;
      service: null | string;
    };
    Platform_ApproveSchemeHttpRequest: {
      reason_for_change?: null | string;
    };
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
    Platform_AtlasArtifactCompletenessItem: {
      artifact_code: null | string;
      artifact_name: string;
      scope: string;
      status: string;
      /** Format: uuid */
      document_id: null | string;
      /** Format: int64 */
      version_index: null | number | string;
    };
    Platform_AtlasFilingCompletenessReport: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: null | components["schemas"]["Platform_ClinicalSiteId"];
      taxonomy_edition: string;
      is_complete: boolean;
      /** Format: int32 */
      expected_count: number | string;
      /** Format: int32 */
      present_count: number | string;
      /** Format: double */
      completeness_percentage: number | string;
      present_artifacts: string[];
      missing_artifacts: string[];
      items: components["schemas"]["Platform_AtlasArtifactCompletenessItem"][];
      /** Format: date-time */
      evaluated_at_utc: string;
    };
    Platform_AtlasOperationEnvelopeResponse: {
      status: string;
      message: string;
    };
    Platform_AtlasSiteCode: unknown;
    Platform_AtlasStudyCode: unknown;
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
    Platform_BlindedAllocationSummary: {
      /** Format: uuid */
      allocation_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      kit_reference: string;
      stratum_key: string;
      /** Format: int32 */
      sequence_number: number | string;
      audit_block_hash: string;
      /** Format: date-time */
      allocated_at_utc: string;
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
    Platform_BulkLabRangeDryRunRequest: {
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key?: null | components["schemas"]["Platform_ClinicalSiteId"];
      /** @default CENTRAL */
      lab_source: string;
      /** @default lab_ranges.csv */
      file_name: string;
      file_content_base64?: null | string;
      raw_file_content?: null | string;
    };
    Platform_BulkLabRangeDryRunResponse: {
      is_success: boolean;
      /** Format: int32 */
      total_rows: number | string;
      /** Format: int32 */
      valid_rows: number | string;
      /** Format: int32 */
      invalid_rows: number | string;
      /** Format: int32 */
      loinc_mapped_count: number | string;
      /** Format: int32 */
      unit_converted_count: number | string;
      rows: components["schemas"]["Platform_BulkLabRangeRowPreview"][];
      summary: string;
      dry_run_id: string;
    };
    Platform_BulkLabRangeImportCommitRequest: {
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      dry_run_id?: null | string;
      site_key?: null | components["schemas"]["Platform_ClinicalSiteId"];
      /** @default CENTRAL */
      lab_source: string;
      /** @default lab_ranges.csv */
      file_name: string;
      file_content_base64?: null | string;
      raw_file_content?: null | string;
      /** @default Bulk laboratory range import */
      reason_for_change: string;
    };
    Platform_BulkLabRangeImportJobResponse: {
      job_id: string;
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: null | components["schemas"]["Platform_ClinicalSiteId"];
      file_name: string;
      file_type: string;
      status: string;
      /** Format: int32 */
      total_rows: number | string;
      /** Format: int32 */
      success_rows: number | string;
      /** Format: int32 */
      error_rows: number | string;
      error_summary_json: null | string;
      preview_summary_json: null | string;
      reason_for_change: string;
      submitted_by: string;
      /** Format: date-time */
      submitted_at: string;
      /** Format: date-time */
      completed_at: null | string;
    };
    Platform_BulkLabRangeRowPreview: {
      /** Format: int32 */
      row_number: number | string;
      is_valid: boolean;
      test_code: string;
      test_name: string;
      source: string;
      site_key: null | components["schemas"]["Platform_ClinicalSiteId"];
      sex_applicability: string;
      /** Format: double */
      age_low: null | number | string;
      /** Format: double */
      age_high: null | number | string;
      unit: string;
      normalized_unit: string;
      /** Format: double */
      low_bound: null | number | string;
      /** Format: double */
      high_bound: null | number | string;
      /** Format: double */
      converted_low_bound: null | number | string;
      /** Format: double */
      converted_high_bound: null | number | string;
      /** Format: double */
      critical_low: null | number | string;
      /** Format: double */
      critical_high: null | number | string;
      loinc_code: null | string;
      /** Format: double */
      conversion_factor: null | number | string;
      errors: string[];
      warnings: string[];
    };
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
    Platform_CgtApheresisCreateRequest: {
      study_code: string;
      collection_site_code: string;
      subject_code: string;
      din?: null | string;
      /** Format: date-time */
      collection_timestamp?: null | string;
      apheresis_bag_identifier?: null | string;
      /** Format: double */
      volume_ml?: null | number | string;
      /** Format: double */
      cell_count_billions?: null | number | string;
      custodian_id?: null | string;
      custodian_name?: null | string;
      custodian_role?: null | string;
      notes?: null | string;
    };
    Platform_CgtBarcodeVerifyRequest: {
      barcode_payload: string;
      expected_subject_code?: null | string;
      expected_din?: null | string;
      expected_batch_id?: null | string;
    };
    Platform_CgtBedsideVerificationRequest: {
      study_code: string;
      site_code: string;
      subject_code: string;
      din: string;
      batch_id: null | string;
      bag_barcode_payload: string;
      patient_wristband_id: string;
      primary_verifier_id: string;
      primary_verifier_name?: null | string;
      primary_verifier_role?: null | string;
      /** @default  */
      primary_signature_token: string;
      /** @default  */
      secondary_verifier_id: string;
      secondary_verifier_name?: null | string;
      secondary_verifier_role?: null | string;
      /** @default  */
      secondary_signature_token: string;
      notes?: null | string;
    };
    Platform_CgtDestructionCertificateCreateRequest: {
      study_code: string;
      site_code: string;
      lot_number: string;
      kit_numbers: string[];
      vial_identifiers: string[];
      destruction_reason: string;
      destruction_method: string;
      destruction_facility: string;
      witness_1_id: string;
      witness_1_name?: null | string;
      witness_1_role?: null | string;
      /** @default  */
      witness_1_signature_token: string;
      /** @default  */
      witness_2_id: string;
      witness_2_name?: null | string;
      witness_2_role?: null | string;
      /** @default  */
      witness_2_signature_token: string;
      /**
       * Format: int32
       * @default 1
       */
      quantity_destroyed: number | string;
      /** Format: double */
      residual_volume_ml?: null | number | string;
      subject_code?: null | string;
      din?: null | string;
      /** Format: uuid */
      coc_id?: null | string;
      notes?: null | string;
    };
    Platform_CgtInfusionExecuteRequest: {
      study_code: string;
      site_code: string;
      subject_code: string;
      /** Format: uuid */
      chain_of_custody_id: string;
      unlock_token: string;
      primary_verifier_id: string;
      /** Format: date-time */
      infusion_start?: null | string;
      /** Format: date-time */
      infusion_end?: null | string;
      /** Format: double */
      volume_infused_ml?: null | number | string;
      /** @default false */
      adverse_event_observed: boolean;
      notes?: null | string;
    };
    Platform_CgtManufacturingBindRequest: {
      study_code: string;
      /** Format: uuid */
      chain_of_custody_id: string;
      batch_id: string;
      manufacturing_facility_id: string;
      /** Format: date-time */
      synthesis_start?: null | string;
      /** Format: date-time */
      synthesis_end?: null | string;
      release_qc_status?: null | string;
      qualified_person_signoff_id?: null | string;
      notes?: null | string;
    };
    Platform_CgtMilestoneCreateRequest: {
      study_code: string;
      /** Format: uuid */
      chain_of_custody_id: string;
      stage: string;
      milestone_type: string;
      /** Format: date-time */
      timestamp?: null | string;
      location_name?: null | string;
      facility_id?: null | string;
      /** Format: double */
      latitude?: null | number | string;
      /** Format: double */
      longitude?: null | number | string;
      /** Format: double */
      temperature_celsius?: null | number | string;
      custodian_id?: null | string;
      custodian_name?: null | string;
      custodian_role?: null | string;
      carrier?: null | string;
      tracking_number?: null | string;
      /** @default true */
      seal_intact: boolean;
      seal_id?: null | string;
      dry_shipper_id?: null | string;
      notes?: null | string;
    };
    Platform_CgtVialReturnReconciliationRequest: {
      study_code: string;
      site_code: string;
      subject_code: string;
      kit_number: string;
      vial_identifier: string;
      /**
       * Format: int32
       * @default 1
       */
      returned_quantity: number | string;
      /**
       * Format: int32
       * @default 0
       */
      intact_vials: number | string;
      /**
       * Format: int32
       * @default 1
       */
      used_vials: number | string;
      /** Format: double */
      residual_volume_ml?: null | number | string;
      logged_by?: null | string;
      notes?: null | string;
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
    Platform_ClinicalSiteId: {
      /** Format: uuid */
      value?: string;
      is_empty?: boolean;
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
    Platform_CloseCapaRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      resolution_reason: null | string;
    };
    Platform_ComplianceStatusResponse: {
      study_key: components["schemas"]["Platform_AtlasStudyCode"];
      site_key: null | components["schemas"]["Platform_AtlasSiteCode"];
      milestone: string;
      is_complete: boolean;
      missing_documents: string[];
      /** @default false */
      is_activated: boolean;
      /** Format: date-time */
      activated_at?: null | string;
      activated_by?: null | string;
    };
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
    Platform_CoreTelemetrySignalsResponse: {
      correlation_id: string;
      tenant_scope: string;
      trace_id_filter: null | string;
      signal_type_filter: null | string;
      /** Format: int32 */
      count: number | string;
      signals: components["schemas"]["Platform_TelemetryCorrelationSignal"][];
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
    Platform_DemographicsPayload: {
      name: null | string;
      birthdate: null | string;
      gender: null | string;
      race: null | string;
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
    Platform_DeviceDeficiencyCreateRequest: {
      study_code: string;
      site_code: string;
      udi_di: string;
      lot_number: string;
      deficiency_description: string;
      /** Format: date-time */
      incident_date: string;
      /** Format: date-time */
      awareness_date: string;
      subject_code?: null | string;
      device_inventory_id?: null | string;
      serial_number?: null | string;
      /** @default Investigational Medical Device */
      device_name: string;
      /** @default MALFUNCTION */
      deficiency_type: string;
      /** @default false */
      could_lead_to_sade: boolean;
      /** @default false */
      patient_involved: boolean;
      /** @default NONE */
      health_impact: string;
      /** @default QUARANTINED_AT_SITE */
      action_taken_device: string;
      /** @default false */
      device_returned_to_sponsor: boolean;
      return_tracking_number?: null | string;
      /** @default DEVICE_SERIAL */
      quarantine_scope: string;
      /** @default Report investigational medical device deficiency / malfunction */
      reason_for_change: string;
      signature_token?: null | string;
    };
    Platform_DeviceDispensationRequest: {
      study_code: string;
      site_code: string;
      subject_code: string;
      device_inventory_id?: null | string;
      serial_number?: null | string;
      scanned_barcode?: null | string;
      /** @default Investigational device dispensation to participant */
      reason_for_change: string;
    };
    Platform_DeviceInventoryCreateRequest: {
      study_code: string;
      site_code: string;
      brand_name: string;
      udi_di: string;
      lot_number: string;
      serial_number?: null | string;
      device_identifier?: null | string;
      device_model?: null | string;
      /** @default THERAPEUTIC */
      device_type: string;
      /** @default CLASS_IIA */
      device_classification: string;
      raw_barcode?: null | string;
      /** Format: date-time */
      expiration_date?: null | string;
      /** Format: date-time */
      manufacturing_date?: null | string;
      software_version?: null | string;
      /**
       * Format: int32
       * @default 1
       */
      quantity: number | string;
      /** @default Investigational medical device inventory intake */
      reason_for_change: string;
    };
    Platform_DeviceQuarantineCreateRequest: {
      study_code: string;
      site_code: string;
      reason: string;
      /** @default DEVICE_SERIAL */
      scope: string;
      device_inventory_id?: null | string;
      lot_number?: null | string;
      serial_number?: null | string;
      /** @default Initiate medical device quarantine */
      reason_for_change: string;
    };
    Platform_DeviceQuarantineReleaseRequest: {
      quarantine_id: string;
      release_justification: string;
      signature_token: string;
      /** @default Authorized medical device quarantine release */
      reason_for_change: string;
    };
    Platform_DisclosureAuditResponse: {
      items: components["schemas"]["Platform_ConsentDisclosureAuditRecord"][];
    };
    Platform_DoaAssignmentRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      assignee_actor_id: string;
      capability: string;
      scope_key: null | string;
      signer_display_name: string;
      signing_intent: string;
      reason_for_change: string;
      signature_token_id?: null | string;
    };
    Platform_DoaPropagationReceipt: {
      /** Format: uuid */
      assignment_record_id: string;
      assignee_actor_id: string;
      capability: string;
      scope_key: null | string;
      status: string;
      effective_immediately: boolean;
      /** Format: double */
      propagation_latency_ms: number | string;
      signature_receipt_id: string;
      audit_block_hash: string;
      /** Format: date-time */
      recorded_at_utc: string;
    };
    Platform_DoaRevocationRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      assignee_actor_id: string;
      capability: string;
      scope_key: null | string;
      signer_display_name: string;
      signing_intent: string;
      reason_for_change: string;
      signature_token_id?: null | string;
    };
    Platform_EditCheckRegressionCase: {
      rule_id: string;
      target_form_code: string;
      expected_triggered: boolean;
      observed_triggered: boolean;
    };
    Platform_EmergencyUnblindingReceipt: {
      /** Format: uuid */
      unblinding_event_id: string;
      /** Format: uuid */
      allocation_id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      treatment_arm_code: string;
      treatment_arm_label: string;
      signature_receipt_id: string;
      signature_hash: string;
      audit_block_hash: string;
      /** Format: date-time */
      unblinded_at_utc: string;
    };
    Platform_EmergencyUnblindingRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      allocation_id: string;
      signer_display_name: string;
      clinical_justification: string;
      step_up_verification_token: string;
      reason_for_change: string;
    };
    Platform_EssentialDocumentDescriptor: {
      /** Format: uuid */
      document_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      tmf_zone_code: string;
      title: string;
      file_name: string;
      content_type: string;
      /** Format: int64 */
      size_bytes: number | string;
      sha256_digest: string;
      storage_key: string;
      audit_block_hash: string;
      /** Format: date-time */
      filed_at_utc: string;
      /** Format: int32 */
      tmf_zone?: null | number | string;
      tmf_section?: null | string;
      artifact_name?: null | string;
      /** @default APPROVED */
      status: string;
      /**
       * Format: int64
       * @default 1
       */
      version_index: number | string;
      signer?: null | string;
      /** Format: date-time */
      signed_at_utc?: null | string;
      signature_receipt_id?: null | string;
      signature_manifestation?: null | string;
    };
    Platform_EssentialDocumentSignatureEvidence: {
      /** Format: uuid */
      document_id: string;
      tmf_zone_code: string;
      artifact_name: string;
      /** Format: int64 */
      version_index: number | string;
      status: string;
      sha256_digest: string;
      audit_block_hash: string;
      is_signed: boolean;
      signer: null | string;
      /** Format: date-time */
      signed_at_utc: null | string;
      signature_receipt_id: null | string;
      signature_manifestation: null | string;
      /** Format: date-time */
      filed_at_utc: string;
    };
    Platform_EtmfCompletenessBatchWebhookPayload: unknown;
    Platform_EtmfCompletenessWebhookPayload: unknown;
    Platform_EvaluateConsentDisclosureRequest: {
      /** Format: uuid */
      participant_key: string;
      /** Format: uuid */
      site_key: null | string;
      recipient_id: string;
      outcome: components["schemas"]["Platform_ConsentDisclosureOutcome"];
      policy_id: string;
      policy_version: string;
      purpose_of_use: string;
      reason_for_change: string;
      consent_directive_id?: null | string;
      data_categories?: null | string[];
      denial_code?: null | string;
      delegated_client_id?: null | string;
    };
    Platform_FileEssentialDocumentBody: {
      /** Format: uuid */
      study_key: string;
      /** Format: uuid */
      site_key: string;
      tmf_zone_code: string;
      title: string;
      file_name: string;
      content_type: string;
      content_base64: string;
      reason_for_change: string;
      status?: null | string;
      signer?: null | string;
      /** Format: date-time */
      signed_at_utc?: null | string;
      signature_receipt_id?: null | string;
      signature_manifestation?: null | string;
    };
    Platform_FileMonitoringReportRequest: {
      findings: string[];
      reason_for_change: string;
    };
    Platform_FolioESourceAttestationRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      form_id: string;
      source_system: string;
      external_record_id: string;
      payload_canonical_json: string;
      signer_display_name: string;
      reason_for_change: string;
    };
    Platform_FolioESourceSummary: {
      /** Format: uuid */
      attestation_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      form_id: string;
      source_system: string;
      external_record_id: string;
      payload_sha256: string;
      signature_receipt_id: string;
      audit_block_hash: string;
      /** Format: date-time */
      attested_at_utc: string;
    };
    Platform_FolioScreenSubjectRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      subject_code: string;
      reason_for_change: string;
      /** Format: date-time */
      screened_at_utc?: null | string;
    };
    Platform_FolioTransitionSubjectStatusRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      /** Format: uuid */
      enrollment_id: string;
      target_status: components["schemas"]["Platform_GxPEnrollmentStatus"];
      reason_for_change: string;
      /** Format: date-time */
      effective_at_utc?: null | string;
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
    Platform_InspectionBinderRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      signer_display_name: null | string;
      reason_for_change: string;
      study_code?: null | string;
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
    Platform_IpKitBatchReconciliationRequest: {
      study_code: string;
      site_code: string;
      items: components["schemas"]["Platform_IpKitItemReconcileRequest"][];
      processed_by?: null | string;
      notes?: null | string;
      /** @default Batch IP kit reconciliation */
      reason_for_change: string;
    };
    Platform_IpKitCertificateResponse: {
      certificate_id: string;
      batch_id: string;
      batch_number: string;
      study_code: string;
      site_code: string;
      issued_by: string;
      /** Format: date-time */
      issued_at: string;
      kit_numbers: string[];
      digital_signature: string;
    };
    Platform_IpKitInventoryResponse: {
      kit_number: string;
      study_code: string;
      site_code: string;
      lot_number: string;
      /** Format: date-time */
      expiration_date: string;
      status: string;
      /** Format: double */
      residual_volume_ml?: null | number | string;
      /** Format: double */
      residual_volume_percentage?: null | number | string;
    };
    Platform_IpKitItemReconcileRequest: {
      kit_number: string;
      lot_number: string;
      expected_lot_number: string;
      /** Format: double */
      residual_volume_ml: null | number | string;
      /** Format: double */
      residual_volume_percentage: null | number | string;
      disposition: string;
      disposition_reason: string;
      notes?: null | string;
    };
    Platform_IpKitItemResponse: {
      kit_number: string;
      lot_number: string;
      expected_lot_number: string;
      /** Format: double */
      residual_volume_ml: null | number | string;
      /** Format: double */
      residual_volume_percentage: null | number | string;
      disposition: string;
      disposition_reason: string;
      is_quarantined: boolean;
    };
    Platform_IpKitReconciliationBatchResponse: {
      batch_id: string;
      batch_number: string;
      study_code: string;
      site_code: string;
      processed_by: string;
      /** Format: date-time */
      processed_at: string;
      /** Format: int32 */
      total_kits: number | string;
      /** Format: int32 */
      quarantined_kits: number | string;
      certificate_id: string;
      items: components["schemas"]["Platform_IpKitItemResponse"][];
      certificate: components["schemas"]["Platform_IpKitCertificateResponse"];
    };
    Platform_IpKitScanValidateRequest: {
      kit_number: string;
      study_code: string;
      site_code: string;
      scanned_lot_number?: null | string;
    };
    Platform_IpKitScanValidateResponse: {
      kit_number: string;
      expected_lot_number: string;
      scanned_lot_number: null | string;
      is_lot_match: boolean;
      is_valid: boolean;
      status: string;
      message: string;
    };
    Platform_IpKitSeedItem: {
      kit_number: string;
      lot_number: string;
      /** Format: date-time */
      expiration_date: string;
      status?: null | string;
      /** Format: double */
      residual_volume_ml?: null | number | string;
      /** Format: double */
      residual_volume_percentage?: null | number | string;
      treatment_arm?: null | string;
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
    Platform_LabToxicityEvaluateRequest: {
      test_code: string;
      /** Format: double */
      value: number | string;
      unit: string;
      /** Format: double */
      ref_low?: null | number | string;
      /** Format: double */
      ref_high?: null | number | string;
      /** Format: double */
      baseline_value?: null | number | string;
      /** Format: date-time */
      evaluated_at?: null | string;
      study_key?: null | components["schemas"]["Platform_ClinicalStudyId"];
    };
    Platform_LabToxicityEvaluateResponse: {
      test_code: string;
      test_name: string;
      /** Format: double */
      observed_value: number | string;
      unit: string;
      /** Format: int32 */
      ctcae_grade: number | string;
      grading_scale: string;
      toxicity_description: string;
      is_critical_ae_trigger: boolean;
      is_hys_law_warning: boolean;
      is_delta_check_alert: boolean;
      /** Format: double */
      delta_percentage: null | number | string;
    };
    Platform_LensImagingReview: {
      /** Format: uuid */
      review_id: string;
      requires_chair_review: boolean;
      /** Format: double */
      diameter_difference_percent: number | string;
    };
    Platform_LensImagingReviewRequest: {
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      /** Format: uuid */
      artifact_revision_id: string;
      /** Format: uuid */
      deidentification_certificate_id: string;
      /** Format: uuid */
      adjudication_session_id: string;
      reason_for_change: string;
    };
    Platform_LensLabClassification: number;
    Platform_LensLabFlag: {
      /** Format: uuid */
      observation_revision_id: string;
      /** Format: uuid */
      reference_range_id: string;
      classification: components["schemas"]["Platform_LensLabClassification"];
      /** Format: int64 */
      range_version: number | string;
    };
    Platform_LensLabFlagRequest: {
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      /** Format: uuid */
      observation_revision_id: string;
      /** Format: uuid */
      reference_range_id: string;
      test_code: string;
      unit: string;
      /** Format: double */
      value: number | string;
      reason_for_change: string;
      sex?: null | string;
      /** Format: double */
      age_years?: null | number | string;
    };
    Platform_LensRecordReceipt: {
      /** Format: uuid */
      id: string;
      /** Format: date-time */
      recorded_at: string;
    };
    Platform_LensReferenceRangeRequest: {
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: null | components["schemas"]["Platform_ClinicalSiteId"];
      test_code: string;
      unit: string;
      /** Format: double */
      low: null | number | string;
      /** Format: double */
      high: null | number | string;
      /** Format: double */
      critical_low: null | number | string;
      /** Format: double */
      critical_high: null | number | string;
      reason_for_change: string;
      loinc_code?: null | string;
      sex?: null | string;
      /** Format: double */
      minimum_age_years?: null | number | string;
      /** Format: double */
      maximum_age_years?: null | number | string;
      test_name?: null | string;
      source?: null | string;
      normalized_unit?: null | string;
    };
    Platform_LensReferenceRangeRevisionRequest: {
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: null | components["schemas"]["Platform_ClinicalSiteId"];
      /** Format: int64 */
      expected_version: number | string;
      reason_for_change: string;
      replacement:
        null | components["schemas"]["Platform_LensReferenceRangeRequest"];
    };
    Platform_LensReferenceRangeSummary: {
      /** Format: uuid */
      id: string;
      /** Format: int64 */
      version: number | string;
      is_active: boolean;
      interval: components["schemas"]["Platform_LensReferenceRangeRequest"];
    };
    Platform_LensTelemetryRequest: {
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      /** Format: uuid */
      observation_revision_id: string;
      device_identifier: string;
      channel: string;
      /** Format: date-time */
      recorded_at: string;
      reason_for_change: string;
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
    Platform_LoincCatalogItemResponse: {
      test_code: string;
      test_name: string;
      loinc_code: string;
      standard_unit: string;
      category: string;
      /** Format: double */
      molecular_weight: null | number | string;
    };
    Platform_LoincCatalogResponse: {
      items: components["schemas"]["Platform_LoincCatalogItemResponse"][];
      /** Format: int32 */
      total_count: number | string;
    };
    Platform_MonitoringVisitRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      visit_type: string;
      monitor_actor_id: string;
      /** Format: date-time */
      scheduled_date_utc: string;
      findings: null | string[];
      reason_for_change: string;
    };
    Platform_MonitoringVisitSummary: {
      /** Format: uuid */
      visit_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      visit_type: string;
      monitor_actor_id: string;
      status: string;
      /** Format: date-time */
      scheduled_date_utc: string;
      /** Format: date-time */
      completed_at_utc: null | string;
      findings: string[];
      audit_block_hash: string;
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
    Platform_RandomizationAssignmentRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      scheme_id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      stratum_key: string;
      kit_reference: string;
      reason_for_change: string;
    };
    Platform_RandomizationReceipt: {
      /** Format: uuid */
      allocation_id: string;
      kit_reference: string;
      stratum_key: string;
      /** Format: int32 */
      sequence_number: number | string;
      audit_block_hash: string;
      /** Format: date-time */
      allocated_at_utc: string;
    };
    Platform_RandomizationResponse: {
      /** Format: uuid */
      randomization_id: string;
      subject_code: string;
      study_code: string;
      /** Format: int32 */
      scheme_version: number | string;
      stratum_key: string;
      kit_number: null | string;
      status: string;
      /** Format: date-time */
      randomized_at: string;
    };
    Platform_RandomizationSchemeDraftRequest: {
      study_code: string;
      method: string;
      arms: {
        [key: string]: number | string;
      };
      stratification_factors?: null | {
        [key: string]: string[];
      };
      block_sizes?: null | (number | string)[];
      /** Format: int32 */
      slots_per_stratum?: null | number | string;
      /** Format: double */
      preferred_arm_probability?: null | number | string;
      /** @default false */
      requires_kit: boolean;
      reason_for_change?: null | string;
    };
    Platform_RandomizationSchemeRegistration: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      scheme_code: string;
      /** Format: int32 */
      block_size: number | string;
      arms: components["schemas"]["Platform_TreatmentArmDefinition"][];
      reason_for_change: string;
    };
    Platform_RandomizationSchemeResponse: {
      /** Format: uuid */
      id: string;
      study_code: string;
      /** Format: int32 */
      version: number | string;
      method: string;
      status: string;
      arms: {
        [key: string]: number | string;
      };
      stratification_factors: {
        [key: string]: string[];
      };
      block_sizes: (number | string)[];
      /** Format: int32 */
      slots_per_stratum: number | string;
      /** Format: double */
      preferred_arm_probability: number | string;
      requires_kit: boolean;
      /** Format: int32 */
      list_size: number | string;
      configuration_hash: string;
      drafted_by: string;
      /** Format: date-time */
      drafted_at: string;
      approved_by: null | string;
      /** Format: date-time */
      approved_at: null | string;
      /** Format: date-time */
      retired_at: null | string;
      /**
       * Format: int32
       * @default 0
       */
      arm_count: number | string;
    };
    Platform_RandomizationSchemeSummary: {
      /** Format: uuid */
      scheme_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      scheme_code: string;
      /** Format: int32 */
      block_size: number | string;
      /** Format: int32 */
      arm_count: number | string;
      audit_block_hash: string;
      /** Format: date-time */
      registered_at_utc: string;
    };
    Platform_RandomizeSubjectRequest: {
      stratification_factors?: null | {
        [key: string]: string;
      };
      site_code?: null | string;
      reason_for_change?: null | string;
      study_code?: null | string;
    };
    Platform_ReasonRequest: {
      reason: string;
    };
    Platform_ReconcileKitRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      reason_for_change: string;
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
    Platform_RequalifyOperationFamilyRequest: {
      family: string;
      reason?: null | string;
    };
    Platform_RequireReconsentRequest: {
      template_code: string;
      required_revision: string;
      reason: string;
    };
    Platform_RestrictedUnblindingEvidenceSummary: {
      /** Format: uuid */
      unblinding_event_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      allocation_id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      signer_display_name: string;
      clinical_justification: string;
      signature_receipt_id: string;
      signature_hash: string;
      audit_block_hash: string;
      /** Format: date-time */
      unblinded_at_utc: string;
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
    Platform_SeedInventoryRequest: {
      study_code: string;
      site_code: string;
      kits: components["schemas"]["Platform_IpKitSeedItem"][];
    };
    Platform_SiteActivationRequest: unknown;
    Platform_SiteGreenlightRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      country_code: string;
      regulatory_approved: boolean;
      contract_executed: boolean;
      essential_documents_filed: boolean;
      staff_delegated: boolean;
      training_complete: boolean;
      supply_ready: boolean;
      reason_for_change: string;
      study_code?: null | string;
      site_code?: null | string;
      /** @default false */
      is_overridden: boolean;
      override_justification?: null | string;
    };
    Platform_SiteGreenlightStatus: {
      /** Format: uuid */
      greenlight_record_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      country_code: string;
      /** Format: int32 */
      completed_facet_count: number | string;
      is_greenlit: boolean;
      status: string;
      audit_block_hash: string;
      /** Format: date-time */
      evaluated_at_utc: string;
      study_code?: null | string;
      site_code?: null | string;
      greenlight_token?: null | string;
      certified_by?: null | string;
      /** Format: date-time */
      certified_at_utc?: null | string;
      signature_receipt_id?: null | string;
      /** @default false */
      is_overridden: boolean;
      unfulfilled_facets?: null | string[];
    };
    Platform_StagedAdverseEventActionRequest: {
      action: string;
      reason_for_change: string;
      investigator_notes?: null | string;
    };
    Platform_StagedAdverseEventActionResponse: {
      id: string;
      review_status: string;
      action_taken: string;
      message: string;
      /** Format: date-time */
      timestamp: string;
    };
    Platform_StagedAdverseEventReviewResponse: {
      id: string;
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: null | components["schemas"]["Platform_ClinicalSiteId"];
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      visit_key: null | string;
      observation_revision_id: null | string;
      test_code: string;
      test_name: string;
      /** Format: double */
      lab_value: number | string;
      unit: string;
      /** Format: int32 */
      ctcae_grade: number | string;
      grading_scale: string;
      toxicity_term: string;
      clinical_description: string;
      is_hys_law_warning: boolean;
      is_delta_check_alert: boolean;
      /** Format: double */
      delta_percentage: null | number | string;
      review_status: string;
      reviewed_by: null | string;
      /** Format: date-time */
      reviewed_at: null | string;
      investigator_notes: null | string;
      /** Format: int64 */
      version_index: number | string;
      is_deleted: boolean;
      /** Format: date-time */
      created_at: string;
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
    Platform_SupplyKitCustodySummary: {
      /** Format: uuid */
      kit_id: string;
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      kit_reference: string;
      lot_number: string;
      status: string;
      dispensed_to_participant_key:
        null | components["schemas"]["Platform_ClinicalParticipantId"];
      /** Format: date-time */
      expires_at_utc: string;
      audit_block_hash: string;
      /** Format: date-time */
      updated_at_utc: string;
    };
    Platform_SupplyKitDispenseRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      /** Format: uuid */
      kit_id: string;
      participant_key: components["schemas"]["Platform_ClinicalParticipantId"];
      reason_for_change: string;
    };
    Platform_SupplyKitReceiptRequest: {
      tenant_key: components["schemas"]["Platform_ClinicalTenantId"];
      study_key: components["schemas"]["Platform_ClinicalStudyId"];
      site_key: components["schemas"]["Platform_ClinicalSiteId"];
      kit_reference: string;
      lot_number: string;
      /** Format: date-time */
      expires_at_utc: string;
      reason_for_change: string;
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
    Platform_TreatmentArmDefinition: {
      arm_code: string;
      arm_label: string;
      /** Format: int32 */
      allocation_ratio: number | string;
    };
    Platform_UdiParseRequest: {
      raw_barcode: string;
    };
    Platform_UnitConversionRequest: {
      test_code: string;
      /** Format: double */
      value: number | string;
      from_unit: string;
      to_unit: string;
    };
    Platform_UnitConversionResponse: {
      test_code: string;
      /** Format: double */
      input_value: number | string;
      /** Format: double */
      converted_value: number | string;
      from_unit: string;
      to_unit: string;
      /** Format: double */
      factor: number | string;
      loinc_code: null | string;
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
  AllocateRegisterScheme: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RandomizationSchemeRegistration"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationSchemeSummary"];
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
  AllocateAssignParticipant: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RandomizationAssignmentRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationReceipt"];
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
  AllocateListBlindedAllocations: {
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
          "application/json": components["schemas"]["Platform_BlindedAllocationSummary"][];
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
  AllocateEmergencyUnblinding: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_EmergencyUnblindingRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_EmergencyUnblindingReceipt"];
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
    };
  };
  AllocateGetRestrictedUnblindingEvidence: {
    parameters: {
      query: {
        studyKey: string;
      };
      header?: never;
      path: {
        unblindingEventId: string;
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
          "application/json": components["schemas"]["Platform_RestrictedUnblindingEvidenceSummary"];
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
    };
  };
  AllocateReceiveSupplyKit: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SupplyKitReceiptRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SupplyKitCustodySummary"];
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
  AllocateDispenseSupplyKit: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SupplyKitDispenseRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SupplyKitCustodySummary"];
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
  AllocateReconcileSupplyKit: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        kitId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_ReconcileKitRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SupplyKitCustodySummary"];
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
  AllocateListSupplyKits: {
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
          "application/json": components["schemas"]["Platform_SupplyKitCustodySummary"][];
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
  AllocateRandomizeSubject: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
      };
      header?: never;
      path: {
        subjectId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RandomizeSubjectRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationResponse"];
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
  AllocateListRandomizationSchemes: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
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
          "application/json": components["schemas"]["Platform_RandomizationSchemeResponse"][];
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
  AllocateDraftRandomizationScheme: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_RandomizationSchemeDraftRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationSchemeResponse"];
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
  AllocateApproveRandomizationScheme: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        schemeId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Platform_ApproveSchemeHttpRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_RandomizationSchemeResponse"];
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
  AllocateValidateIpKitScan: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_IpKitScanValidateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_IpKitScanValidateResponse"];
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
  AllocateReconcileIpKitBatch: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_IpKitBatchReconciliationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_IpKitReconciliationBatchResponse"];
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
  AllocateSeedIpKitInventory: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SeedInventoryRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_IpKitInventoryResponse"][];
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
  AllocateGetIpKitCertificate: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        certificateId: string;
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
          "application/json": components["schemas"]["Platform_IpKitCertificateResponse"];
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
  AllocateGetIpKitSiteInventory: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyId: string;
        siteId: string;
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
          "application/json": components["schemas"]["Platform_IpKitInventoryResponse"][];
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
  AllocateCgtApheresis: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtApheresisCreateRequest"];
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
  AllocateCgtMilestone: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtMilestoneCreateRequest"];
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
  AllocateCgtManufacturingBind: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtManufacturingBindRequest"];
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
  AllocateCgtBedsideVerify: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtBedsideVerificationRequest"];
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
  AllocateCgtInfuse: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtInfusionExecuteRequest"];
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
  AllocateCgtReturns: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtVialReturnReconciliationRequest"];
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
  AllocateCgtDestructionCertificate: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtDestructionCertificateCreateRequest"];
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
  AllocateCgtVerifyBarcode: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_CgtBarcodeVerifyRequest"];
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
  AllocateCgtGetChainOfCustody: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyId: string;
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
  AllocateCgtListCertificates: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyId: string;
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
  AllocateCgtListReconciliations: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyId: string;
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
  AllocateParseDeviceUdi: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_UdiParseRequest"];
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
  AllocateListDeviceInventory: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
        site_code?: string;
        site_id?: string;
        status?: string;
        udi_di?: string;
        lot_number?: string;
        serial_number?: string;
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
  AllocateRegisterDeviceInventory: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceInventoryCreateRequest"];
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
  AllocateDispenseDevice: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceDispensationRequest"];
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
  AllocateListDeviceDeficiencies: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
        site_code?: string;
        site_id?: string;
        status?: string;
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
  AllocateLogDeviceDeficiency: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceDeficiencyCreateRequest"];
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
  AllocateGetDeviceDeficiency: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        deficiency_id: string;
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
  AllocateListDeviceQuarantines: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
        site_code?: string;
        site_id?: string;
        status?: string;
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
  AllocateInitiateDeviceQuarantine: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceQuarantineCreateRequest"];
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
  AllocateReleaseDeviceQuarantine: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_DeviceQuarantineReleaseRequest"];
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
  AllocateGetDeviceInvestigationSummary: {
    parameters: {
      query?: {
        study_code?: string;
        study_id?: string;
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
    };
  };
  AtlasEvaluateSiteGreenlight: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SiteGreenlightRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SiteGreenlightStatus"];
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
  AtlasCertifySiteGreenlight: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SiteGreenlightRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_SiteGreenlightStatus"];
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
  AtlasGetDocumentCompleteness: {
    parameters: {
      query?: {
        siteKey?: string;
        expectedArtifactCodes?: string;
        cutoffUtc?: string;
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
          "application/json": components["schemas"]["Platform_AtlasFilingCompletenessReport"];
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
    };
  };
  AtlasGetDocumentSignatureEvidence: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        documentId: string;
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
          "application/json": components["schemas"]["Platform_EssentialDocumentSignatureEvidence"];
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
  AtlasEtmfCompletenessWebhook: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_EtmfCompletenessWebhookPayload"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_AtlasOperationEnvelopeResponse"];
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
    };
  };
  AtlasEtmfCompletenessBatchWebhook: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_EtmfCompletenessBatchWebhookPayload"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_AtlasOperationEnvelopeResponse"];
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
    };
  };
  AtlasActivateSite: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        siteId: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_SiteActivationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_AtlasOperationEnvelopeResponse"];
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
  AtlasGetSiteComplianceStatus: {
    parameters: {
      query?: {
        study_id?: string;
        study_key?: string;
        milestone?: string;
        valid_at?: string;
        known_at?: string;
      };
      header?: never;
      path: {
        siteId: string;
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
          "application/json": components["schemas"]["Platform_ComplianceStatusResponse"];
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
    };
  };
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
  FolioListESource: {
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
          "application/json": components["schemas"]["Platform_FolioESourceSummary"][];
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
  FolioAttestESource: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_FolioESourceAttestationRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_FolioESourceSummary"];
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
  FolioScreenSubject: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_FolioScreenSubjectRequest"];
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
  FolioTransitionSubjectStatus: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_FolioTransitionSubjectStatusRequest"];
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
  FolioListEnrollments: {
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
          "application/json": components["schemas"]["Platform_GxPEnrollmentRecord"][];
        };
      };
    };
  };
  FolioValidateSynonyms: {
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
        content?: never;
      };
    };
  };
  FolioImportSynonyms: {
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
        content?: never;
      };
    };
  };
  FolioGetActiveSynonyms: {
    parameters: {
      query?: {
        study_id?: string;
        study_key?: string;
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
  FolioGetSynonymImportJobs: {
    parameters: {
      query?: {
        study_id?: string;
        study_key?: string;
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
  FolioDeactivateSynonym: {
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
        content?: never;
      };
    };
  };
  LensListReferenceRanges: {
    parameters: {
      query: {
        study_id: string;
        site_id?: string;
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
          "application/json": components["schemas"]["Platform_LensReferenceRangeSummary"][];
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
  LensCreateReferenceRange: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_LensReferenceRangeRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_LensRecordReceipt"];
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
  LensFlagLabObservation: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_LensLabFlagRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_LensLabFlag"];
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
  LensRecordImagingReview: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_LensImagingReviewRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_LensImagingReview"];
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
  LensRecordTelemetry: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_LensTelemetryRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_LensRecordReceipt"];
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
  LensGetReferenceRange: {
    parameters: {
      query: {
        study_id: string;
        site_id?: string;
      };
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
          "application/json": components["schemas"]["Platform_LensReferenceRangeSummary"];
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
  LensReviseReferenceRange: {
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
        "application/json": components["schemas"]["Platform_LensReferenceRangeRevisionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_LensReferenceRangeSummary"];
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
  LensDeleteReferenceRange: {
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
          "application/json": components["schemas"]["Platform_LensReferenceRangeSummary"];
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
  LensDeactivateReferenceRange: {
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
        "application/json": components["schemas"]["Platform_LensReferenceRangeRevisionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_LensReferenceRangeSummary"];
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
  LensLabImportPreview: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_BulkLabRangeDryRunRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BulkLabRangeDryRunResponse"];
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
  LensLabImportCommit: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_BulkLabRangeImportCommitRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_BulkLabRangeImportJobResponse"];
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
  LensLabImportJobs: {
    parameters: {
      query: {
        study_id: string;
        site_id?: string;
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
          "application/json": components["schemas"]["Platform_BulkLabRangeImportJobResponse"][];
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
  LensLabImportJob: {
    parameters: {
      query: {
        study_id: string;
        site_id?: string;
      };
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
          "application/json": components["schemas"]["Platform_BulkLabRangeImportJobResponse"];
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
  LensConvertLabUnit: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_UnitConversionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_UnitConversionResponse"];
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
  LensLoincCatalog: {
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
          "application/json": components["schemas"]["Platform_LoincCatalogResponse"];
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
  LensListStagedAeReviewQueue: {
    parameters: {
      query?: {
        study_id?: string;
        site_id?: string;
        review_status?: string;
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
          "application/json": components["schemas"]["Platform_StagedAdverseEventReviewResponse"][];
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
  LensActionStagedAeReview: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        review_id: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_StagedAdverseEventActionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_StagedAdverseEventActionResponse"];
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
  LensEvaluateLabToxicity: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Platform_LabToxicityEvaluateRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Platform_LabToxicityEvaluateResponse"];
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
