# kernel API

Generated from `docs/openapi/kernel_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/kernel/activity` | KernelActivity | What happened in a scope, newest first. |
| `POST` | `/api/v1/kernel/artifact-versions/{artifactVersionRef}/review` | KernelReviewArtifactVersion | Records a 21 CFR Part 11 Reviewed attestation bound to an immutable artifact version's content hash (attestation.sign, K-SIM-5). |
| `POST` | `/api/v1/kernel/assertions/{assertionRef}/retraction` | KernelRetractAssertion | Retracts a verification, review, answer or query assertion with the signed reason for change (assertion.retract). |
| `GET` | `/api/v1/kernel/authorization/can-i` | KernelCanI | Whether the caller may exercise a capability on an object now, and why. |
| `POST` | `/api/v1/kernel/effectivities/{effectivityRef}/status` | KernelChangeEffectivityStatus | Transitions an effectivity's status in valid time with supporting approval artifact evidence (effectivity.change_status, K-TIME-5). |
| `GET` | `/api/v1/kernel/enrollments/lookup` | KernelLookupEnrollment | Resolves a study code, subject code, and optional site code to pinned study and enrollment references. |
| `POST` | `/api/v1/kernel/enrollments/screen` | KernelScreenEnrollment | Registers a pseudonymous participant when needed and starts a screening enrollment at a study site (participant.screen). |
| `POST` | `/api/v1/kernel/enrollments/{enrollmentId}/status` | KernelChangeEnrollmentStatus | Transitions an enrollment along EnrollmentTransitions and assigns a gap-free enrollment number on Enrolled (enrollment.change_status). |
| `POST` | `/api/v1/kernel/enrollments/{enrollmentId}/withdraw` | KernelWithdrawParticipant | Withdraws a participant from an active enrollment with a signed attestation (participant.withdraw). |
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
| `GET` | `/api/v1/kernel/grants` | KernelListGrants | Queries canonical grants and delegations with bitemporal valid_at and known_at evaluation (K-TIME-1). |
| `POST` | `/api/v1/kernel/grants` | KernelIssueGrant | Issues a canonical bitemporal grant to an actor within a scope (grant.issue). |
| `POST` | `/api/v1/kernel/grants/{grantRef}/delegate` | KernelDelegateGrant | Delegates authority bounded by a parent grant carrying withGrantOption (grant.delegate). |
| `POST` | `/api/v1/kernel/grants/{grantRef}/revoke` | KernelRevokeGrant | Ends a grant or delegation's bitemporal validity at effective_at without erasing prior periods (grant.revoke). |
| `GET` | `/api/v1/kernel/identifier-types` | KernelListIdentifierTypes | Lists active configurable patient identifier types for the caller's tenant. |
| `POST` | `/api/v1/kernel/identifier-types` | KernelConfigureIdentifierType | Configures or updates a tenant-scoped patient identifier type validation and uniqueness policy (identifier_type.configure). |
| `POST` | `/api/v1/kernel/identity-vault/links` | KernelLinkParticipantToPerson | Links a study participant to a person across studies within approved jurisdictional residency (identity.link.cross_study). |
| `POST` | `/api/v1/kernel/identity-vault/participants/{participantId}/erase` | KernelEraseSiteLocalIdentity | Crypto-shreds a participant's site-local identifier after verifying fail-closed legal-hold clearance (identity.erase.site_local). |
| `POST` | `/api/v1/kernel/identity-vault/persons/{personId}/erase` | KernelErasePersonIdentity | Crypto-shreds a person's direct identifiers after verifying fail-closed legal-hold clearance (identity.erase.person). |
| `POST` | `/api/v1/kernel/identity-vault/persons/{personId}/links/reveal` | KernelRevealPersonLinks | Audits and reveals a person's cross-study linked participants, rejecting replayed idempotency keys (identity.reveal.links). |
| `GET` | `/api/v1/kernel/identity-vault/residency` | KernelGetIdentityResidency | Evaluates whether the caller's tenant data residency matches this deployment's active IdentityVault region. |
| `POST` | `/api/v1/kernel/library-items/{itemRef}/approve` | KernelApproveLibraryItem | Approves a draft library item version with an Approved attestation (library_item.approve). |
| `POST` | `/api/v1/kernel/locks` | KernelApplyLock | Applies a Frozen or Locked assertion to a study, study site, enrollment, form instance or observation (lock.apply). |
| `GET` | `/api/v1/kernel/locks/in-force` | KernelGetScopeWriteLock | Checks whether any active write-denying lock (Frozen or Locked) covers a study, study site, or enrollment scope. |
| `POST` | `/api/v1/kernel/locks/in-force/batch` | KernelGetBatchScopeWriteLocks | Checks in one batch pass whether any active write-denying lock (Frozen or Locked) covers a study or any supplied study sites. |
| `POST` | `/api/v1/kernel/locks/{lockRef}/release` | KernelReleaseLock | Releases a Frozen or Locked assertion with a signed retracting assertion (lock.release). |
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
| `POST` | `/api/v1/kernel/observations` | KernelRecordObservation | Records an observation for the participant of an enrollment (observation.record). |
| `GET` | `/api/v1/kernel/observations/{observationRef}` | KernelGetObservation | An observation with its revisions, the locks covering it, the assertions about it and its kernel audit entries. |
| `POST` | `/api/v1/kernel/observations/{observationRef}/corrections` | KernelCorrectObservation | Corrects an observation's value with the signed reason for change (observation.correct). |
| `POST` | `/api/v1/kernel/observations/{observationRef}/reviews` | KernelReviewObservation | Records medical or source data review of the current revision of an observation with the signed reason for change (observation.review). |
| `POST` | `/api/v1/kernel/observations/{observationRef}/verifications` | KernelVerifyObservation | Verifies the current revision of an observation against source with the signed reason for change (observation.verify). |
| `POST` | `/api/v1/kernel/onboarding/trial` | KernelBootstrapTrialWorkspace | Provisions an isolated self-service trial workspace for an unbound authenticated OIDC caller. |
| `POST` | `/api/v1/kernel/operations/config/activate` | KernelActivateConfigurationRevision | Validates and atomically activates a controlled configuration revision. |
| `POST` | `/api/v1/kernel/operations/disposition/evaluate` | KernelEvaluateDestructiveDisposition | Evaluates an independent, dual-authorized, Part 11 e-signed destructive disposition request. |
| `GET` | `/api/v1/kernel/operations/incidents` | KernelListCoreOperationalIncidents | Returns authorized tenant-scoped historical operational incidents with privacy-safe correlation IDs. |
| `GET` | `/api/v1/kernel/operations/readiness` | KernelGetCoreOperationalReadiness | Returns authorized per-operation-family readiness and active deployment identity. |
| `POST` | `/api/v1/kernel/operations/releases/promote` | KernelPromoteRelease | Promotes a digest-pinned release bound to retained qualification evidence. |
| `POST` | `/api/v1/kernel/operations/requalify` | KernelRequalifyCoreOperationFamily | Triggers fresh readiness requalification for a degraded operation family on the Kernel API host. |
| `GET` | `/api/v1/kernel/organizations` | KernelListOrganizations | Lists visible organizations in the caller's tenant. |
| `POST` | `/api/v1/kernel/organizations` | KernelCreateOrganization | Registers an organization such as a site institution or sponsor in the caller's tenant (organization.register). |
| `POST` | `/api/v1/kernel/patients` | KernelRegisterPatient | Registers a new patient with vault-sealed direct identifiers and blind-indexed search tokens (patient.register). |
| `POST` | `/api/v1/kernel/patients/consolidate` | KernelConsolidateDuplicatePatients | Consolidates a duplicate patient record into a surviving patient record while preserving moved-record provenance (patient.consolidate). |
| `GET` | `/api/v1/kernel/patients/search` | KernelSearchPatients | Searches active patients by blind-indexed name tokens or identifier values with INodeVisibility filtering before counting/pagination and returns pseudonymous candidates (patient.search). |
| `POST` | `/api/v1/kernel/patients/{participantId}/identifiers/{identifierId}/withdraw` | KernelWithdrawPatientIdentifier | Withdraws (voids) an active patient identifier with an audited reason, releasing its uniqueness slot (patient.identifier.withdraw). |
| `PUT` | `/api/v1/kernel/patients/{participantId}/preferred-identifier` | KernelSetPreferredPatientIdentifier | Promotes one active patient identifier to preferred while demoting any prior preferred identifier (patient.identifier.manage). |
| `POST` | `/api/v1/kernel/patients/{participantId}/reveal` | KernelRevealPatientIdentity | Audits and reveals a single patient's direct display name and active identifier values (identity.person.reveal). |
| `POST` | `/api/v1/kernel/privacy/dispositions` | KernelCreatePrivacyDisposition | Creates a tenant-scoped DSAR privacy disposition workflow record (privacy.disposition.manage). |
| `GET` | `/api/v1/kernel/privacy/dispositions/{dispositionId}` | KernelGetPrivacyDisposition | Retrieves a tenant-scoped DSAR privacy disposition record and its immutable verification receipt. |
| `POST` | `/api/v1/kernel/privacy/dispositions/{dispositionId}/complete` | KernelCompletePrivacyDisposition | Completes or refuses a DSAR privacy disposition with fail-closed legal-hold enforcement and a SHA-256 verification receipt (privacy.disposition.approve). |
| `GET` | `/api/v1/kernel/privacy/inventory` | KernelListPersonalFieldInventory | Lists tenant-scoped GDPR/HIPAA personal-field inventory entries. |
| `POST` | `/api/v1/kernel/privacy/inventory` | KernelRegisterPersonalFieldInventory | Registers or updates a tenant-scoped GDPR/HIPAA personal-field inventory entry (privacy.inventory.manage). |
| `GET` | `/api/v1/kernel/proposals/{proposalRef}` | KernelGetProposal | One proposal with its intent, plan, affected objects, requested capabilities, model, content hash and decision. |
| `POST` | `/api/v1/kernel/proposals/{proposalRef}/approval` | KernelApproveProposal | Records a 21 CFR Part 11 Approved attestation by the signer over the proposal's content hash and approves the open proposal (proposal.approve). Approval does not execute it. |
| `POST` | `/api/v1/kernel/proposals/{proposalRef}/rejection` | KernelRejectProposal | Rejects an open proposal; the signed reason for change is the rejection reason (proposal.reject). |
| `GET` | `/api/v1/kernel/protocol-templates` | KernelListProtocolTemplates | Lists bundled standard CDISC Library eCRF templates available for protocol draft import. |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}` | KernelGetProtocolVersion | One protocol version, without its content. |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/approval-readiness` | KernelGetProtocolApprovalReadiness | Evaluates read-only approval readiness, simulation report binding, and wire-masked explanation items for a protocol version prior to step-up authentication (K-PROT-2, K-SIM-5). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/approve` | KernelApproveProtocolVersion | Records a 21 CFR Part 11 Approved attestation bound to the frozen protocol content hash and approves the protocol version (protocol.approve). |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/design-summary` | KernelGetProtocolDesignSummary | Returns a viewable summary of a protocol version's forms, ordered items, and import notes. |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/effectivities` | KernelDeclareEffectivity | Declares a Pending protocol-version effectivity for the whole study, a country, or one study site (effectivity.declare). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/fork` | KernelForkProtocolVersion | Forks an approved protocol version into the study's next numbered Draft protocol amendment with optional expected-current concurrency and fail-closed conformance validation (protocol.amend, CORE-FEAT-703). |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/impact` | KernelAmendmentImpact | What depends on the version a protocol amendment changes (K-PROT-2). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/return-to-draft` | KernelReturnProtocolVersionToDraft | Returns an InReview protocol version to Draft, clearing its content hash so it can be revised (protocol.return_to_draft). |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/schedule-of-activities` | KernelGetScheduleOfActivities | A protocol version's Schedule of Activities, compiled from its design. |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/submit-for-review` | KernelSubmitProtocolVersionForReview | Freezes a draft protocol version's content, computes its content hash, and moves it to InReview (protocol.submit_for_review). |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/usdm-timeline` | KernelGetProtocolVersionUsdmTimeline | Exports a protocol version's schedule as a lossless CDISC USDM 4.0 timeline JSON document (CORE-FEAT-710). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/withdraw` | KernelWithdrawProtocolVersion | Records a 21 CFR Part 11 Withdrawn attestation bound to the frozen protocol content hash and withdraws an InReview or Approved protocol version (protocol.withdraw). |
| `POST` | `/api/v1/kernel/protocols/matrix-gap-check` | KernelMatrixGapCheck | Performs immediate real-time matrix gap check on a candidate protocol design graph. |
| `GET` | `/api/v1/kernel/qualification-requirements` | KernelListQualificationRequirements | Queries canonical qualification requirements with bitemporal valid_at and known_at evaluation (K-TIME-1). |
| `POST` | `/api/v1/kernel/qualification-requirements` | KernelDefineQualificationRequirement | Defines a bitemporal qualification requirement gating a capability within a scope (qualification_requirement.define). |
| `POST` | `/api/v1/kernel/qualification-requirements/{requirementRef}/retire` | KernelRetireQualificationRequirement | Retires a qualification requirement at effective_at while preserving earlier periods (qualification_requirement.retire). |
| `GET` | `/api/v1/kernel/qualifications` | KernelListQualifications | Queries canonical qualifications with bitemporal valid_at and known_at evaluation (K-TIME-1). |
| `POST` | `/api/v1/kernel/qualifications` | KernelRecordQualification | Records an artifact-backed bitemporal qualification for an actor (qualification.record). |
| `POST` | `/api/v1/kernel/qualifications/{qualificationRef}/revoke` | KernelRevokeQualification | Ends a qualification's bitemporal validity at effective_at (qualification.revoke). |
| `GET` | `/api/v1/kernel/roles` | KernelListRoles | Lists canonical roles defined in the caller's tenant. |
| `POST` | `/api/v1/kernel/roles` | KernelDefineRole | Defines an immutable capability bundle role in the caller's tenant (role.define). |
| `GET` | `/api/v1/kernel/search` | KernelSearch | Finds kernel objects in the caller's tenant by code or title. |
| `GET` | `/api/v1/kernel/search/authorized` | KernelSearchAuthorized | Finds kernel objects with pre-pagination visibility filtering, returning exact authorized totals and facets (PLAT-FEAT-702). |
| `POST` | `/api/v1/kernel/simulation/simulate` | KernelSimulateProtocol | Evaluates a candidate protocol version, mapping specification, or rule pack in memory at a bitemporal (valid_at, known_at) instant without database changes. |
| `GET` | `/api/v1/kernel/sites` | KernelListSites | Lists visible investigational sites in the caller's tenant. |
| `POST` | `/api/v1/kernel/sites` | KernelCreateSite | Registers an investigational site under a site institution in the caller's tenant (site.register). |
| `PUT` | `/api/v1/kernel/sites/{siteRef}/time-zone` | KernelSetSiteTimeZone | Sets or clears an investigational site's IANA time zone (site.set_time_zone, CORE-NFR-713). |
| `GET` | `/api/v1/kernel/status` | KernelStatus | Returns the Clinical Kernel API's operational status. |
| `GET` | `/api/v1/kernel/studies` | KernelListStudies | Lists visible active studies in the caller's tenant. Authorized records custodians (protocol.withdraw) may pass include_withdrawn=true to include withdrawn studies under retention. |
| `POST` | `/api/v1/kernel/studies` | KernelCreateStudy | Registers a new study in the caller's tenant with a signed reason for change (study.register), optional atomic initial protocol revision (CORE-FEAT-701), and optional one-step site link. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/artifacts` | KernelListStudyArtifacts | Lists evidence artifacts registered for a study, newest first. |
| `POST` | `/api/v1/kernel/studies/{studyRef}/artifacts` | KernelRegisterStudyArtifact | Registers an immutable study evidence artifact version such as an ethics approval, regulatory approval, or CTA acknowledgement (artifact.register). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/attention` | KernelGetStudyAttention | Lists a study's open proposals and active (Open or Investigating) validation findings in one attention read. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/effectivities` | KernelListStudyEffectivities | Lists bitemporal protocol-version effectivities declared for a study. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/exports` | KernelExportStudySnapshot | Streams a bitemporal study snapshot as CSV, CDISC ODM v1.3.2 XML, CDISC Dataset-JSON, SAS bundle ZIP, R bundle ZIP, or Study Archive ZIP. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/locks` | KernelListStudyLocks | Lists Frozen and Locked assertions recorded for a study at an optional bitemporal as_of cut. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/locks/readiness` | KernelGetStudyLockReadiness | Evaluates lock readiness across queries, missing required items, unverified revisions, unsigned forms, unopened scheduled visits, and Error validation findings. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/proposals` | KernelListProposals | A study's proposals, newest first, optionally only those with one status (Open, Approved, Rejected, Withdrawn, Expired). |
| `POST` | `/api/v1/kernel/studies/{studyRef}/protocol-imports` | KernelImportProtocolDraft | Synchronously imports ODM v1.3.2 XML, USDM v4 JSON, or bundled eCRF templates into a protocol draft. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/protocol-versions` | KernelListProtocolVersions | A study's protocol versions, newest first, without their content. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/retention` | KernelGetStudyRetention | Retrieves retained study withdrawal and protocol version history for authorized records custodians under retention policy (protocol.withdraw, CORE-FEAT-706). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/rule-packs` | KernelListStudyRulePacks | Lists rule-pack library items in the tenant and indicates which versions are pinned on the study. |
| `POST` | `/api/v1/kernel/studies/{studyRef}/rule-packs/{itemRef}/preview` | KernelPreviewStudyRulePack | Evaluates a draft or approved rule pack in memory over the study's current collection records without mutating state. |
| `POST` | `/api/v1/kernel/studies/{studyRef}/simulation-reports` | KernelSaveSimulationReport | Registers an unmasked SimulationResult as an immutable SimulationReport artifact version for Part 11 review attestation (K-SIM-5). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/sites` | KernelListStudySites | Lists visible investigational sites linked to a study together with their activation status and currently effective protocol versions. |
| `POST` | `/api/v1/kernel/studies/{studyRef}/sites` | KernelLinkSiteToStudy | Links an investigational site (registering it inline when site details are supplied) to a study in the caller's tenant (site.register, study_site.link). |
| `PUT` | `/api/v1/kernel/studies/{studyRef}/standards` | KernelDeclareStudyRulePacks | Declares or updates the approved rule-pack library items pinned on a study (study.declare_standards). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/validation/findings` | KernelListStudyValidationFindings | Lists derived validation findings for a study, optionally filtered by stage, repeatable status, severity, rule pack or dataset. |
| `POST` | `/api/v1/kernel/studies/{studyRef}/withdraw` | KernelWithdrawStudy | Records a 21 CFR Part 11 Withdrawn attestation bound to the study state and retires an active study under legal-hold retention (protocol.withdraw, CORE-FEAT-706). |
| `POST` | `/api/v1/kernel/study-sites/{studySiteRef}/activate` | KernelActivateStudySite | Activates a kernel study site once at least one protocol version is effective there (study_site.activate, K-TIME-4). |
| `PUT` | `/api/v1/kernel/study-sites/{studySiteRef}/time-zone` | KernelSetStudySiteTimeZone | Sets or clears one study's IANA time zone at a site, overriding the site's own zone (study_site.set_time_zone, CORE-NFR-713). |
| `GET` | `/api/v1/kernel/validation/findings/{findingRef}` | KernelGetValidationFinding | Returns one derived validation finding and its structured provenance explanation. |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/accept` | KernelAcceptValidationFinding | Accepts an open or investigating validation finding with a Responsibility electronic signature (validation_finding.accept). |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/classify` | KernelClassifyValidationFinding | Classifies a detected validation finding (validation_finding.classify). |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/explain` | KernelExplainValidationFinding | Explains an open or investigating validation finding with an Approved electronic signature (validation_finding.explain). |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/investigate` | KernelInvestigateValidationFinding | Marks an open validation finding as under investigation (validation_finding.investigate). |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/reopen` | KernelReopenValidationFinding | Withdraws an investigation, acceptance or explanation on a validation finding (validation_finding.reopen). |
| `POST` | `/api/v1/kernel/validation/studies/validate` | KernelValidateStudy | Evaluates a candidate study/protocol definition against structural, reference-integrity, and schedule conformance rules without persisting any durable state (CORE-FEAT-712). |
| `GET` | `/api/v1/kernel/work-queues` | KernelReadWorkQueues | Reads the caller's capability-keyed work queues in the current tenant or within a scope. |
| `POST` | `/api/v1/kernel/work-queues` | KernelDefineWorkQueue | Defines the next version of a capability-keyed work queue in the caller's tenant (work_queue.define). |
| `GET` | `/healthz` | KernelHealthCheck | Clinical Kernel API health probe. |
