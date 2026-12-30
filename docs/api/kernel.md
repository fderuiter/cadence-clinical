# kernel API

Generated from `docs/openapi/kernel_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/kernel/activity` | KernelActivity | What happened in a scope, newest first. |
| `POST` | `/api/v1/kernel/artifact-versions/{artifactVersionRef}/review` | KernelReviewArtifactVersion | Records a 21 CFR Part 11 Reviewed attestation bound to an immutable artifact version's content hash (attestation.sign, K-SIM-5). |
| `GET` | `/api/v1/kernel/authorization/can-i` | KernelCanI | Whether the caller may exercise a capability on an object now, and why. |
| `GET` | `/api/v1/kernel/enrollments/lookup` | KernelLookupEnrollment | Resolves a study code, subject code, and optional site code to pinned study and enrollment references. |
| `GET` | `/api/v1/kernel/enrollments/{enrollmentRef}/casebook` | KernelExportEnrollmentCasebook | Streams a participant casebook with revisions, queries, verifications, attestations and SHA-256 digests. |
| `GET` | `/api/v1/kernel/enrollments/{enrollmentRef}/schedule` | KernelGetEnrollmentSchedule | Computes the governing Schedule of Activities and expected calendar visit windows for an enrollment. |
| `GET` | `/api/v1/kernel/entitlements` | KernelGetEntitlements | The caller's tenant commercial subscription tier, trial state, and enabled product families. |
| `POST` | `/api/v1/kernel/entitlements/activate` | KernelActivateSubscription | Activates a Trialing or Expired commercial subscription after validating study scoping and a verified quote token. |
| `GET` | `/api/v1/kernel/entitlements/posture` | KernelGetEntitlementPosture | Minimal internal tenant commercial posture for the API gateway. |
| `POST` | `/api/v1/kernel/entitlements/tier` | KernelUpgradeSubscriptionTier | Switches the tenant's commercial evaluation tier in place while preserving trial countdown and clinical records. |
| `GET` | `/api/v1/kernel/evidence/audit` | KernelAuditEvidence | Reads hash-chained change evidence within an authorized scope and time window. |
| `GET` | `/api/v1/kernel/evidence/audit/checkpoints/latest` | KernelAuditCheckpointLatest | Returns the latest asymmetrically signed audit checkpoint envelope for the caller's tenant. |
| `POST` | `/api/v1/kernel/evidence/audit/checkpoints/verify` | KernelAuditCheckpointVerify | Verifies an exported audit stream against a signed checkpoint envelope using either the host's configured public key (default) or an explicitly supplied public PEM key (scoped as caller_supplied_key_only unless it matches the host key). |
| `POST` | `/api/v1/kernel/exports/verify` | KernelVerifyProtectedExport | Verifies a protected clinical export ZIP archive or detached payload against an ECDSA-P256-SHA256 signature envelope. |
| `GET` | `/api/v1/kernel/governance/disposition-decisions` | KernelListDispositionDecisions | Lists retained disposition decisions evaluated against the legal-hold guard. |
| `GET` | `/api/v1/kernel/governance/legal-holds` | KernelListLegalHolds | Lists active or historical legal holds for the caller's tenant. |
| `POST` | `/api/v1/kernel/governance/legal-holds` | KernelPlaceLegalHold | Places an audited legal hold over a tenant, study, subject, or record class. |
| `POST` | `/api/v1/kernel/governance/legal-holds/{holdId}/release` | KernelReleaseLegalHold | Releases an active legal hold by appending an immutable release event. |
| `GET` | `/api/v1/kernel/nodes` | KernelGetNodes | Resolves up to 100 NodeRefs to their summaries in one batch. |
| `GET` | `/api/v1/kernel/nodes/{nodeRef}` | KernelGetNode | Resolves a NodeRef to its summary. |
| `GET` | `/api/v1/kernel/nodes/{nodeRef}/children` | KernelGetChildren | The children of a scope node, with their own child counts. |
| `GET` | `/api/v1/kernel/nodes/{nodeRef}/commands` | KernelGetCommands | The kernel commands offered on an object, each with the caller's dry-run decision. |
| `GET` | `/api/v1/kernel/nodes/{nodeRef}/dependents` | KernelDependents | What depends on an object, grouped by kind with counts. |
| `GET` | `/api/v1/kernel/nodes/{nodeRef}/lineage` | KernelTrace | Walks an object's lineage backward to its inputs or forward to its dependents. |
| `GET` | `/api/v1/kernel/nodes/{nodeRef}/path` | KernelGetZoomPath | The zoom path from the tenant down to an object. |
| `GET` | `/api/v1/kernel/notifications/subscriptions` | KernelListClinicalNotificationSubscriptions | Lists clinical notification subscriptions owned by the current caller. |
| `POST` | `/api/v1/kernel/notifications/subscriptions` | KernelCreateClinicalNotificationSubscription | Creates and activates a clinical notification subscription against the effective channel profile. |
| `GET` | `/api/v1/kernel/notifications/subscriptions/{subscriptionId}/eligible-deliveries` | KernelListEligibleNotificationDeliveries | Lists committed event versions eligible for delivery on a subscription owned by the caller. |
| `POST` | `/api/v1/kernel/onboarding/trial` | KernelBootstrapTrialWorkspace | Provisions an isolated self-service trial workspace for an unbound authenticated OIDC caller. |
| `POST` | `/api/v1/kernel/operations/config/activate` | KernelActivateConfigurationRevision | Validates and atomically activates a controlled configuration revision. |
| `POST` | `/api/v1/kernel/operations/disposition/evaluate` | KernelEvaluateDestructiveDisposition | Evaluates an independent, dual-authorized, Part 11 e-signed destructive disposition request. |
| `GET` | `/api/v1/kernel/operations/incidents` | KernelListCoreOperationalIncidents | Returns authorized tenant-scoped historical operational incidents with privacy-safe correlation IDs. |
| `GET` | `/api/v1/kernel/operations/notifications/deliveries` | KernelListOperationalNotificationDeliveries | Lists tenant-scoped per-recipient deferred notification delivery outcomes for authorized operators. |
| `GET` | `/api/v1/kernel/operations/outbox/quarantine` | KernelListQuarantinedOutboxMessages | Lists tenant-scoped quarantined outbox messages holding back aggregate streams. |
| `POST` | `/api/v1/kernel/operations/outbox/quarantine/{quarantineId}/requeue` | KernelRequeueQuarantinedOutboxMessage | Atomically returns a quarantined outbox message to pending with audit attribution. |
| `GET` | `/api/v1/kernel/operations/readiness` | KernelGetCoreOperationalReadiness | Returns authorized per-operation-family readiness and active deployment identity. |
| `POST` | `/api/v1/kernel/operations/releases/promote` | KernelPromoteRelease | Promotes a digest-pinned release bound to retained qualification evidence. |
| `POST` | `/api/v1/kernel/operations/requalify` | KernelRequalifyCoreOperationFamily | Triggers fresh readiness requalification for a degraded operation family on the Kernel API host. |
| `GET` | `/api/v1/kernel/organizations` | KernelListOrganizations | Lists visible organizations in the caller's tenant. |
| `POST` | `/api/v1/kernel/organizations` | KernelCreateOrganization | Registers an organization such as a site institution or sponsor in the caller's tenant (organization.register). |
| `GET` | `/api/v1/kernel/protocol-templates` | KernelListProtocolTemplates | Lists bundled standard CDISC Library eCRF templates available for protocol draft import. |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}` | KernelGetProtocolVersion | One protocol version, without its content. |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/design-summary` | KernelGetProtocolDesignSummary | Returns a viewable summary of a protocol version's forms, ordered items, and import notes. |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/impact` | KernelAmendmentImpact | What depends on the version a protocol amendment changes (K-PROT-2). |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/schedule-of-activities` | KernelGetScheduleOfActivities | A protocol version's Schedule of Activities, compiled from its design. |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/usdm-timeline` | KernelGetProtocolVersionUsdmTimeline | Exports a protocol version's schedule as a lossless CDISC USDM 4.0 timeline JSON document (CORE-FEAT-710). |
| `POST` | `/api/v1/kernel/protocols/matrix-gap-check` | KernelMatrixGapCheck | Performs immediate real-time matrix gap check on a candidate protocol design graph. |
| `GET` | `/api/v1/kernel/search` | KernelSearch | Finds kernel objects in the caller's tenant by code or title. |
| `GET` | `/api/v1/kernel/search/authorized` | KernelSearchAuthorized | Finds kernel objects with pre-pagination visibility filtering, returning exact authorized totals and facets (PLAT-FEAT-702). |
| `POST` | `/api/v1/kernel/simulation/simulate` | KernelSimulateProtocol | Evaluates a candidate protocol version, mapping specification, or rule pack in memory at a bitemporal (valid_at, known_at) instant without database changes. |
| `GET` | `/api/v1/kernel/sites` | KernelListSites | Lists visible investigational sites in the caller's tenant. |
| `POST` | `/api/v1/kernel/sites` | KernelCreateSite | Registers an investigational site under a site institution in the caller's tenant (site.register). |
| `PUT` | `/api/v1/kernel/sites/{siteRef}/time-zone` | KernelSetSiteTimeZone | Sets or clears an investigational site's IANA time zone (site.set_time_zone, CORE-NFR-713). |
| `GET` | `/api/v1/kernel/status` | KernelStatus | Returns the Clinical Kernel API's operational status. |
| `GET` | `/api/v1/kernel/studies` | KernelListStudies | Lists visible active studies in the caller's tenant. Authorized records custodians (protocol.withdraw) may pass include_withdrawn=true to include withdrawn studies under retention. |
| `POST` | `/api/v1/kernel/studies` | KernelCreateStudy | Registers a new study in the caller's tenant with a signed reason for change (study.register), optional atomic initial protocol revision (CORE-FEAT-701), and optional one-step site link. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/exports` | KernelExportStudySnapshot | Streams a bitemporal study snapshot as CSV, CDISC ODM v1.3.2 XML, CDISC Dataset-JSON, SAS bundle ZIP, R bundle ZIP, or Study Archive ZIP. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/exports/{versionId}/signature` | KernelGetStudyExportSignature | Retrieves the detached ECDSA-P256-SHA256 signature sidecar (.sig.json) for a study export version. |
| `POST` | `/api/v1/kernel/studies/{studyRef}/protocol-imports` | KernelImportProtocolDraft | Synchronously imports ODM v1.3.2 XML, USDM v4 JSON, or bundled eCRF templates into a protocol draft. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/protocol-versions` | KernelListProtocolVersions | A study's protocol versions, newest first, without their content. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/retention` | KernelGetStudyRetention | Retrieves retained study withdrawal and protocol version history for authorized records custodians under retention policy (protocol.withdraw, CORE-FEAT-706). |
| `POST` | `/api/v1/kernel/studies/{studyRef}/simulation-reports` | KernelSaveSimulationReport | Registers an unmasked SimulationResult as an immutable SimulationReport artifact version for Part 11 review attestation (K-SIM-5). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/sites` | KernelListStudySites | Lists visible investigational sites linked to a study together with their activation status and currently effective protocol versions. |
| `POST` | `/api/v1/kernel/studies/{studyRef}/sites` | KernelLinkSiteToStudy | Links an investigational site (registering it inline when site details are supplied) to a study in the caller's tenant (site.register, study_site.link). |
| `POST` | `/api/v1/kernel/studies/{studyRef}/withdraw` | KernelWithdrawStudy | Records a 21 CFR Part 11 Withdrawn attestation bound to the study state and retires an active study under legal-hold retention (protocol.withdraw, CORE-FEAT-706). |
| `PUT` | `/api/v1/kernel/study-sites/{studySiteRef}/time-zone` | KernelSetStudySiteTimeZone | Sets or clears one study's IANA time zone at a site, overriding the site's own zone (study_site.set_time_zone, CORE-NFR-713). |
| `POST` | `/api/v1/kernel/terminology/cdisc-ct/packages` | KernelImportCdiscCtPackage | Loads a CDISC Controlled Terminology package into the caller's tenant through TerminologyPackageLoader in one audited transaction (code_system.import_version). |
| `GET` | `/api/v1/kernel/terminology/cdisc-ct/packages/{package}/versions/{version}` | KernelGetCdiscCtPackageVersion | Reads one pinned CDISC Controlled Terminology package version in the caller's tenant. |
| `GET` | `/api/v1/kernel/terminology/formats` | KernelListAdmittedTerminologyFormats | Lists the terminology package file formats admitted by Cadence Core (CORE-FEAT-719). |
| `GET` | `/healthz` | KernelHealthCheck | Clinical Kernel API health probe. |
