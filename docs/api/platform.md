# platform API

Generated from `docs/openapi/platform_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/allocate/allocations` | AllocateListBlindedAllocations |  |
| `GET` | `/api/v1/allocate/devices/deficiencies` | AllocateListDeviceDeficiencies |  |
| `POST` | `/api/v1/allocate/devices/deficiencies` | AllocateLogDeviceDeficiency |  |
| `GET` | `/api/v1/allocate/devices/deficiencies/{deficiency_id}` | AllocateGetDeviceDeficiency |  |
| `POST` | `/api/v1/allocate/devices/dispense` | AllocateDispenseDevice |  |
| `GET` | `/api/v1/allocate/devices/inventory` | AllocateListDeviceInventory |  |
| `POST` | `/api/v1/allocate/devices/inventory` | AllocateRegisterDeviceInventory |  |
| `GET` | `/api/v1/allocate/devices/investigation-summary` | AllocateGetDeviceInvestigationSummary |  |
| `POST` | `/api/v1/allocate/devices/parse-udi` | AllocateParseDeviceUdi |  |
| `GET` | `/api/v1/allocate/devices/quarantine` | AllocateListDeviceQuarantines |  |
| `POST` | `/api/v1/allocate/devices/quarantine` | AllocateInitiateDeviceQuarantine |  |
| `POST` | `/api/v1/allocate/devices/quarantine/release` | AllocateReleaseDeviceQuarantine |  |
| `GET` | `/api/v1/allocate/randomization/schemes` | AllocateListRandomizationSchemes |  |
| `POST` | `/api/v1/allocate/randomization/schemes` | AllocateDraftRandomizationScheme |  |
| `POST` | `/api/v1/allocate/randomization/schemes/{schemeId}/approve` | AllocateApproveRandomizationScheme |  |
| `POST` | `/api/v1/allocate/randomizations` | AllocateAssignParticipant |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/apheresis` | AllocateCgtApheresis |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/bedside-verify` | AllocateCgtBedsideVerify |  |
| `GET` | `/api/v1/allocate/rtsm/cgt/certificates/{studyId}` | AllocateCgtListCertificates |  |
| `GET` | `/api/v1/allocate/rtsm/cgt/chain-of-custody/{studyId}/{subjectId}` | AllocateCgtGetChainOfCustody |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/destruction-certificate` | AllocateCgtDestructionCertificate |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/infuse` | AllocateCgtInfuse |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/manufacturing-bind` | AllocateCgtManufacturingBind |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/milestone` | AllocateCgtMilestone |  |
| `GET` | `/api/v1/allocate/rtsm/cgt/reconciliations/{studyId}` | AllocateCgtListReconciliations |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/returns` | AllocateCgtReturns |  |
| `POST` | `/api/v1/allocate/rtsm/cgt/verify-barcode` | AllocateCgtVerifyBarcode |  |
| `GET` | `/api/v1/allocate/rtsm/kits/certificates/{certificateId}` | AllocateGetIpKitCertificate |  |
| `GET` | `/api/v1/allocate/rtsm/kits/inventory/{studyId}/{siteId}` | AllocateGetIpKitSiteInventory |  |
| `POST` | `/api/v1/allocate/rtsm/kits/reconcile-batch` | AllocateReconcileIpKitBatch |  |
| `POST` | `/api/v1/allocate/rtsm/kits/seed-inventory` | AllocateSeedIpKitInventory |  |
| `POST` | `/api/v1/allocate/rtsm/kits/validate-scan` | AllocateValidateIpKitScan |  |
| `POST` | `/api/v1/allocate/schemes` | AllocateRegisterScheme |  |
| `POST` | `/api/v1/allocate/subjects/{subjectId}/randomize` | AllocateRandomizeSubject |  |
| `GET` | `/api/v1/allocate/supply` | AllocateListSupplyKits |  |
| `POST` | `/api/v1/allocate/supply/dispense` | AllocateDispenseSupplyKit |  |
| `POST` | `/api/v1/allocate/supply/receive` | AllocateReceiveSupplyKit |  |
| `POST` | `/api/v1/allocate/supply/{kitId}/reconcile` | AllocateReconcileSupplyKit |  |
| `POST` | `/api/v1/allocate/unblinding/emergency` | AllocateEmergencyUnblinding |  |
| `GET` | `/api/v1/allocate/unblinding/evidence/{unblindingEventId}` | AllocateGetRestrictedUnblindingEvidence |  |
| `GET` | `/api/v1/assure/capas` | AssureListCapas |  |
| `POST` | `/api/v1/assure/capas` | AssureOpenCapa |  |
| `POST` | `/api/v1/assure/capas/{capaId}/close` | AssureCloseCapa |  |
| `GET` | `/api/v1/assure/ctq` | AssureListCtq |  |
| `POST` | `/api/v1/assure/ctq` | AssureRegisterCtq |  |
| `POST` | `/api/v1/assure/inspection-binder` | AssureAssembleInspectionBinder |  |
| `GET` | `/api/v1/assure/inspection-binders` | AssureListInspectionBinders |  |
| `GET` | `/api/v1/assure/inspection-binders/{binderId}` | AssureGetInspectionBinder |  |
| `GET` | `/api/v1/assure/inspection-binders/{binderId}/download` | AssureDownloadInspectionBinder |  |
| `GET` | `/api/v1/assure/inspection-binders/{binderId}/verify` | AssureVerifyInspectionBinder |  |
| `GET` | `/api/v1/assure/kri/evaluations` | AssureListKriSignalEvaluations |  |
| `POST` | `/api/v1/assure/kri/evaluations` | AssureEvaluateKriSignals |  |
| `GET` | `/api/v1/assure/kri/evaluations/{evaluationId}/reviews` | AssureListKriSignalReviews |  |
| `POST` | `/api/v1/assure/kri/evaluations/{evaluationId}/reviews` | AssureRecordKriSignalReview |  |
| `GET` | `/api/v1/assure/kri/mappings` | AssureListKriMeasureMappings |  |
| `POST` | `/api/v1/assure/kri/mappings` | AssureCreateKriMeasureMapping |  |
| `GET` | `/api/v1/assure/kri/policies` | AssureListKriPolicies |  |
| `POST` | `/api/v1/assure/kri/policies` | AssureCreateKriPolicy |  |
| `POST` | `/api/v1/assure/lock` | AssureLockStudy |  |
| `POST` | `/api/v1/assure/lock-readiness` | AssureEvaluateLockReadiness |  |
| `GET` | `/api/v1/assure/release-dispositions` | AssureListReleaseDispositions |  |
| `POST` | `/api/v1/assure/release-dispositions` | AssureRecordReleaseDisposition |  |
| `POST` | `/api/v1/atlas/delegation/grant` |  |  |
| `POST` | `/api/v1/atlas/delegation/revoke` |  |  |
| `GET` | `/api/v1/atlas/delegation/studies/{studyKey}/sites/{siteKey}` |  |  |
| `POST` | `/api/v1/atlas/documents` |  |  |
| `GET` | `/api/v1/atlas/documents/studies/{studyKey}` |  |  |
| `GET` | `/api/v1/atlas/documents/studies/{studyKey}/completeness` | AtlasGetDocumentCompleteness |  |
| `GET` | `/api/v1/atlas/documents/{documentId}` |  |  |
| `GET` | `/api/v1/atlas/documents/{documentId}/signature-evidence` | AtlasGetDocumentSignatureEvidence |  |
| `GET` | `/api/v1/atlas/monitoring/studies/{studyKey}/visits` |  |  |
| `POST` | `/api/v1/atlas/monitoring/visits` |  |  |
| `POST` | `/api/v1/atlas/monitoring/visits/{visitId}/report` |  |  |
| `POST` | `/api/v1/atlas/sites/{siteId}/activate` | AtlasActivateSite |  |
| `GET` | `/api/v1/atlas/sites/{siteId}/compliance-status` | AtlasGetSiteComplianceStatus |  |
| `POST` | `/api/v1/atlas/startup/greenlight` | AtlasEvaluateSiteGreenlight |  |
| `POST` | `/api/v1/atlas/startup/greenlight/certify` | AtlasCertifySiteGreenlight |  |
| `GET` | `/api/v1/atlas/startup/studies/{studyKey}/sites/{siteKey}/greenlight` |  |  |
| `POST` | `/api/v1/atlas/webhooks/etmf` | AtlasEtmfCompletenessWebhook |  |
| `POST` | `/api/v1/atlas/webhooks/etmf/batch` | AtlasEtmfCompletenessBatchWebhook |  |
| `POST` | `/api/v1/beacon/amendments/reconsent` | BeaconAmendmentReconsent |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/consent-disclosures/audit` | BeaconQueryConsentDisclosureAudit |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/consent-disclosures/evaluate` | BeaconEvaluateConsentDisclosure |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/epro/defeated` |  |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/epro/quarantined` |  |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/epro/submissions` |  |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/consent/liveness-fallback` |  |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/eligibility` |  |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/reconsent` |  |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/revoke-eligibility` |  |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/templates` |  |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/templates` |  |  |
| `GET` | `/api/v1/beacon/subjects` | BeaconListSubjects |  |
| `POST` | `/api/v1/beacon/subjects` | BeaconCreateSubject |  |
| `GET` | `/api/v1/beacon/subjects/counts` | BeaconGetSubjectCounts |  |
| `GET` | `/api/v1/beacon/subjects/{subjectId}` | BeaconGetSubjectDetail |  |
| `POST` | `/api/v1/beacon/subjects/{subjectId}/consent` | BeaconRecordConsentLegacy |  |
| `POST` | `/api/v1/beacon/subjects/{subjectId}/consents` | BeaconRecordConsent |  |
| `PUT` | `/api/v1/beacon/subjects/{subjectId}/demographics` | BeaconUpdateDemographics |  |
| `DELETE` | `/api/v1/beacon/subjects/{subjectId}/demographics` | BeaconDeleteDemographics |  |
| `POST` | `/api/v1/beacon/subjects/{subjectId}/demographics/reveal` | BeaconRevealDemographics |  |
| `PATCH` | `/api/v1/beacon/subjects/{subjectId}/site` | BeaconAssignSubjectSite |  |
| `PATCH` | `/api/v1/beacon/subjects/{subjectId}/state` | BeaconUpdateSubjectState |  |
| `GET` | `/api/v1/blueprint/amendments/impact` | BlueprintListAmendmentImpacts |  |
| `POST` | `/api/v1/blueprint/amendments/impact` | BlueprintAnalyzeAmendmentImpact |  |
| `GET` | `/api/v1/blueprint/compilations` | BlueprintListCompilations |  |
| `POST` | `/api/v1/blueprint/compilations` | BlueprintCompileProtocol |  |
| `GET` | `/api/v1/core/audit/integrity` | GetCoreAuditIntegrity | Verifies cryptographic integrity of the caller's durable PostgreSQL audit ledger and Kernel seals. |
| `GET` | `/api/v1/core/audit/verify` | VerifyCoreAuditChain | Verifies cryptographic integrity of the caller's durable PostgreSQL Merkle audit chain. |
| `GET` | `/api/v1/core/authority/check` | CheckCoreAuthority | Evaluates whether the caller holds the specified GxP capability. |
| `POST` | `/api/v1/core/enrollments/{enrollmentId}/status` | CoreChangeEnrollmentStatus | Transitions a Core enrollment lifecycle status with gap-free enrollment numbering on Enrolled. |
| `GET` | `/api/v1/core/modules` | ListPlatformModules | Lists active Cadence product modules registered in the platform host. |
| `GET` | `/api/v1/core/operations/incidents` | ListCoreOperationalIncidents | Returns authorized tenant-scoped historical operational incidents with privacy-safe correlation IDs. |
| `GET` | `/api/v1/core/operations/readiness` | GetCoreOperationalReadiness | Returns authorized per-operation-family readiness and active deployment identity. |
| `POST` | `/api/v1/core/operations/requalify` | RequalifyCoreOperationFamily | Triggers fresh readiness requalification for a degraded operation family. |
| `GET` | `/api/v1/core/telemetry/signals` | GetCoreTelemetrySignals | Returns authorized, tenant-scoped, post-sanitization operational telemetry correlation signals. |
| `GET` | `/api/v1/folio/coding/synonyms` | FolioGetActiveSynonyms |  |
| `POST` | `/api/v1/folio/coding/synonyms/import` | FolioImportSynonyms |  |
| `GET` | `/api/v1/folio/coding/synonyms/jobs` | FolioGetSynonymImportJobs |  |
| `POST` | `/api/v1/folio/coding/synonyms/validate` | FolioValidateSynonyms |  |
| `DELETE` | `/api/v1/folio/coding/synonyms/{id}` | FolioDeactivateSynonym |  |
| `GET` | `/api/v1/folio/esource` | FolioListESource |  |
| `POST` | `/api/v1/folio/esource` | FolioAttestESource |  |
| `GET` | `/api/v1/folio/subjects` | FolioListEnrollments |  |
| `POST` | `/api/v1/folio/subjects/screen` | FolioScreenSubject |  |
| `POST` | `/api/v1/folio/subjects/status` | FolioTransitionSubjectStatus |  |
| `POST` | `/api/v1/lens/central-labs/flags` | LensFlagLabObservation |  |
| `POST` | `/api/v1/lens/imaging/reviews` | LensRecordImagingReview |  |
| `GET` | `/api/v1/lens/labs/batch-status` | LensLabImportJobs |  |
| `GET` | `/api/v1/lens/labs/batch-status/{id}` | LensLabImportJob |  |
| `POST` | `/api/v1/lens/labs/convert-unit` | LensConvertLabUnit |  |
| `POST` | `/api/v1/lens/labs/import/commit` | LensLabImportCommit |  |
| `POST` | `/api/v1/lens/labs/import/dry-run` | LensLabImportPreview |  |
| `GET` | `/api/v1/lens/labs/loinc-catalog` | LensLoincCatalog |  |
| `POST` | `/api/v1/lens/labs/toxicity/evaluate` | LensEvaluateLabToxicity |  |
| `GET` | `/api/v1/lens/labs/toxicity/review-queue` | LensListStagedAeReviewQueue |  |
| `POST` | `/api/v1/lens/labs/toxicity/review/{review_id}/action` | LensActionStagedAeReview |  |
| `GET` | `/api/v1/lens/reference-ranges` | LensListReferenceRanges |  |
| `POST` | `/api/v1/lens/reference-ranges` | LensCreateReferenceRange |  |
| `GET` | `/api/v1/lens/reference-ranges/{id}` | LensGetReferenceRange |  |
| `PUT` | `/api/v1/lens/reference-ranges/{id}` | LensReviseReferenceRange |  |
| `DELETE` | `/api/v1/lens/reference-ranges/{id}` | LensDeleteReferenceRange |  |
| `POST` | `/api/v1/lens/reference-ranges/{id}/deactivate` | LensDeactivateReferenceRange |  |
| `POST` | `/api/v1/lens/telemetry` | LensRecordTelemetry |  |
| `GET` | `/api/v1/platform/status` | PlatformStatus | Returns the Cadence Platform Host operational status. |
| `GET` | `/api/v1/vigil/cec/dossiers/{id}` | VigilGetCecDossierDirect |  |
| `POST` | `/api/v1/vigil/cec/dossiers/{id}/chair-adjudicate` | VigilChairAdjudicateDossierDirect |  |
| `POST` | `/api/v1/vigil/icsr/render` | VigilRenderIcsrReport |  |
| `POST` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec/dossiers` | VigilRegisterCecDossier |  |
| `GET` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec/dossiers/{dossierId}` | VigilGetCecDossier |  |
| `POST` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec/dossiers/{dossierId}/chair-adjudicate` | VigilChairAdjudicateDossier |  |
| `POST` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/safety-cases` | VigilRegisterSafetyCase |  |
| `GET` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/safety-cases/{caseId}` | VigilGetSafetyCase |  |
| `POST` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/safety-cases/{caseId}/reconciliation` | VigilReconcileSae |  |
| `GET` | `/healthz` | PlatformHealthCheck | Cadence Platform modular monolith health probe. |
