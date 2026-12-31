/**
 * Generated from docs/openapi/kernel_openapi.json by scripts/generate-api-types.js.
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
    /** Clinical Kernel API health probe. */
    get: operations["KernelHealthCheck"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/status": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns the Clinical Kernel API's operational status. */
    get: operations["KernelStatus"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/operations/readiness": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns authorized per-operation-family readiness and active deployment identity. */
    get: operations["KernelGetCoreOperationalReadiness"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/operations/incidents": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns authorized tenant-scoped historical operational incidents with privacy-safe correlation IDs. */
    get: operations["KernelListCoreOperationalIncidents"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/operations/requalify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Triggers fresh readiness requalification for a degraded operation family on the Kernel API host. */
    post: operations["KernelRequalifyCoreOperationFamily"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/operations/config/activate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Validates and atomically activates a controlled configuration revision. */
    post: operations["KernelActivateConfigurationRevision"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/operations/releases/promote": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Promotes a digest-pinned release bound to retained qualification evidence. */
    post: operations["KernelPromoteRelease"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/operations/disposition/evaluate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Evaluates an independent, dual-authorized, Part 11 e-signed destructive disposition request. */
    post: operations["KernelEvaluateDestructiveDisposition"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/operations/notifications/deliveries": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists tenant-scoped per-recipient deferred notification delivery outcomes for authorized operators. */
    get: operations["KernelListOperationalNotificationDeliveries"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/operations/outbox/quarantine": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists tenant-scoped quarantined outbox messages holding back aggregate streams. */
    get: operations["KernelListQuarantinedOutboxMessages"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/operations/outbox/quarantine/{quarantineId}/requeue": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Atomically returns a quarantined outbox message to pending with audit attribution. */
    post: operations["KernelRequeueQuarantinedOutboxMessage"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/nodes": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Resolves up to 100 NodeRefs to their summaries in one batch.
     * @description Returns a dictionary keyed by each requested ref that exists in the caller's tenant. Unknown objects are omitted; objects the caller may not see are masked in place (ADR-2471).
     */
    get: operations["KernelGetNodes"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/nodes/{nodeRef}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Resolves a NodeRef to its summary.
     * @description Title, code and state of one kernel object in the caller's tenant, at its current version.
     */
    get: operations["KernelGetNode"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/nodes/{nodeRef}/path": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * The zoom path from the tenant down to an object.
     * @description Presentation only: the path never grants or implies authority (spec §9.3).
     */
    get: operations["KernelGetZoomPath"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/nodes/{nodeRef}/children": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * The children of a scope node, with their own child counts.
     * @description A node the caller may not see is refused; a child the caller may not see is masked in place (ADR-2471).
     */
    get: operations["KernelGetChildren"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/nodes/{nodeRef}/commands": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * The kernel commands offered on an object, each with the caller's dry-run decision.
     * @description Each decision is the one sending the command would get now (ADR-2483), explained (ADR-2482).
     */
    get: operations["KernelGetCommands"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/authorization/can-i": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Whether the caller may exercise a capability on an object now, and why.
     * @description A dry run: it executes nothing and is recorded in the authorization access log, not the audit chain (ADR-2483).
     */
    get: operations["KernelCanI"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/search": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Finds kernel objects in the caller's tenant by code or title.
     * @description Each word matches as a prefix; an exact code ranks first. Sources that reveal identity are searched only when the caller holds the capability (ADR-2484).
     */
    get: operations["KernelSearch"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/search/authorized": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Finds kernel objects with pre-pagination visibility filtering, returning exact authorized totals and facets (PLAT-FEAT-702).
     * @description Applies effective scope, blinding, and finding visibility to candidates before pagination and returns the page with exact authorized total and facet counts.
     */
    get: operations["KernelSearchAuthorized"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/enrollments/lookup": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Resolves a study code, subject code, and optional site code to pinned study and enrollment references.
     * @description Reads over the tenant's unique study and subject indexes without listing sites. Returns a non-confirming 404 when the study, site, or enrollment does not exist, mismatches, or is masked for the caller (ADR-2471).
     */
    get: operations["KernelLookupEnrollment"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/enrollments/{enrollmentRef}/schedule": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Computes the governing Schedule of Activities and expected calendar visit windows for an enrollment.
     * @description Resolves the governing protocol version effective at the enrollment's study site (K-TIME-8) and evaluates ExpectedSchedule.Compute over StatusSince in site calendar time (ADR-2487, K-TIME-7). Returns non-confirming 404 when absent or masked.
     */
    get: operations["KernelGetEnrollmentSchedule"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/protocol-versions": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * A study's protocol versions, newest first, without their content.
     * @description A study the caller may not see is refused; a version the caller may not see is masked in place (ADR-2471).
     */
    get: operations["KernelListProtocolVersions"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/protocol-versions/{versionRef}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** One protocol version, without its content. */
    get: operations["KernelGetProtocolVersion"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/protocol-versions/{versionRef}/schedule-of-activities": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * A protocol version's Schedule of Activities, compiled from its design.
     * @description Planned activities as columns grouped by epoch, collection specifications as rows (ADR-2475). A version the caller may not see is refused.
     */
    get: operations["KernelGetScheduleOfActivities"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/protocol-versions/{versionRef}/usdm-timeline": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Exports a protocol version's schedule as a lossless CDISC USDM 4.0 timeline JSON document (CORE-FEAT-710).
     * @description Preserves epochs, encounters, activities, scheduled activity instances, and timing constraints. A version the caller may not see is refused (K-AUTH-4).
     */
    get: operations["KernelGetProtocolVersionUsdmTimeline"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/nodes/{nodeRef}/lineage": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Walks an object's lineage backward to its inputs or forward to its dependents.
     * @description direction is Backward (default) or Forward; depth 1 to 50 (default 10); edge_kind repeats (for example DerivedFrom); valid_at and known_at read the graph as it was.
     */
    get: operations["KernelTrace"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/nodes/{nodeRef}/dependents": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * What depends on an object, grouped by kind with counts.
     * @description Masked objects are counted like any other, so a count never depends on the reader. depth 1 to 50 (default 10); edge_kind repeats; valid_at and known_at read the graph as it was.
     */
    get: operations["KernelDependents"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/protocol-versions/{versionRef}/impact": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** What depends on the version a protocol amendment changes (K-PROT-2). */
    get: operations["KernelAmendmentImpact"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/activity": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * What happened in a scope, newest first.
     * @description scope is any NodeRef or study code (the whole tenant when absent); family repeats (Knowledge, Execution, Evidence, Trust, Quality, Intelligence); actor filters by who did it; from is the earliest recorded time; to is the latest recorded time (inclusive upper bound; never shortens retention); before is the previous page's next cursor; limit 1 to 200 (default 50); include_nodes=true embeds resolved summaries for unmasked entry subjects. Entries about objects you may not see are masked in place.
     */
    get: operations["KernelActivity"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/evidence/audit": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Reads hash-chained change evidence within an authorized scope and time window.
     * @description Returns readable change evidence (actor, delegated client, event/recording times, aggregate version, changes, reason for change, outcome, and audit-chain hashes) within [from, to]. Out-of-scope or blinded objects reveal zero restricted identifiers, fields, or counts, and query windows never shorten retention.
     */
    get: operations["KernelAuditEvidence"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/evidence/audit/checkpoints/latest": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns the latest asymmetrically signed audit checkpoint envelope for the caller's tenant. */
    get: operations["KernelAuditCheckpointLatest"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/evidence/audit/checkpoints/verify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Verifies an exported audit stream against a signed checkpoint envelope using either the host's configured public key (default) or an explicitly supplied public PEM key (scoped as caller_supplied_key_only unless it matches the host key). */
    post: operations["KernelAuditCheckpointVerify"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/governance/legal-holds": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists active or historical legal holds for the caller's tenant. */
    get: operations["KernelListLegalHolds"];
    put?: never;
    /** Places an audited legal hold over a tenant, study, subject, or record class. */
    post: operations["KernelPlaceLegalHold"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/governance/legal-holds/{holdId}/release": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Releases an active legal hold by appending an immutable release event. */
    post: operations["KernelReleaseLegalHold"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/governance/disposition-decisions": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists retained disposition decisions evaluated against the legal-hold guard. */
    get: operations["KernelListDispositionDecisions"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/notifications/subscriptions": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists clinical notification subscriptions owned by the current caller. */
    get: operations["KernelListClinicalNotificationSubscriptions"];
    put?: never;
    /** Creates and activates a clinical notification subscription against the effective channel profile. */
    post: operations["KernelCreateClinicalNotificationSubscription"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/notifications/subscriptions/{subscriptionId}/eligible-deliveries": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists committed event versions eligible for delivery on a subscription owned by the caller. */
    get: operations["KernelListEligibleNotificationDeliveries"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/exports": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Streams a bitemporal study snapshot as CSV, CDISC ODM v1.3.2 XML, CDISC Dataset-JSON, SAS bundle ZIP, R bundle ZIP, or Study Archive ZIP.
     * @description Projects canonical kernel observations at as_of(valid_at, known_at), filtering to the caller's visible scope, reporting omitted scopes as a collapsed indicator, and masking blinded treatment values in place (K-TRUTH-1, K-AUTH-4, ADR-2590).
     */
    get: operations["KernelExportStudySnapshot"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/exports/{versionId}/signature": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Retrieves the detached ECDSA-P256-SHA256 signature sidecar (.sig.json) for a study export version. */
    get: operations["KernelGetStudyExportSignature"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/enrollments/{enrollmentRef}/casebook": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Streams a participant casebook with revisions, queries, verifications, attestations and SHA-256 digests.
     * @description Streams JSON, CDISC ODM v1.3.2 XML, printable HTML, or certified PDF (%PDF-1.7) for one enrollment at as_of(valid_at, known_at), masking unauthorized or blinded content under K-AUTH-4.
     */
    get: operations["KernelExportEnrollmentCasebook"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/exports/verify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /**
     * Verifies a protected clinical export ZIP archive or detached payload against an ECDSA-P256-SHA256 signature envelope.
     * @description Verifies either a Base64-encoded StudyArchive/SasBundle/RBundle ZIP archive (with embedded manifest.signature.json or a companion detached signature envelope, validating manifest.json and every file SHA-256) or a detached payload + signature envelope using the host's configured export signing key or an explicitly supplied SubjectPublicKeyInfo PEM (CORE-NFR-710).
     */
    post: operations["KernelVerifyProtectedExport"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/simulation/simulate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Evaluates a candidate protocol version, mapping specification, or rule pack in memory at a bitemporal (valid_at, known_at) instant without database changes. */
    post: operations["KernelSimulateProtocol"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/simulation-reports": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Registers an unmasked SimulationResult as an immutable SimulationReport artifact version for Part 11 review attestation (K-SIM-5). */
    post: operations["KernelSaveSimulationReport"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/artifact-versions/{artifactVersionRef}/review": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Records a 21 CFR Part 11 Reviewed attestation bound to an immutable artifact version's content hash (attestation.sign, K-SIM-5). */
    post: operations["KernelReviewArtifactVersion"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/protocols/matrix-gap-check": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Performs immediate real-time matrix gap check on a candidate protocol design graph. */
    post: operations["KernelMatrixGapCheck"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists visible active studies in the caller's tenant. Authorized records custodians (protocol.withdraw) may pass include_withdrawn=true to include withdrawn studies under retention. */
    get: operations["KernelListStudies"];
    put?: never;
    /** Registers a new study in the caller's tenant with a signed reason for change (study.register), optional atomic initial protocol revision (CORE-FEAT-701), and optional one-step site link. */
    post: operations["KernelCreateStudy"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/withdraw": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Records a 21 CFR Part 11 Withdrawn attestation bound to the study state and retires an active study under legal-hold retention (protocol.withdraw, CORE-FEAT-706). */
    post: operations["KernelWithdrawStudy"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/retention": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Retrieves retained study withdrawal and protocol version history for authorized records custodians under retention policy (protocol.withdraw, CORE-FEAT-706). */
    get: operations["KernelGetStudyRetention"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/sites/{siteRef}/time-zone": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    /** Sets or clears an investigational site's IANA time zone (site.set_time_zone, CORE-NFR-713). */
    put: operations["KernelSetSiteTimeZone"];
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/study-sites/{studySiteRef}/time-zone": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    /** Sets or clears one study's IANA time zone at a site, overriding the site's own zone (study_site.set_time_zone, CORE-NFR-713). */
    put: operations["KernelSetStudySiteTimeZone"];
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/organizations": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists visible organizations in the caller's tenant. */
    get: operations["KernelListOrganizations"];
    put?: never;
    /** Registers an organization such as a site institution or sponsor in the caller's tenant (organization.register). */
    post: operations["KernelCreateOrganization"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/sites": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists visible investigational sites in the caller's tenant. */
    get: operations["KernelListSites"];
    put?: never;
    /** Registers an investigational site under a site institution in the caller's tenant (site.register). */
    post: operations["KernelCreateSite"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/sites": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists visible investigational sites linked to a study together with their activation status and currently effective protocol versions. */
    get: operations["KernelListStudySites"];
    put?: never;
    /** Links an investigational site (registering it inline when site details are supplied) to a study in the caller's tenant (site.register, study_site.link). */
    post: operations["KernelLinkSiteToStudy"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/protocol-templates": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists bundled standard CDISC Library eCRF templates available for protocol draft import. */
    get: operations["KernelListProtocolTemplates"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/protocol-versions/{versionRef}/design-summary": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns a viewable summary of a protocol version's forms, ordered items, and import notes. */
    get: operations["KernelGetProtocolDesignSummary"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/protocol-imports": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Synchronously imports ODM v1.3.2 XML, USDM v4 JSON, or bundled eCRF templates into a protocol draft. */
    post: operations["KernelImportProtocolDraft"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/terminology/formats": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists the terminology package file formats admitted by Cadence Core (CORE-FEAT-719). */
    get: operations["KernelListAdmittedTerminologyFormats"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/terminology/cdisc-ct/packages/{package}/versions/{version}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Reads one pinned CDISC Controlled Terminology package version in the caller's tenant. */
    get: operations["KernelGetCdiscCtPackageVersion"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/terminology/cdisc-ct/packages": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /**
     * Loads a CDISC Controlled Terminology package into the caller's tenant through TerminologyPackageLoader in one audited transaction (code_system.import_version).
     * @description Accepts multipart/form-data containing the CDISC CT TSV file in the required 'file' part (no fallback to other part names), 'package', 'version', and required 'expected_sha256' digest, plus optional 'released_on', 'format', 'file_name', 'source_uri', and 'source_workbook_sha256' fields.
     */
    post: operations["KernelImportCdiscCtPackage"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/entitlements": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * The caller's tenant commercial subscription tier, trial state, and enabled product families.
     * @description Requires an enrolled TenantMembership and an active Grant visible via GrantNodeVisibility. BillingConfirmation is masked unless the caller holds billing permission. Commercial packaging boundary: never grants clinical study access or bypasses Grant, blinding, or consent.
     */
    get: operations["KernelGetEntitlements"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/entitlements/posture": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Minimal internal tenant commercial posture for the API gateway.
     * @description Restricted to svc:gateway-entitlements. Returns read-only state, enabled product families, and quantitative scoping caps while omitting BillingConfirmation.
     */
    get: operations["KernelGetEntitlementPosture"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/entitlements/tier": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /**
     * Switches the tenant's commercial evaluation tier in place while preserving trial countdown and clinical records.
     * @description Requires caller Idempotency-Key and signed X-Change-Reason headers. Updates enabled product families on an active Trialing or Active subscription in one atomic transaction without activating billing or extending the original 30-day trial window.
     */
    post: operations["KernelUpgradeSubscriptionTier"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/entitlements/activate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /**
     * Activates a Trialing or Expired commercial subscription after validating study scoping and a verified quote token.
     * @description Requires caller Idempotency-Key and signed X-Change-Reason headers, study scoping parameters, and a verified cryptographic commercial quote token (or CommercialOperators.BillingOperator) before transitioning a Trialing or Expired workspace to Active in one atomic transaction.
     */
    post: operations["KernelActivateSubscription"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/onboarding/trial": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /**
     * Provisions an isolated self-service trial workspace for an unbound authenticated OIDC caller.
     * @description Mapped outside KernelTenantFilter for signed-in callers without an active tenant_id claim, study/site scope, or clinical realm roles. Requires caller Idempotency-Key and signed X-Change-Reason headers.
     */
    post: operations["KernelBootstrapTrialWorkspace"];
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
    Kernel_AnonymousTypeOfstringAndstring: {
      status: null | string;
      service: null | string;
    };
    /** @description Candidate configuration revision submitted for controlled activation (`CORE-FEAT-751`). */
    Kernel_ConfigurationRevisionCandidate: {
      /** @description Unique immutable revision identifier (e.g., `cfg-2026.12.12-001`). */
      revision_id: string;
      /** @description Target runtime environment (e.g., `production`, `staging`). */
      environment_name: string;
      /** @description Declared configuration schema version checked for compatibility. */
      schema_version: string;
      /** @description Hex-encoded SHA-256 digest of the canonical configuration document. */
      content_sha256: string;
      /** @description Secret/environment references that must resolve before activation. */
      secret_bindings: components["schemas"]["Kernel_SecretBindingReference"][];
      /** @description Authenticated actor submitting the activation request. */
      submitted_by: string;
      /** @description Auditable reason for the configuration change. */
      change_reason: string;
    };
    Kernel_CreateClinicalNotificationSubscriptionRequest: {
      resource_type: string;
      channel_kind: string;
      endpoint: string;
      event_type?: null | string;
      scope?: null | string;
      filter_expression?: null | string;
    };
    /**
     * @description Independent dual-authorized, 21 CFR Part 11 e-signed authorization backing a regulated destructive disposition.
     *     Each approver signs the same disposition manifest with their own recorded attestation, so dual control rests on
     *     two signatures rather than one signature and a second name.
     */
    Kernel_DestructiveDispositionAuthorization: {
      /**
       * Format: uuid
       * @description Unique disposition workflow identifier. Single use: once it has produced an approved decision, any further
       *     evaluation of it is refused with `K.Disposition.AuthorizationAlreadyUsed`, and because both attestations are
       *     bound to it, neither signature can approve another disposition.
       */
      authorization_id: string;
      /** @description Target tenant identifier. */
      tenant_id: components["schemas"]["Kernel_TenantId"];
      /** @description Target scope identifier (e.g., tenant or study scope key). */
      target_scope: string;
      /** @description Explicit non-regulated entity set eligible for disposition. */
      entity_set: string;
      /** @description Authenticated primary custodian approver ID. */
      primary_approver_id: string;
      /** @description Distinct authenticated secondary approver ID (dual control). */
      secondary_approver_id: string;
      /** @description Recorded Part 11 attestation in which the primary approver signed the manifest. */
      signature_token_id: string;
      /**
       * @description Distinct recorded Part 11 attestation in which the secondary approver signed the same manifest for the same
       *     authorization.
       */
      secondary_signature_token_id: string;
      /** @description SHA-256 hash of the signed Part 11 disposition manifest. */
      signature_manifest_hash: string;
      /**
       * Format: date-time
       * @description UTC timestamp when dual authorization completed.
       */
      approved_at_utc: string;
      /** @description Auditable reason for disposition. */
      reason: string;
    };
    /** @description Request evaluated by IDestructiveDispositionGuard. */
    Kernel_DestructiveDispositionRequest: {
      /** @description Owning tenant identifier. */
      tenant_id: components["schemas"]["Kernel_TenantId"];
      /** @description Lifecycle context of the request. */
      context: components["schemas"]["Kernel_DestructiveResetContext"];
      /** @description Scope of the requested destructive operation. */
      target_scope: string;
      /** @description Target entity set or store. */
      entity_set: string;
      /** @description Authenticated operator requesting the operation. */
      requested_by: string;
      authorization?:
        | null
        | components["schemas"]["Kernel_DestructiveDispositionAuthorization"];
      /** @description Optional study identifier evaluated against active legal holds. */
      study_id?: null | string;
    };
    /** @description Operational lifecycle context in which a destructive reset or purge is requested (`CORE-FEAT-752`). */
    Kernel_DestructiveResetContext: number;
    /** @description Signals whether additional restricted objects exist outside the reader's visible scope, and why (ADR-2590). */
    Kernel_HiddenObjects: {
      /** @description True when at least one object was omitted from counts or listings due to visibility or blinding. */
      more_exist: boolean;
      /** @description Distinct mask reasons explaining why objects were omitted, in deterministic order. */
      reasons: components["schemas"]["Kernel_MaskReason"][];
    };
    /** Format: binary */
    Kernel_IFormFile: string;
    Kernel_KernelActivateSubscriptionRequest: {
      tier: string;
      study_phase?: null | string;
      /** Format: int32 */
      study_duration_months?: null | number | string;
      countries?: null | string[];
      /** Format: int32 */
      site_count?: null | number | string;
      /** Format: int32 */
      participant_count?: null | number | string;
      /** Format: int32 */
      active_study_count?: null | number | string;
      billing_confirmation?: null | string;
    };
    Kernel_KernelActivityEntryResponse: {
      /** Format: uuid */
      event_id: string;
      type: string;
      family: string;
      /** Format: date-time */
      recorded: string;
      /** Format: date-time */
      occurred_valid: null | string;
      actor_id: string;
      subject_kind: null | string;
      subject: null | string;
      mask: null | string;
      /** Format: uuid */
      correlation_id: string;
    };
    Kernel_KernelActivityPageResponse: {
      entries: components["schemas"]["Kernel_KernelActivityEntryResponse"][];
      next: null | string;
      nodes?: null | {
        [key: string]: components["schemas"]["Kernel_KernelNodeResponse"];
      };
    };
    Kernel_KernelAdmittedTerminologyFormatResponse: {
      format: string;
      media_type: string;
      file_extensions: string[];
      applicable_systems: string;
      description: string;
    };
    Kernel_KernelAmendmentImpactResponse: {
      amended: string;
      parent: string;
      impacted_elements: string[];
      dependents: components["schemas"]["Kernel_KernelDependentsResponse"];
      changed_elements: components["schemas"]["Kernel_KernelElementChangeResponse"][];
      schedule:
        null | components["schemas"]["Kernel_KernelSoaAmendmentDiffResponse"];
      /**
       * Format: int32
       * @default 0
       */
      active_site_count: number | string;
      /**
       * Format: int32
       * @default 0
       */
      pending_site_count: number | string;
      /**
       * Format: int32
       * @default 0
       */
      total_participant_count: number | string;
      /**
       * Format: int32
       * @default 0
       */
      affected_participant_count: number | string;
      /**
       * Format: int32
       * @default 0
       */
      reconsent_participant_count: number | string;
      hidden?: null | components["schemas"]["Kernel_HiddenObjects"];
      protocol_elements?: null | {
        [key: string]: string;
      };
    };
    Kernel_KernelArtifactResponse: {
      artifact_ref: string;
      /** Format: uuid */
      artifact_id: string;
      artifact_version_ref: string;
      /** Format: uuid */
      artifact_version_id: string;
      /** Format: int32 */
      version_number: number | string;
      kind: string;
      study_ref: null | string;
      title: string;
      content_hash: string;
      /** Format: int64 */
      size_bytes: number | string;
      media_type: string;
      storage_ref: string;
      /** Format: date-time */
      recorded_at: null | string;
    };
    Kernel_KernelArtifactReviewAttestationResponse: {
      attestation_ref: string;
      /** Format: uuid */
      attestation_id: string;
      artifact_ref: string;
      artifact_version_ref: string;
      study_ref: null | string;
      meaning: string;
      content_hash: string;
      /** Format: date-time */
      recorded_at: string;
    };
    Kernel_KernelAuditCheckpointResponse: {
      /** Format: uuid */
      checkpoint_id: string;
      /** Format: uuid */
      tenant_id: string;
      chain_id: string;
      /** Format: int64 */
      entry_count: number | string;
      final_digest: string;
      /** Format: date-time */
      cutoff_at_utc: string;
      /** Format: date-time */
      sealed_at_utc: string;
      sealed_by: string;
      key_id: string;
      algorithm: string;
      envelope_version: string;
      signature_base64: string;
    };
    Kernel_KernelAuditCheckpointVerificationResponse: {
      is_valid: boolean;
      /** Format: int64 */
      verified_entry_count: number | string;
      /** Format: int64 */
      failed_at_sequence: null | number | string;
      failure_code: null | string;
      failure_reason: null | string;
      /** @default false */
      verified_against_host_key: boolean;
      /** @default caller_supplied_key_only */
      verification_scope: string;
    };
    Kernel_KernelAuditEvidenceEntryResponse: {
      /** Format: uuid */
      id: string;
      /** Format: int64 */
      sequence: number | string;
      /** Format: date-time */
      recorded_at: string;
      /** Format: date-time */
      occurred_valid: null | string;
      actor_id: string;
      delegated_client_id: null | string;
      action: string;
      outcome: string;
      aggregate_type: null | string;
      aggregate_id: null | string;
      /** Format: int64 */
      aggregate_version: null | number | string;
      reason_for_change: string;
      /** Format: uuid */
      activity_id: string;
      changes: string;
      predecessor_hash: string;
      hash: string;
      hash_version: string;
    };
    Kernel_KernelAuditEvidencePageResponse: {
      entries: components["schemas"]["Kernel_KernelAuditEvidenceEntryResponse"][];
      /** Format: int64 */
      next_sequence: null | number | string;
      latest_checkpoint?:
        null | components["schemas"]["Kernel_KernelAuditCheckpointResponse"];
    };
    Kernel_KernelAuthorizedSearchResponse: {
      items: components["schemas"]["Kernel_KernelSearchHitResponse"][];
      /** Format: int32 */
      total: number | string;
      facets: {
        [key: string]: number | string;
      };
    };
    Kernel_KernelBatchNodesResponse: {
      nodes: {
        [key: string]: components["schemas"]["Kernel_KernelNodeResponse"];
      };
    };
    Kernel_KernelCandidateSummaryResponse: {
      kind: string;
      version: null | string;
      base_version: null | string;
      content_hash: null | string;
      base_content_hash: null | string;
    };
    Kernel_KernelCasebookAttestationView: {
      ref: string;
      target_ref: string;
      meaning: string;
      signer_id: string;
      /** Format: date-time */
      authenticated_at: string;
      method: string;
      /** Format: date-time */
      signed_at: string;
      target_content_hash: string;
      reason: string;
    };
    Kernel_KernelCasebookFormView: {
      ref: string;
      collection_spec_id: string;
      title: string;
      planned_activity_id: null | string;
      planned_activity_name: null | string;
      /** Format: date-time */
      collected_at: null | string;
      /** Format: date-time */
      opened_at: null | string;
      opened_by: null | string;
      content_hash: null | string;
      masked: boolean;
      mask: null | string;
      collected_at_time_zone?: null | string;
      opened_at_time_zone?: null | string;
    };
    Kernel_KernelCasebookObservationView: {
      ref: string;
      collection_instance_ref: null | string;
      collection_spec_id: null | string;
      item_id: null | string;
      concept_ref: string;
      concept_code: string;
      concept_label: string;
      /** Format: date-time */
      observed_at: null | string;
      /** Format: int32 */
      current_revision: null | number | string;
      value_kind: string;
      display_value: string;
      /** Format: double */
      numeric_value: null | number | string;
      unit: null | string;
      effective_lock: null | string;
      masked: boolean;
      mask: null | string;
      revisions: components["schemas"]["Kernel_KernelCasebookRevisionView"][];
      observed_at_time_zone?: null | string;
    };
    Kernel_KernelCasebookQueryView: {
      ref: string;
      kind: string;
      target_ref: string;
      text: null | string;
      asserted_by: null | string;
      /** Format: date-time */
      asserted_at: string;
      reason_for_change: null | string;
      closed: boolean;
      /** Format: date-time */
      closed_at: null | string;
      /** Format: int32 */
      revision?: null | number | string;
    };
    Kernel_KernelCasebookResponse: {
      producer: string;
      /** Format: date-time */
      generated_at: string;
      requested_by: string;
      /** Format: date-time */
      valid_at: string;
      /** Format: date-time */
      known_at: string;
      casebook_digest_sha256: string;
      study_ref: string;
      study_code: string;
      study_title: string;
      site_ref: string;
      site_code: string;
      enrollment_ref: string;
      subject_code: string;
      enrollment_status: null | string;
      masked: boolean;
      mask: null | string;
      forms: components["schemas"]["Kernel_KernelCasebookFormView"][];
      observations: components["schemas"]["Kernel_KernelCasebookObservationView"][];
      queries: components["schemas"]["Kernel_KernelCasebookQueryView"][];
      verifications: components["schemas"]["Kernel_KernelCasebookVerificationView"][];
      locks: components["schemas"]["Kernel_KernelLockResponse"][];
      attestations: components["schemas"]["Kernel_KernelCasebookAttestationView"][];
      audit_trail: components["schemas"]["Kernel_ObservationAuditView"][];
      site_time_zone?: null | string;
    };
    Kernel_KernelCasebookRevisionView: {
      /** Format: int32 */
      revision: number | string;
      value_kind: string;
      display_value: string;
      /** Format: double */
      numeric_value: null | number | string;
      unit: null | string;
      reason_for_change: null | string;
      recorded_by: null | string;
      /** Format: date-time */
      recorded_at: string;
      /** Format: date-time */
      superseded_at: null | string;
      superseded: boolean;
      recorded_at_time_zone?: null | string;
    };
    Kernel_KernelCasebookVerificationView: {
      ref: string;
      observation_ref: string;
      /** Format: int32 */
      revision: null | number | string;
      verified_by: null | string;
      /** Format: date-time */
      verified_at: string;
      reason_for_change: null | string;
      retracted: boolean;
      /** Format: date-time */
      retracted_at: null | string;
    };
    Kernel_KernelCdiscCtPackageImportResponse: {
      package: string;
      code_system_uri: string;
      /** Format: uuid */
      code_system_id: string;
      /** Format: uuid */
      code_system_version_id: string;
      version: string;
      /** Format: date */
      released_on: string;
      file_name: string;
      format: string;
      package_sha256: string;
      source_workbook_sha256: null | string;
      source_uri: string;
      /** Format: int64 */
      byte_length: number | string;
      /** Format: int32 */
      entry_count: number | string;
      replayed: boolean;
    };
    Kernel_KernelCdiscCtPackageVersionResponse: {
      package: string;
      code_system_uri: string;
      /** Format: uuid */
      code_system_id: string;
      /** Format: uuid */
      code_system_version_id: string;
      version: string;
      /** Format: date */
      released_on: string;
      license: string;
      package_sha256: string;
      /** Format: int32 */
      entry_count: number | string;
    };
    Kernel_KernelChildResponse: {
      node: components["schemas"]["Kernel_KernelNodeResponse"];
      /** Format: int32 */
      child_count: null | number | string;
      group: null | string;
    };
    Kernel_KernelClinicalNotificationSubscriptionResponse: {
      /** Format: uuid */
      id: string;
      subscriber_actor_id: string;
      resource_type: string;
      event_type: null | string;
      scope: null | string;
      channel_kind: string;
      endpoint: string;
      status: string;
      profile_version: null | string;
      /** Format: date-time */
      activated_at: null | string;
      last_status_reason: null | string;
    };
    Kernel_KernelCommandResponse: {
      command: string;
      decision: components["schemas"]["Kernel_KernelDecisionResponse"];
    };
    Kernel_KernelConditionResponse: {
      code: string;
      description: string;
      met: boolean;
      evidence: string[];
    };
    Kernel_KernelCreateOrganizationRequest: {
      name: string;
      code?: null | string;
      kind?: null | string;
    };
    Kernel_KernelCreateSiteRequest: {
      site_code: string;
      name: string;
      country: string;
      institution_ref?: null | string;
      institution_code?: null | string;
      institution_name?: null | string;
      time_zone?: null | string;
    };
    Kernel_KernelCreateStudyRequest: {
      study_code: string;
      title: string;
      phase: string;
      sponsor_ref?: null | string;
      sponsor_code?: null | string;
      sponsor_name?: null | string;
      /** @default false */
      link_sandbox_site: boolean;
      initial_site_ref?: null | string;
      initial_site_code?: null | string;
      initial_protocol_content?: null | string;
      /** Format: uuid */
      initial_version_id?: null | string;
      initial_study_site_time_zone?: null | string;
      reason_detail?: null | string;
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
    Kernel_KernelDecisionResponse: {
      capability: string;
      verb_class: string;
      resource: string;
      permitted: boolean;
      reason: null | string;
      explanation: components["schemas"]["Kernel_KernelExplanationResponse"];
    };
    Kernel_KernelDependentGroupResponse: {
      kind: string;
      /** Format: int32 */
      count: number | string;
      objects: components["schemas"]["Kernel_KernelLineageNodeResponse"][];
    };
    Kernel_KernelDependentsResponse: {
      start: string;
      /** Format: int32 */
      depth: number | string;
      /** Format: date-time */
      valid_at: string;
      /** Format: date-time */
      known_at: string;
      groups: components["schemas"]["Kernel_KernelDependentGroupResponse"][];
      /** Format: int32 */
      total: number | string;
      truncated: boolean;
    };
    Kernel_KernelDispositionDecisionResponse: {
      /** Format: uuid */
      decision_id: string;
      /** Format: uuid */
      tenant_id: string;
      scope: string;
      scope_key: string;
      record_class: string;
      operation: string;
      decision: string;
      reason: string;
      actor_id: string;
      /** Format: date-time */
      decided_at_utc: string;
      hold_summary_json: null | string;
    };
    Kernel_KernelEffectiveVersionResponse: {
      protocol_version_ref: string;
      /** Format: int32 */
      number: number | string;
      effectivity_ref: string;
      scope_level: string;
    };
    Kernel_KernelElementChangeResponse: {
      element_id: string;
      instance_type: null | string;
      change: string;
      properties: string[];
      protocol_element?: null | string;
    };
    Kernel_KernelEligibleNotificationDeliveryResponse: {
      /** Format: uuid */
      delivery_id: string;
      /** Format: uuid */
      subscription_id: string;
      /** Format: uuid */
      event_id: string;
      event_type: string;
      subject_ref: string;
      /** Format: int64 */
      aggregate_version: number | string;
      channel_kind: string;
      endpoint: string;
      /** Format: date-time */
      eligible_at: string;
      deduplication_key: string;
      status: string;
      /** Format: int32 */
      attempts: number | string;
      /** Format: int32 */
      max_attempts: number | string;
      /** Format: date-time */
      next_attempt_at: null | string;
      /** Format: date-time */
      delivered_at: null | string;
      /** Format: date-time */
      failed_at: null | string;
      last_error: null | string;
    };
    Kernel_KernelEngineVersionResponse: {
      name: string;
      version: string;
    };
    Kernel_KernelEnrollmentLookupResponse: {
      study_ref: string;
      study_code: string;
      study_title: string;
      study_site_ref: string;
      site_code: string;
      site_title: string;
      enrollment_ref: string;
      subject_code: string;
      status: string;
    };
    Kernel_KernelEnrollmentScheduleResponse: {
      enrollment_ref: string;
      study_ref: string;
      study_site_ref: string;
      site_code: null | string;
      country: null | string;
      enrollment_status: string;
      /** Format: date-time */
      status_since: string;
      /** Format: date */
      reference_date: string;
      /** Format: date */
      as_of_date: string;
      governance_status: string;
      latest_study_version_status: null | string;
      guidance: null | string;
      governing_version:
        null | components["schemas"]["Kernel_KernelEffectiveVersionResponse"];
      effective_versions: components["schemas"]["Kernel_KernelEffectiveVersionResponse"][];
      schedule:
        | null
        | components["schemas"]["Kernel_KernelScheduleOfActivitiesResponse"];
      expected_visits: components["schemas"]["Kernel_KernelExpectedVisitResponse"][];
    };
    Kernel_KernelEntitlementPostureResponse: {
      is_read_only: boolean;
      product_families: string[];
      scoping?:
        null | components["schemas"]["Kernel_KernelPostureScopingResponse"];
    };
    Kernel_KernelEntitlementsResponse: {
      tenant_ref: string;
      /** Format: uuid */
      tenant_id: string;
      subscription_ref: null | string;
      tier: string;
      status: string;
      /** Format: date-time */
      started_at: null | string;
      /** Format: date-time */
      trial_ends_at: null | string;
      is_read_only: boolean;
      product_families: string[];
      baseline_capabilities: string[];
      environment_notice: string;
      scoping?:
        | null
        | components["schemas"]["Kernel_KernelSubscriptionScopingResponse"];
    };
    Kernel_KernelExpectedVisitResponse: {
      activity_id: string;
      name: string;
      epoch_id: string;
      /** Format: int32 */
      epoch_order: number | string;
      /** Format: int32 */
      study_day: number | string;
      /** Format: int32 */
      window_before: number | string;
      /** Format: int32 */
      window_after: number | string;
      /** Format: date */
      target_date: string;
      /** Format: date */
      window_start: string;
      /** Format: date */
      window_end: string;
      window_status: string;
      protocol_element?: null | string;
      epoch_protocol_element?: null | string;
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
    Kernel_KernelHiddenObjectsResponse: {
      more_exist: boolean;
      reasons: string[];
    };
    Kernel_KernelImportCdiscCtPackageRequest: {
      file: components["schemas"]["Kernel_IFormFile"];
      package: string;
      version: string;
      expected_sha256: string;
      released_on?: null | string;
      format?: null | string;
      file_name?: null | string;
      source_uri?: null | string;
      source_workbook_sha256?: null | string;
    };
    Kernel_KernelImportedRulePackSummaryResponse: {
      ref: string;
      key: string;
      /** Format: int32 */
      version: number | string;
      title: string;
      /** Format: int32 */
      rule_count: number | string;
      status: string;
    };
    Kernel_KernelImportProtocolJsonRequest: {
      format?: null | string;
      file_name?: null | string;
      content?: null | string;
      template_ids?: null | string[];
      /** @default false */
      replace_forms: boolean;
      template_assignments?:
        | null
        | components["schemas"]["Kernel_KernelTemplateActivityAssignmentRequest"][];
      amendment_classification?: null | string;
      transition_policy?: null | string;
      expected_version_ref?: null | string;
    };
    Kernel_KernelLegalHoldResponse: {
      /** Format: uuid */
      hold_id: string;
      /** Format: uuid */
      tenant_id: string;
      scope: string;
      scope_key: string;
      status: string;
      reason: string;
      placed_by: string;
      /** Format: date-time */
      placed_at_utc: string;
      released_by: null | string;
      /** Format: date-time */
      released_at_utc: null | string;
      release_reason: null | string;
    };
    Kernel_KernelLineageEdgeResponse: {
      from: string;
      to: string;
      kind: string;
      /** Format: uuid */
      activity: null | string;
      /** Format: date-time */
      recorded_at: string;
      /** Format: date-time */
      valid_from: null | string;
    };
    Kernel_KernelLineageNodeResponse: {
      handle: string;
      kind: string;
      ref: null | string;
      mask: null | string;
      /** Format: int32 */
      distance: number | string;
    };
    Kernel_KernelLineageResponse: {
      start: string;
      direction: string;
      /** Format: int32 */
      depth: number | string;
      /** Format: date-time */
      valid_at: string;
      /** Format: date-time */
      known_at: string;
      nodes: components["schemas"]["Kernel_KernelLineageNodeResponse"][];
      edges: components["schemas"]["Kernel_KernelLineageEdgeResponse"][];
      truncated: boolean;
    };
    Kernel_KernelLinkSiteToStudyRequest: {
      site_ref?: null | string;
      site_code?: null | string;
      site_name?: null | string;
      country?: null | string;
      institution_ref?: null | string;
      institution_code?: null | string;
      /** Format: uuid */
      site_id?: null | string;
      /** Format: uuid */
      study_site_id?: null | string;
      site_time_zone?: null | string;
      study_site_time_zone?: null | string;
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
    Kernel_KernelMaskedPartResponse: {
      part: string;
      reason: string;
    };
    Kernel_KernelMatrixGapFindingResponse: {
      element_id: string;
      kind: string;
      severity: string;
      json_pointer_path: string;
      description: string;
      recommendation: null | string;
      protocol_element?: null | string;
    };
    Kernel_KernelNextActionResponse: {
      description: string;
      capability: null | string;
      target: null | string;
    };
    Kernel_KernelNodeResponse: {
      ref: null | string;
      kind: string;
      title: null | string;
      code: null | string;
      status: null | string;
      mask: null | string;
    };
    Kernel_KernelOperationalImpactResponse: {
      /** Format: int32 */
      active_site_count: number | string;
      /** Format: int32 */
      pending_site_count: number | string;
      /** Format: int32 */
      total_participant_count: number | string;
      /** Format: int32 */
      affected_participant_count: number | string;
      /** Format: int32 */
      reconsent_participant_count: number | string;
      participant_impacts: components["schemas"]["Kernel_KernelParticipantSimulationImpactResponse"][];
      hidden: components["schemas"]["Kernel_KernelHiddenObjectsResponse"];
    };
    Kernel_KernelOperationalNotificationDeliveriesResponse: {
      correlation_id: string;
      items: components["schemas"]["Kernel_KernelEligibleNotificationDeliveryResponse"][];
      /** Format: int32 */
      total_count: number | string;
      /** Format: int32 */
      limit: number | string;
      /** Format: int32 */
      offset: number | string;
    };
    Kernel_KernelOrganizationSummaryResponse: {
      ref: string;
      code: string;
      name: string;
      kind: string;
    };
    Kernel_KernelOutboxQuarantineItemResponse: {
      /** Format: uuid */
      quarantine_id: string;
      /** Format: uuid */
      outbox_message_id: string;
      /** Format: uuid */
      event_id: string;
      stream_key: string;
      event_type: string;
      /** Format: int32 */
      attempts: number | string;
      reason: string;
      last_error: null | string;
      /** Format: date-time */
      enqueued_at: string;
      /** Format: date-time */
      quarantined_at: string;
      /** Format: date-time */
      requeued_at: null | string;
      requeued_by: null | string;
      requeue_reason: null | string;
    };
    Kernel_KernelOutboxQuarantineResponse: {
      correlation_id: string;
      items: components["schemas"]["Kernel_KernelOutboxQuarantineItemResponse"][];
      /** Format: int32 */
      total_count: number | string;
      /** Format: int32 */
      limit: number | string;
      /** Format: int32 */
      offset: number | string;
    };
    Kernel_KernelOutboxRequeueRequest: {
      reason: string;
    };
    Kernel_KernelOutboxRequeueResponse: {
      correlation_id: string;
      item: components["schemas"]["Kernel_KernelOutboxQuarantineItemResponse"];
    };
    Kernel_KernelParticipantPlannedVisitResponse: {
      visit_id: string;
      /** Format: date */
      target_date: string;
      /** Format: date */
      window_start: string;
      /** Format: date */
      window_end: string;
      protocol_element?: null | string;
    };
    Kernel_KernelParticipantScheduleShiftResponse: {
      activity_id: string;
      change: string;
      before:
        | null
        | components["schemas"]["Kernel_KernelParticipantPlannedVisitResponse"];
      after:
        | null
        | components["schemas"]["Kernel_KernelParticipantPlannedVisitResponse"];
      protocol_element?: null | string;
    };
    Kernel_KernelParticipantSimulationImpactResponse: {
      enrollment: string;
      subject_code: string;
      status: string;
      cohort: string;
      requires_reconsent: boolean;
      schedule_shifts: components["schemas"]["Kernel_KernelParticipantScheduleShiftResponse"][];
    };
    Kernel_KernelPlaceLegalHoldRequest: {
      scope: string;
      scope_key: string;
      reason?: null | string;
      /** Format: uuid */
      hold_id?: null | string;
    };
    Kernel_KernelPlannedVisitResponse: {
      activity_id: string;
      name: string;
      epoch_id: string;
      /** Format: int32 */
      epoch_order: number | string;
      /** Format: int32 */
      study_day: number | string;
      /** Format: int32 */
      window_before: number | string;
      /** Format: int32 */
      window_after: number | string;
      protocol_element?: null | string;
      epoch_protocol_element?: null | string;
    };
    Kernel_KernelPostureScopingResponse: {
      study_phase: string;
      /** Format: int32 */
      study_duration_months: number | string;
      countries: string[];
      /** Format: int32 */
      site_count: number | string;
      /** Format: int32 */
      participant_count: number | string;
      /** Format: int32 */
      active_study_count: number | string;
    };
    Kernel_KernelProjectionDatasetChangeResponse: {
      dataset: string;
      /** Format: int32 */
      added_count: number | string;
      /** Format: int32 */
      removed_count: number | string;
      /** Format: int32 */
      changed_count: number | string;
      samples: components["schemas"]["Kernel_KernelProjectionRecordChangeSampleResponse"][];
    };
    Kernel_KernelProjectionRecordChangeSampleResponse: {
      record_key: string;
      change: string;
      before: null | {
        [key: string]: string;
      };
      after: null | {
        [key: string]: string;
      };
    };
    Kernel_KernelProtectedExportSignatureEnvelopeDto: {
      payload_sha256: string;
      content_type: string;
      subject_ref: string;
      /** Format: date-time */
      generated_at_utc: string;
      /** Format: date-time */
      valid_at_utc: string;
      /** Format: date-time */
      known_at_utc: string;
      disclosure: string;
      hidden_more_exist: boolean;
      key_id: string;
      algorithm: string;
      envelope_version: string;
      signature_base64: string;
    };
    Kernel_KernelProtectedExportVerificationResponse: {
      is_valid: boolean;
      /** Format: int32 */
      verified_file_count: number | string;
      failed_entry_path: null | string;
      failure_code: null | string;
      failure_reason: null | string;
      payload_sha256: null | string;
      /** @default false */
      verified_against_host_key: boolean;
      /** @default caller_supplied_key_only */
      verification_scope: string;
    };
    Kernel_KernelProtocolAmendmentResponse: {
      intent: string;
      rationale: string;
      classification: string;
      summary_of_changes: string;
      impacted_elements: string[];
      transition_policy: string;
      protocol_elements?: null | {
        [key: string]: string;
      };
    };
    Kernel_KernelProtocolDraftSummaryResponse: {
      version: components["schemas"]["Kernel_KernelProtocolVersionResponse"];
      title: string;
      /** Format: int32 */
      form_count: number | string;
      /** Format: int32 */
      item_count: number | string;
      forms: components["schemas"]["Kernel_KernelProtocolFormSummaryResponse"][];
      import_notes: components["schemas"]["Kernel_KernelProtocolImportNoteResponse"][];
      imported_rule_pack?:
        | null
        | components["schemas"]["Kernel_KernelImportedRulePackSummaryResponse"];
      amendment?:
        null | components["schemas"]["Kernel_KernelProtocolAmendmentResponse"];
    };
    Kernel_KernelProtocolFormItemResponse: {
      id: string;
      /** Format: int32 */
      display_order: number | string;
      prompt: string;
      concept: string;
      required: boolean;
      value_kind: null | string;
      unit: null | string;
      /** @default true */
      sdv_required: boolean;
      /** @default false */
      medical_review_required: boolean;
      protocol_element?: null | string;
      concept_ref?: null | string;
    };
    Kernel_KernelProtocolFormSummaryResponse: {
      id: string;
      /** Format: int32 */
      display_order: number | string;
      name: string;
      /** Format: int32 */
      item_count: number | string;
      /** Format: int32 */
      required_item_count: number | string;
      items: components["schemas"]["Kernel_KernelProtocolFormItemResponse"][];
      /** @default false */
      repeating: boolean;
      protocol_element?: null | string;
      form_version_snapshot?: null | string;
    };
    Kernel_KernelProtocolImportNoteResponse: {
      source: string;
      message: string;
    };
    Kernel_KernelProtocolTemplateResponse: {
      id: string;
      category: string;
      form_oid: string;
      form_name: string;
      file_name: string;
      /** Format: int32 */
      item_count: number | string;
      /** @default false */
      repeating: boolean;
    };
    Kernel_KernelProtocolVersionResponse: {
      ref: null | string;
      study: null | string;
      /** Format: int32 */
      number: null | number | string;
      parent_version: null | string;
      status: null | string;
      content_hash: null | string;
      amendment_intent: null | string;
      approval_attestation: null | string;
      withdrawal_reason: null | string;
      mask: null | string;
      /** Format: int64 */
      revision?: null | number | string;
    };
    Kernel_KernelReleaseLegalHoldRequest: {
      reason?: null | string;
    };
    Kernel_KernelRequalifyRequest: {
      family: string;
      reason?: null | string;
    };
    Kernel_KernelRetainedProtocolVersionResponse: {
      ref: string;
      /** Format: int32 */
      number: number | string;
      status: string;
      content_hash: null | string;
      approval_attestation_ref: null | string;
      withdrawal_reason: null | string;
    };
    Kernel_KernelReviewArtifactVersionRequest: {
      meaning?: null | string;
      expected_content_hash?: null | string;
      /** Format: uuid */
      attestation_id?: null | string;
    };
    Kernel_KernelScheduleChangeResponse: {
      activity_id: string;
      change: string;
      before: null | components["schemas"]["Kernel_KernelPlannedVisitResponse"];
      after: null | components["schemas"]["Kernel_KernelPlannedVisitResponse"];
      protocol_element?: null | string;
    };
    Kernel_KernelScheduleOfActivitiesResponse: {
      version: string;
      content_hash: null | string;
      hash: string;
      title: string;
      epochs: components["schemas"]["Kernel_KernelSoaEpochResponse"][];
      columns: components["schemas"]["Kernel_KernelSoaColumnResponse"][];
      rows: components["schemas"]["Kernel_KernelSoaRowResponse"][];
      footnotes: components["schemas"]["Kernel_KernelSoaFootnoteResponse"][];
    };
    Kernel_KernelSearchHitResponse: {
      ref: string;
      kind: string;
      title: string;
      code: null | string;
      detail: null | string;
      exact_code: boolean;
      /** Format: double */
      rank: number | string;
    };
    Kernel_KernelSetTimeZoneRequest: {
      time_zone: null | string;
    };
    Kernel_KernelSimulatedValidationFindingResponse: {
      rule_id: string;
      /** Format: int32 */
      rule_version: number | string;
      severity: string;
      stage: string;
      dataset: string;
      subject: string;
      explanation: string;
    };
    Kernel_KernelSimulationAsOfResponse: {
      /** Format: date-time */
      valid_at: string;
      /** Format: date-time */
      known_at: string;
    };
    Kernel_KernelSimulationResponse: {
      scope: string;
      as_of: components["schemas"]["Kernel_KernelSimulationAsOfResponse"];
      candidate: components["schemas"]["Kernel_KernelCandidateSummaryResponse"];
      engine_versions: components["schemas"]["Kernel_KernelEngineVersionResponse"][];
      input_hash: string;
      result_hash: string;
      structural_diff: components["schemas"]["Kernel_KernelElementChangeResponse"][];
      schedule_changes: components["schemas"]["Kernel_KernelScheduleChangeResponse"][];
      masked: components["schemas"]["Kernel_KernelMaskedPartResponse"][];
      dependents:
        null | components["schemas"]["Kernel_KernelDependentsResponse"];
      matrix_gaps: components["schemas"]["Kernel_KernelMatrixGapFindingResponse"][];
      is_empty: boolean;
      operational_impact?:
        null | components["schemas"]["Kernel_KernelOperationalImpactResponse"];
      projection_changes?:
        | null
        | components["schemas"]["Kernel_KernelProjectionDatasetChangeResponse"][];
      validation_delta?:
        null | components["schemas"]["Kernel_KernelValidationDeltaResponse"];
    };
    Kernel_KernelSiteSummaryResponse: {
      ref: string;
      code: string;
      name: string;
      country: string;
      institution_ref: string;
      institution_code: string;
      institution_name: string;
      /** @default true */
      is_active: boolean;
      /**
       * Format: int32
       * @default 0
       */
      linked_study_count: number | string;
      time_zone?: null | string;
    };
    Kernel_KernelSiteTimeZoneResponse: {
      site_ref: string;
      time_zone: null | string;
      changed: boolean;
    };
    Kernel_KernelSoaAmendmentDiffResponse: {
      directives: components["schemas"]["Kernel_KernelSoaDirectiveResponse"][];
      impacted_elements: string[];
      impacted_concepts: string[];
      undeclared: string[];
      changes_schedule: boolean;
      changes_eligibility: boolean;
      protocol_elements?: null | {
        [key: string]: string;
      };
    };
    Kernel_KernelSoaColumnResponse: {
      activity_id: string;
      name: string;
      epoch_id: string;
      /** Format: int32 */
      study_day: null | number | string;
      /** Format: int32 */
      window_before: number | string;
      /** Format: int32 */
      window_after: number | string;
      locations: string[];
      footnotes: (number | string)[];
      /** @default false */
      repeating: boolean;
      protocol_element?: null | string;
    };
    Kernel_KernelSoaDirectiveResponse: {
      kind: string;
      element_id: string;
      impacted_elements: string[];
      impacted_concepts: string[];
      before: null | components["schemas"]["Kernel_KernelSoaVisitResponse"];
      after: null | components["schemas"]["Kernel_KernelSoaVisitResponse"];
      /** Format: int32 */
      frequency_before: null | number | string;
      /** Format: int32 */
      frequency_after: null | number | string;
      collected_at_added: null | string[];
      collected_at_removed: null | string[];
      protocol_element?: null | string;
      protocol_elements?: null | {
        [key: string]: string;
      };
    };
    Kernel_KernelSoaEpochResponse: {
      epoch_id: string;
      name: string;
      /** Format: int32 */
      order: number | string;
      /** Format: int32 */
      first_column: number | string;
      /** Format: int32 */
      column_count: number | string;
      protocol_element?: null | string;
    };
    Kernel_KernelSoaFootnoteResponse: {
      /** Format: int32 */
      number: number | string;
      kind: string;
      text: string;
    };
    Kernel_KernelSoaRowResponse: {
      collection_spec_id: string;
      name: string;
      item_ids: string[];
      concepts: string[];
      columns: (number | string)[];
      /** Format: int32 */
      frequency: number | string;
      footnotes: (number | string)[];
      /** @default false */
      repeating: boolean;
      protocol_element?: null | string;
      form_version_snapshot?: null | string;
      item_protocol_elements?: null | {
        [key: string]: string;
      };
    };
    Kernel_KernelSoaVisitResponse: {
      epoch_id: string;
      /** Format: int32 */
      study_day: null | number | string;
      /** Format: int32 */
      window_before: number | string;
      /** Format: int32 */
      window_after: number | string;
      locations: string[];
    };
    Kernel_KernelStudyRetentionResponse: {
      ref: string;
      code: string;
      title: string;
      phase: string;
      status: string;
      is_active: boolean;
      /** Format: date-time */
      withdrawn_at: null | string;
      withdrawal_reason: null | string;
      withdrawal_attestation_ref: null | string;
      legal_hold_active: boolean;
      retention_policy: null | string;
      /** Format: date-time */
      retention_until: null | string;
      protocol_versions: components["schemas"]["Kernel_KernelRetainedProtocolVersionResponse"][];
    };
    Kernel_KernelStudySiteSummaryResponse: {
      ref: string;
      /** Format: uuid */
      study_site_id: string;
      study_site_ref: string;
      study_ref: string;
      site_ref: string;
      site_code: string;
      site_name: string;
      country: string;
      institution_ref: string;
      institution_code: string;
      institution_name: string;
      status: string;
      effective_versions: components["schemas"]["Kernel_KernelEffectiveVersionResponse"][];
      /** @default  */
      study_code: string;
      /** @default true */
      is_active: boolean;
      time_zone?: null | string;
    };
    Kernel_KernelStudySiteTimeZoneResponse: {
      study_site_ref: string;
      time_zone: null | string;
      effective_time_zone: null | string;
      changed: boolean;
    };
    Kernel_KernelStudySummaryResponse: {
      ref: string;
      code: string;
      title: string;
      phase: string;
      sponsor_ref: string;
      sponsor_code: string;
      sponsor_name: string;
      /** Format: int32 */
      site_count: number | string;
      linked_site?:
        null | components["schemas"]["Kernel_KernelStudySiteSummaryResponse"];
      initial_version_ref?: null | string;
      /** Format: date-time */
      recorded_at?: null | string;
      /** Format: uuid */
      activity_id?: null | string;
    };
    Kernel_KernelStudyWithdrawalResponse: {
      ref: string;
      code: string;
      title: string;
      status: string;
      is_active: boolean;
      /** Format: date-time */
      withdrawn_at: string;
      withdrawal_reason: string;
      withdrawal_attestation_ref: string;
      legal_hold_active: boolean;
      retention_policy: string;
      /** Format: date-time */
      retention_until: null | string;
    };
    Kernel_KernelSubscriptionScopingResponse: {
      study_phase: string;
      /** Format: int32 */
      study_duration_months: number | string;
      countries: string[];
      /** Format: int32 */
      site_count: number | string;
      /** Format: int32 */
      participant_count: number | string;
      /** Format: int32 */
      active_study_count: number | string;
      billing_confirmation?: null | string;
    };
    Kernel_KernelTemplateActivityAssignmentRequest: {
      template_id: string;
      activity_ids: string[];
    };
    Kernel_KernelTrialOnboardingRequest: {
      organization_name: string;
      residency?: null | string;
      tier?: null | string;
      site_time_zone?: null | string;
    };
    Kernel_KernelTrialOnboardingResponse: {
      newly_provisioned: boolean;
      tenant_code: string;
      tenant_ref: string;
      organization_ref: string;
      sandbox_institution_ref: string;
      sandbox_institution_code: string;
      sandbox_site_ref: string;
      sandbox_site_code: string;
      sandbox_site_name: string;
      sandbox_site_country: string;
      person_ref: string;
      membership_ref: string;
      admin_role_ref: string;
      admin_grant_ref: string;
      assigned_roles: string[];
      assigned_site_ids: string[];
      token_refresh_required: boolean;
      entitlements: components["schemas"]["Kernel_KernelEntitlementsResponse"];
    };
    Kernel_KernelUpgradeSubscriptionRequest: {
      tier: string;
    };
    Kernel_KernelValidationDeltaResponse: {
      opening: components["schemas"]["Kernel_KernelSimulatedValidationFindingResponse"][];
      resolving: components["schemas"]["Kernel_KernelSimulatedValidationFindingResponse"][];
      /** Format: int32 */
      unchanged_count: number | string;
    };
    Kernel_KernelVerifyAuditCheckpointRequest: {
      checkpoint: components["schemas"]["Kernel_KernelAuditCheckpointResponse"];
      entries: components["schemas"]["Kernel_KernelAuditEvidenceEntryResponse"][];
      public_key_pem?: null | string;
      /** Format: date-time */
      expected_cutoff_at_utc?: null | string;
    };
    Kernel_KernelVerifyProtectedExportRequest: {
      zip_archive_base64?: null | string;
      payload_base64?: null | string;
      envelope?:
        | null
        | components["schemas"]["Kernel_KernelProtectedExportSignatureEnvelopeDto"];
      public_key_pem?: null | string;
    };
    Kernel_KernelWithdrawStudyRequest: {
      meaning?: null | string;
      /** Format: uuid */
      attestation_id?: null | string;
      /** @default true */
      legal_hold_active: boolean;
      retention_policy?: null | string;
      /** Format: date-time */
      retention_until?: null | string;
    };
    Kernel_KernelZoomStepResponse: {
      level: string;
      label: null | string;
      ref: null | string;
      mask: null | string;
    };
    /**
     * @description Why a kernel read returned an object as `Masked(kind, reason)` instead of its reference (ADR-2471, Canvas
     *     PX-20). Every kernel read that can reach blinded or identity-layer content uses this shape: the object stays in
     *     the result, so a path, count or trace never looks shorter than it is, but nothing identifies it.
     */
    Kernel_MaskReason: number;
    Kernel_MatrixGapCheckRequest: {
      protocol_content: string;
    };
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
    Kernel_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    /** @description Asymmetrically signed envelope attesting to a protected clinical export payload or bundle manifest (`CORE-NFR-710`). */
    Kernel_ProtectedExportSignatureEnvelope: {
      payload_sha256: string;
      content_type: string;
      subject_ref: string;
      /** Format: date-time */
      generated_at_utc: string;
      /** Format: date-time */
      valid_at_utc: string;
      /** Format: date-time */
      known_at_utc: string;
      disclosure: string;
      hidden_more_exist: boolean;
      key_id: string;
      algorithm: string;
      envelope_version: string;
      signature_base64: string;
    };
    /** @description Request to promote an identified release into a target environment (`CORE-FEAT-756`). */
    Kernel_ReleasePromotionRequest: {
      /** @description Release version tag (e.g., `2.4.0`). */
      release_tag: string;
      /** @description Digest-pinned container image digest to deploy. */
      image_digest_sha256: string;
      /** @description Target configuration revision identifier to bind. */
      config_revision_id: string;
      /** @description SHA-256 digest of the target configuration revision. */
      config_revision_sha256: string;
      /** @description Target environment name. */
      target_environment: string;
      /** @description Declared compatibility envelope for the release. */
      envelope: components["schemas"]["Kernel_VersionCompatibilityEnvelope"];
      /** @description Authenticated release approver actor ID. */
      promoted_by: string;
      /** @description Qualification decision that must match every pinned artifact verbatim. */
      qualification: components["schemas"]["Kernel_ReleaseQualificationEvidence"];
    };
    /** @description Pinned qualification decision binding release image digest, configuration revision, and compatibility envelope. */
    Kernel_ReleaseQualificationEvidence: {
      /** @description Immutable qualification run identifier. */
      qualification_id: string;
      /** @description Digest-pinned container image reference (`sha256:...`). */
      image_digest_sha256: string;
      /** @description Qualified target configuration revision identifier. */
      config_revision_id: string;
      /** @description SHA-256 digest of the qualified configuration revision. */
      config_revision_sha256: string;
      /** @description Target environment for which qualification passed. */
      target_environment: string;
      /** @description Qualified version-overlap compatibility envelope. */
      envelope: components["schemas"]["Kernel_VersionCompatibilityEnvelope"];
      /** @description Actor or CI pipeline identity that issued the qualification decision. */
      qualified_by: string;
      /**
       * Format: date-time
       * @description UTC timestamp when qualification completed.
       */
      qualified_at_utc: string;
    };
    Kernel_SaveSimulationReportRequest: {
      title: null | string;
      result: null | components["schemas"]["Kernel_KernelSimulationResponse"];
      /** Format: uuid */
      artifact_id?: null | string;
      /** Format: uuid */
      artifact_version_id?: null | string;
    };
    /** @description Reference to a secret or environment binding required by a candidate configuration revision. */
    Kernel_SecretBindingReference: {
      /** @description Logical configuration key (e.g., `Security:GatewaySecret`). */
      key: string;
      /** @description Secret provider name (e.g., `env`, `keyvault`, `kms`). */
      provider: string;
      /** @description Provider-specific reference identifier; never contains raw secret material. */
      reference_uri: string;
      /**
       * @description True when the binding is mandatory for activation.
       * @default true
       */
      required: boolean;
    };
    Kernel_SimulateProtocolRequest: {
      base_version_ref: null | string;
      stored_version_ref: null | string;
      candidate_content: null | string;
      /** Format: date-time */
      valid_at?: null | string;
      /** Format: date-time */
      known_at?: null | string;
      kind?: null | string;
      study_ref?: null | string;
      library_item_ref?: null | string;
      base_library_item_ref?: null | string;
      standard_version_ref?: null | string;
    };
    /** @description Strongly-typed UUIDv7 identifier for a Tenant (isolation and customer contractual boundary). */
    Kernel_TenantId: string;
    /**
     * @description Declared compatibility envelope governing concurrent predecessor/candidate operation and rollback readability
     *     (`CORE-FEAT-757`, `CORE-NFR-707`).
     */
    Kernel_VersionCompatibilityEnvelope: {
      /** @description Minimum semantic version capable of reading state accepted under this envelope. */
      min_compatible_reader_version: string;
      /** @description Maximum semantic version permitted to write under this envelope. */
      max_writer_version: string;
      /** @description Canonical identifier of the persisted schema/state format accepted during overlap. */
      accepted_state_format: string;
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
  KernelHealthCheck: {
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
          "application/json": components["schemas"]["Kernel_AnonymousTypeOfstringAndstring"];
        };
      };
    };
  };
  KernelStatus: {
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
          "application/json": components["schemas"]["Kernel_AnonymousTypeOfstringAndstring"];
        };
      };
    };
  };
  KernelGetCoreOperationalReadiness: {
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
  KernelListCoreOperationalIncidents: {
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
  KernelRequalifyCoreOperationFamily: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelRequalifyRequest"];
      };
    };
    responses: {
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
      /** @description Unprocessable Entity. Kernel errors: `K.Command.Invalid`. */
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
  KernelActivateConfigurationRevision: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_ConfigurationRevisionCandidate"];
      };
    };
    responses: {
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
      /** @description Unprocessable Entity. Kernel errors: `K.Command.Invalid`. */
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
  KernelPromoteRelease: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_ReleasePromotionRequest"];
      };
    };
    responses: {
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
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.Invalid`. */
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
  KernelEvaluateDestructiveDisposition: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_DestructiveDispositionRequest"];
      };
    };
    responses: {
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
      /** @description Unprocessable Entity. Kernel errors: `K.Command.Invalid`. */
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
  KernelListOperationalNotificationDeliveries: {
    parameters: {
      query?: {
        status?: string;
        channelKind?: string;
        eventType?: string;
        limit?: number | string;
        offset?: number | string;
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
          "application/json": components["schemas"]["Kernel_KernelOperationalNotificationDeliveriesResponse"];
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
      /** @description Unauthorized */
      401: {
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
  KernelListQuarantinedOutboxMessages: {
    parameters: {
      query?: {
        includeRequeued?: boolean;
        streamKey?: string;
        eventType?: string;
        limit?: number | string;
        offset?: number | string;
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
          "application/json": components["schemas"]["Kernel_KernelOutboxQuarantineResponse"];
        };
      };
      /** @description Unauthorized */
      401: {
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
  KernelRequeueQuarantinedOutboxMessage: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        quarantineId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelOutboxRequeueRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelOutboxRequeueResponse"];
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
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.Invalid`. */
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
  KernelGetNodes: {
    parameters: {
      query?: {
        ref?: string[];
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
          "application/json": components["schemas"]["Kernel_KernelBatchNodesResponse"];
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
      /** @description Service Unavailable */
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
  KernelGetNode: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        nodeRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelNodeResponse"];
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
      /** @description Service Unavailable */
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
  KernelGetZoomPath: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        nodeRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelZoomStepResponse"][];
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
      /** @description Service Unavailable */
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
  KernelGetChildren: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        nodeRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelChildResponse"][];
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
      /** @description Service Unavailable */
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
  KernelGetCommands: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        nodeRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelCommandResponse"][];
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
      /** @description Service Unavailable */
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
  KernelCanI: {
    parameters: {
      query: {
        capability: string;
        resource: string;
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
          "application/json": components["schemas"]["Kernel_KernelDecisionResponse"];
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
      /** @description Service Unavailable */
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
  KernelSearch: {
    parameters: {
      query: {
        q: string;
        kind?: string[];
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
          "application/json": components["schemas"]["Kernel_KernelSearchHitResponse"][];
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
      /** @description Service Unavailable */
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
  KernelSearchAuthorized: {
    parameters: {
      query: {
        q: string;
        kind?: string[];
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
          "application/json": components["schemas"]["Kernel_KernelAuthorizedSearchResponse"];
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
      /** @description Service Unavailable */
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
  KernelLookupEnrollment: {
    parameters: {
      query?: {
        study_code?: string;
        subject_code?: string;
        site_code?: string;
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
          "application/json": components["schemas"]["Kernel_KernelEnrollmentLookupResponse"];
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
      /** @description Service Unavailable */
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
  KernelGetEnrollmentSchedule: {
    parameters: {
      query?: {
        as_of?: string;
        time_zone?: string;
      };
      header?: never;
      path: {
        enrollmentRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelEnrollmentScheduleResponse"];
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
      /** @description Service Unavailable */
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
  KernelListProtocolVersions: {
    parameters: {
      query?: never;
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
          "application/json": components["schemas"]["Kernel_KernelProtocolVersionResponse"][];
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
      /** @description Service Unavailable */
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
  KernelGetProtocolVersion: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        versionRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelProtocolVersionResponse"];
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
      /** @description Service Unavailable */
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
  KernelGetScheduleOfActivities: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        versionRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelScheduleOfActivitiesResponse"];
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
      /** @description Service Unavailable */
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
  KernelGetProtocolVersionUsdmTimeline: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        versionRef: string;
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
          "application/json": string;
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
      /** @description Service Unavailable */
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
  KernelTrace: {
    parameters: {
      query?: {
        direction?: string;
        depth?: number | string;
        edge_kind?: string[];
        valid_at?: string;
        known_at?: string;
      };
      header?: never;
      path: {
        nodeRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelLineageResponse"];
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
      /** @description Service Unavailable */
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
  KernelDependents: {
    parameters: {
      query?: {
        depth?: number | string;
        edge_kind?: string[];
        valid_at?: string;
        known_at?: string;
        authorized_only?: boolean;
      };
      header?: never;
      path: {
        nodeRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelDependentsResponse"];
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
      /** @description Service Unavailable */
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
  KernelAmendmentImpact: {
    parameters: {
      query?: {
        depth?: number | string;
        valid_at?: string;
        known_at?: string;
      };
      header?: never;
      path: {
        versionRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelAmendmentImpactResponse"];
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
      /** @description Service Unavailable */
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
  KernelActivity: {
    parameters: {
      query?: {
        scope?: string;
        family?: string[];
        actor?: string;
        from?: string;
        to?: string;
        before?: string;
        limit?: number | string;
        include_nodes?: boolean;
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
          "application/json": components["schemas"]["Kernel_KernelActivityPageResponse"];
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
      /** @description Service Unavailable */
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
  KernelAuditEvidence: {
    parameters: {
      query?: {
        scope?: string;
        actor?: string;
        delegated_client?: string;
        outcome?: string;
        from?: string;
        to?: string;
        after_sequence?: number | string;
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
          "application/json": components["schemas"]["Kernel_KernelAuditEvidencePageResponse"];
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
      /** @description Service Unavailable */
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
  KernelAuditCheckpointLatest: {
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
          "application/json": components["schemas"]["Kernel_KernelAuditCheckpointResponse"];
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
  KernelAuditCheckpointVerify: {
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
          | components["schemas"]["Kernel_KernelVerifyAuditCheckpointRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelAuditCheckpointVerificationResponse"];
        };
      };
      /** @description Bad Request. Kernel errors: `K.AuditCheckpoint.VerificationRequestInvalid`. */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.AuditCheckpoint.VerifierAccountabilityRequired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Payload Too Large. Kernel errors: `K.AuditCheckpoint.VerificationPayloadTooLarge`. */
      413: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelListLegalHolds: {
    parameters: {
      query?: {
        include_released?: boolean;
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
          "application/json": components["schemas"]["Kernel_KernelLegalHoldResponse"][];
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
  KernelPlaceLegalHold: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelPlaceLegalHoldRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelLegalHoldResponse"];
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
      /** @description Not Found. Kernel errors: `K.LegalHold.StudyNotFound`. */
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
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.LegalHold.ScopeKeyRequired`. */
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
  KernelReleaseLegalHold: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        holdId: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelReleaseLegalHoldRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelLegalHoldResponse"];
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
      /** @description Not Found. Kernel errors: `K.LegalHold.NotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.LegalHold.AlreadyReleased`, `K.Recovery.WriteAuthorityFenced`. */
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
  KernelListDispositionDecisions: {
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
          "application/json": components["schemas"]["Kernel_KernelDispositionDecisionResponse"][];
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
  KernelListClinicalNotificationSubscriptions: {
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
          "application/json": components["schemas"]["Kernel_KernelClinicalNotificationSubscriptionResponse"][];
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
  KernelCreateClinicalNotificationSubscription: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_CreateClinicalNotificationSubscriptionRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelClinicalNotificationSubscriptionResponse"];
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
      /** @description Not Found. Kernel errors: `K.Command.ReferencedResourceNotFound`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.Invalid`. */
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
  KernelListEligibleNotificationDeliveries: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        subscriptionId: string;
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
          "application/json": components["schemas"]["Kernel_KernelEligibleNotificationDeliveryResponse"][];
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
  KernelExportStudySnapshot: {
    parameters: {
      query?: {
        format?: string;
        lock_filter?: string;
        as_of?: string;
        valid_at?: string;
        known_at?: string;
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
        content?: never;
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
  KernelGetStudyExportSignature: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyRef: string;
        versionId: string;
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
          "application/json": components["schemas"]["Kernel_ProtectedExportSignatureEnvelope"];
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
  KernelExportEnrollmentCasebook: {
    parameters: {
      query?: {
        format?: string;
        as_of?: string;
        valid_at?: string;
        known_at?: string;
      };
      header?: never;
      path: {
        enrollmentRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelCasebookResponse"];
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
  KernelVerifyProtectedExport: {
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
          | components["schemas"]["Kernel_KernelVerifyProtectedExportRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelProtectedExportVerificationResponse"];
        };
      };
      /** @description Bad Request. Kernel errors: `K.ProtectedExport.VerificationRequestInvalid`. */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.ProtectedExport.VerifierAccountabilityRequired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Payload Too Large. Kernel errors: `K.ProtectedExport.VerificationPayloadTooLarge`. */
      413: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelSimulateProtocol: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_SimulateProtocolRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelSimulationResponse"];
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
      /** @description Not Found. Kernel errors: `K.Simulation.LibraryItemUnknown`, `K.Simulation.StudyUnknown`, `K.Simulation.VersionUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Simulation.VersionStale`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Simulation.BaseNotFrozen`, `K.Simulation.ContentInvalid`, `K.Simulation.ElementIdDuplicated`, `K.Simulation.MappingSpecificationInvalid`, `K.Simulation.RulePackInvalid`. */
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
  KernelSaveSimulationReport: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_SaveSimulationReportRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelArtifactResponse"];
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
      /** @description Not Found. Kernel errors: `K.Evidence.StudyUnknown`. */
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
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Evidence.ContentInvalid`, `K.Evidence.KindInvalid`, `K.Evidence.SimulationReportInvalid`, `K.Evidence.TitleInvalid`. */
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
  KernelReviewArtifactVersion: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        artifactVersionRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelReviewArtifactVersionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelArtifactReviewAttestationResponse"];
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
      /** @description Not Found. Kernel errors: `K.Trust.TargetUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Trust.TargetContentChanged`, `K.Trust.TargetNotSignable`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Protocol.AttestationRejected`, `K.Trust.MethodRequired`, `K.Trust.TargetKindUnsupported`. */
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
  KernelMatrixGapCheck: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_MatrixGapCheckRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelMatrixGapFindingResponse"][];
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
    };
  };
  KernelListStudies: {
    parameters: {
      query?: {
        include_withdrawn?: boolean;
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
          "application/json": components["schemas"]["Kernel_KernelStudySummaryResponse"][];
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
  KernelCreateStudy: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelCreateStudyRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelStudySummaryResponse"];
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
      /** @description Not Found. Kernel errors: `K.Identity.TenantUnknown`, `K.Study.SiteUnknown`, `K.Study.SponsorUnknown`, `K.Study.StudyUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Protocol.ConformanceContextMismatch`, `K.Recovery.WriteAuthorityFenced`, `K.Study.AlreadyLinked`, `K.Study.StudyCodeTaken`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Identity.CodeRequired`, `K.Identity.NameRequired`, `K.Protocol.ConformanceRejected`, `K.Protocol.ContentInvalid`, `K.Protocol.ContentRequired`, `K.Study.CodeRequired`, `K.Study.TimeZoneInvalid`, `K.Study.TitleRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Service Unavailable. Kernel errors: `K.Protocol.ConformanceIndeterminate`. */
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
  KernelWithdrawStudy: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelWithdrawStudyRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelStudyWithdrawalResponse"];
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
      /** @description Not Found. Kernel errors: `K.Study.StudyUnknown`, `K.Trust.TargetUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Study.AlreadyWithdrawn`, `K.Trust.TargetContentChanged`, `K.Trust.TargetNotSignable`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Study.AttestationRejected`, `K.Study.RetentionPolicyInvalid`, `K.Trust.MethodRequired`, `K.Trust.TargetKindUnsupported`. */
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
  KernelGetStudyRetention: {
    parameters: {
      query?: never;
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
          "application/json": components["schemas"]["Kernel_KernelStudyRetentionResponse"];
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
  KernelSetSiteTimeZone: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        siteRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelSetTimeZoneRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelSiteTimeZoneResponse"];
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
      /** @description Not Found. Kernel errors: `K.Study.SiteUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Study.TimeZoneFixedByRecordedVisits`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Study.TimeZoneInvalid`. */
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
  KernelSetStudySiteTimeZone: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studySiteRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelSetTimeZoneRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelStudySiteTimeZoneResponse"];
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
      /** @description Not Found. Kernel errors: `K.Effectivity.StudySiteUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Study.TimeZoneFixedByRecordedVisits`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Study.TimeZoneInvalid`. */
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
  KernelListOrganizations: {
    parameters: {
      query?: {
        kind?: string;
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
          "application/json": components["schemas"]["Kernel_KernelOrganizationSummaryResponse"][];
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
  KernelCreateOrganization: {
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
          | components["schemas"]["Kernel_KernelCreateOrganizationRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelOrganizationSummaryResponse"];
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
      /** @description Not Found. Kernel errors: `K.Identity.TenantUnknown`. */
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
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Identity.CodeRequired`, `K.Identity.NameRequired`. */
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
  KernelListSites: {
    parameters: {
      query?: {
        institutionRef?: string;
        country?: string;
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
          "application/json": components["schemas"]["Kernel_KernelSiteSummaryResponse"][];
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
  KernelCreateSite: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelCreateSiteRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelSiteSummaryResponse"];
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
      /** @description Not Found. Kernel errors: `K.Identity.TenantUnknown`, `K.Study.InstitutionUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Study.SiteCodeTaken`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Identity.CodeRequired`, `K.Identity.NameRequired`, `K.Study.CodeRequired`, `K.Study.CountryInvalid`, `K.Study.NameRequired`, `K.Study.TimeZoneInvalid`. */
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
  KernelListStudySites: {
    parameters: {
      query?: {
        valid_at?: string;
        known_at?: string;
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
          "application/json": components["schemas"]["Kernel_KernelStudySiteSummaryResponse"][];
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
  KernelLinkSiteToStudy: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelLinkSiteToStudyRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelStudySiteSummaryResponse"];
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
      /** @description Not Found. Kernel errors: `K.Study.InstitutionUnknown`, `K.Study.SiteUnknown`, `K.Study.StudyUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Study.AlreadyLinked`, `K.Study.SiteCodeTaken`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Study.CodeRequired`, `K.Study.CountryInvalid`, `K.Study.NameRequired`, `K.Study.TimeZoneInvalid`. */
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
  KernelListProtocolTemplates: {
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
          "application/json": components["schemas"]["Kernel_KernelProtocolTemplateResponse"][];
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
  KernelGetProtocolDesignSummary: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        versionRef: string;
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
          "application/json": components["schemas"]["Kernel_KernelProtocolDraftSummaryResponse"];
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
  KernelImportProtocolDraft: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyRef: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelImportProtocolJsonRequest"];
        "multipart/form-data": components["schemas"]["Kernel_KernelImportProtocolJsonRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelProtocolDraftSummaryResponse"];
        };
      };
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelProtocolDraftSummaryResponse"];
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
      /** @description Not Found. Kernel errors: `K.Aggregate.NotFound`, `K.Identity.TenantUnknown`, `K.Knowledge.CodeSystemUnknown`, `K.Protocol.StudyUnknown`, `K.Standards.StandardVersionUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Protocol.FirstVersionExists`, `K.Protocol.InvalidTransition`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Payload Too Large */
      413: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Identity.NameRequired`, `K.Knowledge.CodeSystemUriInvalid`, `K.Knowledge.ConceptLabelRequired`, `K.Knowledge.DuplicateEntry`, `K.Knowledge.EntriesInvalid`, `K.Knowledge.ExternalCodeMismatch`, `K.Knowledge.LicenseMismatch`, `K.Knowledge.PackageInvalid`, `K.Knowledge.VersionRequired`, `K.Protocol.AmendmentInvalid`, `K.Protocol.AmendmentNotAllowed`, `K.Protocol.ContentInvalid`, `K.Protocol.ContentRequired`, `K.Standards.LibraryItemInvalid`. */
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
  KernelListAdmittedTerminologyFormats: {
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
          "application/json": components["schemas"]["Kernel_KernelAdmittedTerminologyFormatResponse"][];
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
  KernelGetCdiscCtPackageVersion: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        package: string;
        version: string;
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
          "application/json": components["schemas"]["Kernel_KernelCdiscCtPackageVersionResponse"];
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
  KernelImportCdiscCtPackage: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "multipart/form-data": components["schemas"]["Kernel_KernelImportCdiscCtPackageRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelCdiscCtPackageImportResponse"];
        };
      };
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelCdiscCtPackageImportResponse"];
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
      /** @description Not Found. Kernel errors: `K.Identity.TenantUnknown`, `K.Knowledge.CodeSystemUnknown`. */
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
      /** @description Payload Too Large */
      413: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Knowledge.CodeSystemUriInvalid`, `K.Knowledge.DuplicateEntry`, `K.Knowledge.EntriesInvalid`, `K.Knowledge.LicenseMismatch`, `K.Knowledge.PackageChecksumMismatch`, `K.Knowledge.PackageInvalid`, `K.Knowledge.VersionRequired`. */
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
  KernelGetEntitlements: {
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
          "application/json": components["schemas"]["Kernel_KernelEntitlementsResponse"];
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
      /** @description Service Unavailable */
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
  KernelGetEntitlementPosture: {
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
          "application/json": components["schemas"]["Kernel_KernelEntitlementPostureResponse"];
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
      /** @description Service Unavailable */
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
  KernelUpgradeSubscriptionTier: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelUpgradeSubscriptionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelEntitlementsResponse"];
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
      /** @description Not Found. Kernel errors: `K.Commercial.SubscriptionUnknown`. */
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
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Commercial.EntitlementRequired`, `K.Commercial.SubscriptionRequired`, `K.Commercial.TierInvalid`. */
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
  KernelActivateSubscription: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Kernel_KernelActivateSubscriptionRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelEntitlementsResponse"];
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
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Commercial.QuoteInvalid`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Commercial.SubscriptionUnknown`. */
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
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Commercial.EntitlementRequired`, `K.Commercial.ScopingInvalid`, `K.Commercial.SubscriptionRequired`, `K.Commercial.TierInvalid`. */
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
  KernelBootstrapTrialWorkspace: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelTrialOnboardingRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelTrialOnboardingResponse"];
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
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Commercial.OnboardingCallerInvalid`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Identity.TenantUnknown`, `K.Study.InstitutionUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Authority.RoleCodeTaken`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Study.SiteCodeTaken`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Authority.CapabilityInvalid`, `K.Authority.GrantTargetInvalid`, `K.Authority.RoleCodeInvalid`, `K.Authority.RoleNameInvalid`, `K.Authority.ScopeInvalid`, `K.Authority.ValidityInvalid`, `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Commercial.EntitlementRequired`, `K.Commercial.SubscriptionRequired`, `K.Commercial.TierInvalid`, `K.Commercial.TrialWindowInvalid`, `K.Identity.CodeRequired`, `K.Identity.MembershipRequired`, `K.Identity.NameRequired`, `K.Identity.PersonRequired`, `K.Identity.ResidencyInvalid`, `K.Study.CodeRequired`, `K.Study.CountryInvalid`, `K.Study.NameRequired`, `K.Study.TimeZoneInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Bad Gateway. Kernel errors: `K.Commercial.IdentityProviderSyncFailed`. */
      502: {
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
