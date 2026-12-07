---
search: false
---

# GxP Installation & Operational Qualification (IQ/OQ/PQ) Execution Report

*Regulatory Protocol:* FDA 21 CFR Part 11, EU Annex 11, GAMP 5 Category 4/5, IEC 62304 Class B

<!-- evidence-context:start -->
- **Tested revision:** `fd4861f516bd36812ace50e844a7e232b67293e8` (clean working tree)
- **Generated (UTC):** 2026-12-07 14:49:39
- **Database:** kernel fixture: PostgreSQL 18.6 from CADENCE_TEST_POSTGRES, extensions btree_gist 1.8, plpgsql 1.0, migrations through `20261130234953_IndexOutboxMessagesForActivityProjection`, tests connected as the application role (NOSUPERUSER NOBYPASSRLS); kernel fixture: PostgreSQL 18.6 from CADENCE_TEST_POSTGRES, extensions btree_gist 1.8, plpgsql 1.0, migrations through `20261130234953_IndexOutboxMessagesForActivityProjection`, tests connected as the application role (NOSUPERUSER NOBYPASSRLS)
- **Runner:** `pnpm cadence gxp snapshot` on macOS 27.2.1, .NET 10.0.15
<!-- evidence-context:end -->

## 1. Executive Summary & Verification Declaration

This report documents the Installation Qualification (IQ) and Operational Qualification (OQ) for the Cadence Clinical platform.

### Validation Result Summary

Counts cover the requirement-tagged test methods in section 3. Whole-suite totals are in the TRX files under
`TestResults/gxp/`, so this report only changes when a tagged test or its result changes.

- **Requirement-Tagged Test Methods:** 537
- **Passed:** 537 🟢
- **Failed/Errors:** 0 🔴
- **Skipped:** 0 ⚪
- **Not Executed:** 0
- **Pass Rate (of executed):** 100.00%

## 2. Installation Qualification (IQ)

The Installation Qualification records the environment the tests ran in: the tested revision, the database and the
runner are in the evidence block at the top of this report.

## 3. Operational Qualification (OQ)

Test methods that declare at least one requirement. Theory cases are merged per method. Durations are left
out so the report only changes when results change; they are in the TRX files under `TestResults/gxp/`.

| Test Case Name | Class | Target Req | Status |
| :--- | :--- | :--- | :--- |
| `AuditTrailEntitiesMustNotBeDependentOfCascadeDelete` | `Cadence.ArchitectureTests.ArchitectureSentinelTests` | PRD-SYS-001 | 🟢 PASSED |
| `StandaloneDomainTablesMustEnforceConcurrencyTokensAndContestableHistory` | `Cadence.ArchitectureTests.ArchitectureSentinelTests` | PRD-SYS-001 | 🟢 PASSED |
| `ConsentToExport_EnrollCaptureQuerySdvLock_OneParticipantAndEveryWriteAuditedAsItsCaller` | `Cadence.E2ETests.Journeys.CrossModuleJourneyTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaeToSafety_CapturedAndCorrectedInEdc_PublishedUnderTheSameParticipantAndAuditedAsItsCaller` | `Cadence.E2ETests.Journeys.CrossModuleJourneyTests` | PRD-SYS-001 | 🟢 PASSED |
| `Withdrawal_NewCaptureRefusedAndDataCapturedBeforeStaysReadable_OneParticipantAndEveryWriteAuditedAsItsCaller` | `Cadence.E2ETests.Journeys.CrossModuleJourneyTests` | PRD-SYS-001 | 🟢 PASSED |
| `AllStandaloneDbContexts_WriteVerifiableAuditChains_FlushStatefulOutbox_AndEnforceKa001Immutability` | `Cadence.IntegrationTests.Database.ServiceSchemaPostgresTests` | PRD-SYS-001, PRD-SYS-003 | 🟢 PASSED |
| `AllStandaloneSchemas_InstallTemporalAndInsertOnlyTriggers` | `Cadence.IntegrationTests.Database.ServiceSchemaPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `Econsent_TokenUsedOnOneInstance_IsRefusedByAFreshInstance` | `Cadence.IntegrationTests.Database.SignatureTokenSingleUsePostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `Execution_TokenUsedOnOneInstance_IsRefusedByAFreshInstance` | `Cadence.IntegrationTests.Database.SignatureTokenSingleUsePostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `Knowledge_TokenUsedOnOneInstance_IsRefusedByAFreshInstance` | `Cadence.IntegrationTests.Database.SignatureTokenSingleUsePostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `Tickets_TokenUsedOnOneInstance_IsRefusedByAFreshInstance` | `Cadence.IntegrationTests.Database.SignatureTokenSingleUsePostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `StaleShadowVersionTokenMapsDbUpdateConcurrencyExceptionToHttp409WithoutOverwritingCommittedFields` | `Cadence.IntegrationTests.Database.StandaloneConcurrencyAndWalletLocksPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `StaleStandaloneUpdateMapsDbUpdateConcurrencyExceptionToHttp409WithoutCompoundingVersion` | `Cadence.IntegrationTests.Database.StandaloneConcurrencyAndWalletLocksPostgresTests` | PRD-TCK-001 | 🟢 PASSED |
| `WalletRowLocksSerializeConcurrentPayoutsAndDeduplicateDiaryStipendRaces` | `Cadence.IntegrationTests.Database.StandaloneConcurrencyAndWalletLocksPostgresTests` | PRD-PAY-003 | 🟢 PASSED |
| `ConcurrentCtmsSiteCreations_SerializeUnderPgAdvisoryXactLock_AndUnmodifiedOutOfScopeGateFailsClosed` | `Cadence.IntegrationTests.Database.StandaloneScopingRowCapsPostgresTests` | PRD-SYS-001, PRD-SYS-192 | 🟢 PASSED |
| `ConcurrentSitelessSubjectEnrollments_SerializeUnderPgAdvisoryXactLock_AndEnforcePerTenantParticipantCap` | `Cadence.IntegrationTests.Database.StandaloneScopingRowCapsPostgresTests` | PRD-SYS-001, PRD-SYS-192 | 🟢 PASSED |
| `AllFifteenStandaloneSchemas_ForceRowLevelSecurity_AndEnforceTenantIsolationAsCadenceApp` | `Cadence.IntegrationTests.Database.StandaloneTenantIsolationPostgresTests` | PRD-CRF-013, PRD-SYS-192 | 🟢 PASSED |
| `BitemporalAndInsertOnlyGuards_EnforceKt001_Ka001_Exclusion_And_AsOf_UnderAppRole` | `Cadence.IntegrationTests.Database.StandaloneTenantIsolationPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `ConnectionInterceptor_ResolvesTenantViaKernelFunction_BindsOnOpen_ResetsOnClose_AndBlocksWildcardCrossTenantReads` | `Cadence.IntegrationTests.Database.StandaloneTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `CtmsMilestoneAndSignedGreenlightCertify_AndPaymentsFortySiteBatchCompile_ReuseSingleLeaseAndPreserveAuditHashes` | `Cadence.IntegrationTests.Database.StandaloneTenantIsolationPostgresTests` | PRD-SYS-001, SRS-SYS-005 | 🟢 PASSED |
| `EtmfAndFileshareWorkers_WithTwoHundredActiveTenants_IssueZeroPerTenantSelectsWhenIdle_AndProcessOnlyQueuedTenantsUnderForcedRls` | `Cadence.IntegrationTests.Database.StandaloneTenantIsolationPostgresTests` | PRD-CRF-013, PRD-SYS-001 | 🟢 PASSED |
| `KnowledgeContextualHelp_ExecutesAtMostOneTenantLookupOnColdCache_ZeroOnWarmCache_AndOneDbContextLease` | `Cadence.IntegrationTests.Database.StandaloneTenantIsolationPostgresTests` | PRD-KNB-001 | 🟢 PASSED |
| `TenantCodeResolverCache_MidScopeRebinding_AndPoolResetOnError_EnforceFiveSecondTtlWithoutCachingNullOrLeakingState` | `Cadence.IntegrationTests.Database.StandaloneTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `ChainWrittenToPostgres_VerifiesWhenReadBack` | `Cadence.IntegrationTests.Execution.AuditChainPostgresRoundTripTests` | PRD-SYS-003 | 🟢 PASSED |
| `MultiEntitySaveToPostgres_ExecutesSingleIndexedTipPrefetchAndVerifiesAllChains` | `Cadence.IntegrationTests.Execution.AuditChainPostgresRoundTripTests` | PRD-SYS-003 | 🟢 PASSED |
| `EtmfComplianceUpdate_StoresTheTypedReasonInTheAuditEntry` | `Cadence.IntegrationTests.Execution.ChangeReasonEncodingTests` | PRD-SYS-001 | 🟢 PASSED |
| `SubjectStateChange_StoresTheTypedReasonInTheAuditEntry` | `Cadence.IntegrationTests.Execution.ChangeReasonEncodingTests` | PRD-SYS-001 | 🟢 PASSED |
| `SiteComplianceWrites_AreEachAuditedAgainstTheCaller` | `Cadence.IntegrationTests.Execution.ExecutionAuditAttributionTests` | PRD-SYS-001 | 🟢 PASSED |
| `SubjectWrites_AreEachAuditedAgainstTheCaller` | `Cadence.IntegrationTests.Execution.ExecutionAuditAttributionTests` | PRD-SYS-001 | 🟢 PASSED |
| `ExecutionDbSeederSeedsApprovedSchemeAndEncryptedSiteKitsStrictlyInDemoTenantEnablingImmediateCoordinatorRandomization` | `Cadence.IntegrationTests.Execution.ExecutionTenantIsolationPostgresTests` | PRD-SUB-003, PRD-SYS-192 | 🟢 PASSED |
| `FreshTrialTenantSeesZeroDemoCadence101SubjectsEnforcesCoordinatorAndSponsorDmAuthorityAndIsolatesSubjectsConsentsAndCompliance` | `Cadence.IntegrationTests.Execution.ExecutionTenantIsolationPostgresTests` | PRD-SUB-001, PRD-SYS-192 | 🟢 PASSED |
| `ConcurrentRandomisations_EachTakeTheirOwnSlot_AndTheBlockStaysBalanced` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | PRD-SUB-003 | 🟢 PASSED |
| `Minimisation_RandomisesEveryStratum_WithoutAList` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | PRD-SUB-004 | 🟢 PASSED |
| `PermutedBlock_RandomisesWithAKitOfTheArm_AndStoresTheArmOnlyAsCiphertext` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | PRD-SUB-003 | 🟢 PASSED |
| `Randomisation_AtANonGreenlitSite_IsRefusedWith403_AndAnAuditEntryNamingTheCaller` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | PRD-SSU-003 | 🟢 PASSED |
| `Randomisation_WithoutACurrentConsent_IsRefusedWith403_AndAudited` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | PRD-SUB-001 | 🟢 PASSED |
| `SchemeApproval_ReusingConsumedSigToken_Returns401ReauthenticationRequired` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `SchemeApproval_WithoutSigToken_Returns401ReauthenticationRequired` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `SubjectRandomization_ReusingConsumedSigToken_Returns401ReauthenticationRequired` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `SubjectRandomization_WithoutSigToken_Returns401ReauthenticationRequired` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `TheDatabase_RefusesToRewriteAnAllocationOrAConsumedSlot` | `Cadence.IntegrationTests.Execution.RandomizationPostgresTests` | PRD-SUB-003 | 🟢 PASSED |
| `StandaloneEtmfAndExecutionBatchCompletenessWebhookUsesSingleTenantConnectionSkipsUnchangedSitesAndEnforcesBatchKernelLocks` | `Cadence.IntegrationTests.Execution.StandaloneExecutionKernelLockGuardPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `StandaloneExecutionEnforcesLiveKernelLocksOverSignedHttpAndRestoresWritesAfterRelease` | `Cadence.IntegrationTests.Execution.StandaloneExecutionKernelLockGuardPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `EdgeCaseScenario_MatchesGoldenMaster` | `Cadence.IntegrationTests.Execution.SubjectGoldenMasterTests` | PRD-SUB-001 | 🟢 PASSED |
| `ErrorScenario_MatchesExpectedStatusAndDetail` | `Cadence.IntegrationTests.Execution.SubjectGoldenMasterTests` | PRD-SUB-001 | 🟢 PASSED |
| `NominalScenario_MatchesGoldenMaster` | `Cadence.IntegrationTests.Execution.SubjectGoldenMasterTests` | PRD-SUB-001 | 🟢 PASSED |
| `StateChange_AlongAForbiddenPath_Returns422_AndLeavesTheStateUnchanged` | `Cadence.IntegrationTests.Execution.SubjectRouteAuthorityTests` | PRD-SUB-001 | 🟢 PASSED |
| `UnblindedStatistician_ListsCountsAndInspectsAllocatedSubjects_WhileDeniedCgtCustodyReads_AndTrialCoordinatorReadsCgt` | `Cadence.IntegrationTests.Execution.SubjectRouteAuthorityTests` | PRD-SUB-003 | 🟢 PASSED |
| `HostQueryEndToEndEscalationAutoAnswerSeparationOfDutiesAsOfLineageAndActivity` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionFormQueryHostPostgresTests` | PRD-QRY-001, PRD-QRY-002 | 🟢 PASSED |
| `HostQueryReassignRoleFlipAndAssigneeFilterEnforceAuditTemporalHistoryAndBlindedSafety` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionFormQueryHostPostgresTests` | PRD-QRY-001, PRD-QRY-002 | 🟢 PASSED |
| `HostQueryScheduledSweepDigestBlindingScopeVisibilityAlertsAndSubscriptionGate` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionFormQueryHostPostgresTests` | PRD-QRY-002 | 🟢 PASSED |
| `FormQueryTargetsARevisionForwardsRealActorAndChangeReasonAndMirrorsOnce` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionFormQueryPostgresTests` | PRD-QRY-001, PRD-QRY-002 | 🟢 PASSED |
| `HostSignatureAllowsSigningUnderFrozenLockAndRefusesUnderCoveringLockedLock` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionFormSignatureHostPostgresTests` | PRD-EDC-003 | 🟢 PASSED |
| `HostSignatureBindsTheRevisionsIsSupersededByACorrectionAndIsSignedAgain` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionFormSignatureHostPostgresTests` | PRD-EDC-003 | 🟢 PASSED |
| `HostSignatureImmediateResponseMasksBlindedValuesHashesAndReasonsWhilePreservingNonBlindedValues` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionFormSignatureHostPostgresTests` | PRD-EDC-003 | 🟢 PASSED |
| `HostSignatureRefusesEveryUnusableStepUpTokenAndCallersWithoutTheGrant` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionFormSignatureHostPostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `ObservationCorrectedAlertsMonitorOnlyWhenVerifiedIsIdempotentFiltersByStudyAndEnrollmentAndClearsOnReVerification` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionSdvAlertPostgresTests` | PRD-QRY-006 | 🟢 PASSED |
| `StudyCodeFilterStudyAttentionSdvAlertsEpisodeCollapsingLatestAttributionAndBlindingMasks` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionSdvAlertPostgresTests` | PRD-QRY-006 | 🟢 PASSED |
| `ThreeHundredReVerifiedHistoricalEditsPreFiltersInSqlZeroFindForReaderZeroProtocolReadsZeroAuditQueries` | `Cadence.IntegrationTests.Folio.Ecrf.ExecutionSdvAlertPostgresTests` | PRD-QRY-006 | 🟢 PASSED |
| `AgentRunIsRecordedThroughTheKernelPipelineWithVerifiableHashAndAudit` | `Cadence.IntegrationTests.Intelligence.IntelligenceModulePostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `BudgetWhenSpentRefusesTheNextRun` | `Cadence.IntegrationTests.Intelligence.IntelligenceModulePostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `ChangedConfigurationIsRefusedAtQualificationAndRunStart` | `Cadence.IntegrationTests.Intelligence.IntelligenceModulePostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `CompleteAgentRunBySomeoneElseIsRefused` | `Cadence.IntegrationTests.Intelligence.IntelligenceModulePostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `EvaluationRunIsStoredOnlyWhenItIsEvidenceForItsConfiguration` | `Cadence.IntegrationTests.Intelligence.IntelligenceModulePostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `KillSwitchRefusesRunsInTheRuntimeAndInTheStartCommand` | `Cadence.IntegrationTests.Intelligence.IntelligenceModulePostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `QualificationNeedsTheQualifiersSignatureAcceptedEvidenceAndACompleteConfiguration` | `Cadence.IntegrationTests.Intelligence.IntelligenceModulePostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `SuspendedConfigurationIsRefusedUntilQualifiedAgain` | `Cadence.IntegrationTests.Intelligence.IntelligenceModulePostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `UnqualifiedConfigurationIsRefusedByTheRuntimeAndTheStartCommand` | `Cadence.IntegrationTests.Intelligence.IntelligenceModulePostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `Accept_CommitsTheValueAndTheProvenanceViewShowsSourceAndAudit` | `Cadence.IntegrationTests.Interop.EsourceReconciliationPostgresTests` | PRD-ESR-002, PRD-ESR-003 | 🟢 PASSED |
| `BatchAccept_CommitsEveryCandidateWithSignatureAndProvenanceAudit` | `Cadence.IntegrationTests.Interop.EsourceReconciliationPostgresTests` | PRD-ESR-002, PRD-ESR-003 | 🟢 PASSED |
| `BatchAccept_WithAnUnknownCandidate_ChangesNothing` | `Cadence.IntegrationTests.Interop.EsourceReconciliationPostgresTests` | PRD-ESR-002 | 🟢 PASSED |
| `BatchReject_RejectsEveryCandidateWithRationale` | `Cadence.IntegrationTests.Interop.EsourceReconciliationPostgresTests` | PRD-ESR-002 | 🟢 PASSED |
| `RaiseQuery_OpensAQueryAndHoldsTheCandidate` | `Cadence.IntegrationTests.Interop.EsourceReconciliationPostgresTests` | PRD-ESR-002 | 🟢 PASSED |
| `Reject_NeedsARationaleAndKeepsTheSourcePayload` | `Cadence.IntegrationTests.Interop.EsourceReconciliationPostgresTests` | PRD-ESR-002, PRD-ESR-003 | 🟢 PASSED |
| `ACallerWithNoStudyAssignment_ReachesNoStudy` | `Cadence.IntegrationTests.Interop.SceStudyScopeTests` | PRD-CDR-006 | 🟢 PASSED |
| `ADataManagerOnStudyA_CannotListMintOrRevokeStudyBLockTokens` | `Cadence.IntegrationTests.Interop.SceStudyScopeTests` | PRD-CDR-006 | 🟢 PASSED |
| `AStatisticianOnStudyA_CannotListOpenVerifyOrReadArtifactsOfStudyBRuns` | `Cadence.IntegrationTests.Interop.SceStudyScopeTests` | PRD-CDR-006 | 🟢 PASSED |
| `AStatisticianOnStudyA_CannotListReadCreateOrExecuteStudyBPrograms` | `Cadence.IntegrationTests.Interop.SceStudyScopeTests` | PRD-CDR-006 | 🟢 PASSED |
| `Execute_ByTheRecipient_RunsUnblindedAndOnlyUnblindedReadersSeeIt` | `Cadence.IntegrationTests.Interop.SceUnblindingAuthorizationTests` | PRD-CDR-006 | 🟢 PASSED |
| `Execute_WithATokenIssuedToSomeoneElse_Returns403` | `Cadence.IntegrationTests.Interop.SceUnblindingAuthorizationTests` | PRD-CDR-006 | 🟢 PASSED |
| `Execute_WithATokenSignedWithTheOldLiteralKey_Returns403` | `Cadence.IntegrationTests.Interop.SceUnblindingAuthorizationTests` | PRD-CDR-006 | 🟢 PASSED |
| `IssueLockToken_ByACallerWithNoRole_Returns403AndMintsNothing` | `Cadence.IntegrationTests.Interop.SceUnblindingAuthorizationTests` | PRD-CDR-006 | 🟢 PASSED |
| `IssueLockToken_ByACoordinator_Returns403AndMintsNothing` | `Cadence.IntegrationTests.Interop.SceUnblindingAuthorizationTests` | PRD-CDR-006 | 🟢 PASSED |
| `IssueLockToken_IgnoresRolesInTheBody` | `Cadence.IntegrationTests.Interop.SceUnblindingAuthorizationTests` | PRD-CDR-006 | 🟢 PASSED |
| `IssueLockToken_WithoutOrWithTamperedLockCertificate_Returns403AndMintsNothing` | `Cadence.IntegrationTests.Interop.SceUnblindingAuthorizationTests` | PRD-CDR-006 | 🟢 PASSED |
| `KernelScopeLockRelease_RevokesStudyLockAndInvalidatesIssuedSceTokens` | `Cadence.IntegrationTests.Interop.SceUnblindingAuthorizationTests` | PRD-CDR-006 | 🟢 PASSED |
| `CdiscCtPackageLoadsAsOnePinnedVersionWithAuditedDigest` | `Cadence.IntegrationTests.Kernel.ConceptRegistryPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `IndicatorSet_ReleasedAndPinned_ComputesValuesAndFlagsABreachedLimit` | `Cadence.IntegrationTests.Kernel.IndicatorSetPostgresTests` | PRD-CTMS-007 | 🟢 PASSED |
| `StudyPulse_ReadsLiveKernelPopulationsAndCountsOnlyWhatTheReaderMaySee` | `Cadence.IntegrationTests.Kernel.IndicatorSetPostgresTests` | PRD-CTMS-007 | 🟢 PASSED |
| `ReadNeverReturnsAnotherTenantsActivity` | `Cadence.IntegrationTests.Kernel.KernelActivityPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `HostNodeReadsResolveAll38NodeKindsEnforceMaskingAndCollectionFindingPathsAndFallBackWhenParentMissing` | `Cadence.IntegrationTests.Kernel.KernelApiHostPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `VerifyObservationRefusesOpenQueryAndDuplicateVerificationAndSerializesConcurrentVerifications` | `Cadence.IntegrationTests.Kernel.KernelAssertionPostgresTests` | PRD-QRY-005 | 🟢 PASSED |
| `Scenario3ActOutsideDelegationDeniedAuditedRetroactiveDoaDoesNotValidate` | `Cadence.IntegrationTests.Kernel.KernelAuthorityPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `CaptureAfterWithdrawalIsRefusedWithAnAuditedRefusalAndWritesNothingElse` | `Cadence.IntegrationTests.Kernel.KernelCaptureAfterWithdrawalPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `BatchProjectionsHeadersRevisionsAndQueryTargetsSkipProtocolParsesAndEnforceRls` | `Cadence.IntegrationTests.Kernel.KernelCollectionPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `FormLockCoversItsValuesOutsideAPageSave` | `Cadence.IntegrationTests.Kernel.KernelCollectionPostgresTests` | PRD-CRF-012 | 🟢 PASSED |
| `LockAndSaveRaceNoValueCommitsAfterTheLock` | `Cadence.IntegrationTests.Kernel.KernelCollectionPostgresTests` | PRD-CRF-012 | 🟢 PASSED |
| `OpenResolvesTheGoverningVersionAndRefusesWhatItDoesNotGovern` | `Cadence.IntegrationTests.Kernel.KernelCollectionPostgresTests` | PRD-CRF-012 | 🟢 PASSED |
| `SaveFailingAtAnyCommitStageChangesNothing` | `Cadence.IntegrationTests.Kernel.KernelCollectionPostgresTests` | PRD-EVT-001 | 🟢 PASSED |
| `SaveRecordsAndCorrectsAPageAsOneActivity` | `Cadence.IntegrationTests.Kernel.KernelCollectionPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `StudySiteActivationNeedsAnEffectiveVersionOnApprovalEvidence` | `Cadence.IntegrationTests.Kernel.KernelEffectivityPostgresTests` | PRD-CTMS-005 | 🟢 PASSED |
| `ChangeStatusRefusesIllegalMovesAndTimes` | `Cadence.IntegrationTests.Kernel.KernelEnrollmentPostgresTests` | PRD-SUB-001 | 🟢 PASSED |
| `EnrollmentsDatabaseGuardsEnforceTheLifecycleForEveryDatabaseUser` | `Cadence.IntegrationTests.Kernel.KernelEnrollmentPostgresTests` | PRD-SUB-001 | 🟢 PASSED |
| `DenialIsExplainedAndAuditedWithItsConditions` | `Cadence.IntegrationTests.Kernel.KernelExplanationPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `ApplicationRoleCannotReadTheVaultTablesAndReachesThemOnlyThroughItsFunctions` | `Cadence.IntegrationTests.Kernel.KernelIdentityVaultPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `RecordAndRevealDisclosesOnlyAfterAnAuditedRevealAndNoKernelTableHoldsIdentifiers` | `Cadence.IntegrationTests.Kernel.KernelIdentityVaultPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `RevealWithoutTheLayersCapabilityIsDeniedAuditedAndDisclosesNothing` | `Cadence.IntegrationTests.Kernel.KernelIdentityVaultPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `VaultRecordsAreIsolatedByTenant` | `Cadence.IntegrationTests.Kernel.KernelIdentityVaultPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `CasebookOdmXmlCarriesStudyProtocolSignatureDefsAndVisitHierarchyAndRoundTripsThroughOdmDesignImporter` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `ExpiredWorkspacePreservesCloseoutLocksAndFormSignaturesWhileBlockingLibraryItemApprovalWithoutOrphanAttestation` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `HostExportsAndCasebookStreamValidPdf17CasebookAndSasRAndStudyArchiveZipsWithVerifiedManifests` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `HostLockAppliesAndReleasesFrozenAndLockedAcrossAllFiveScopesAndEnforces423` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `HostLockReadinessBlocksLockedWithExplanationAllowsFrozenWritesZeroOrphanAttestationsAndMasksNavigation` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `HostLockReadinessGatesUnopenedScheduledVisitsAndErrorFindingsWhileSkippingPostTerminationVisits` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `HostLockReadiness_QueriesHeadRows_PaginatesWithIdenticalMasks_AndReusesScopeNotReadySnapshot` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `HostLockRefusesEveryUnusableStepUpTokenMissingHeadersAndCallersWithoutTheGrant` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | SRS-SYS-005 | 🟢 PASSED |
| `HostLocksInForceAndScreenEndpointEnforceCoveringLocksWithoutOrphanParticipants` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `HostMilestoneGovernanceEnforcesObservationReviewsAncestorHierarchyAndMintsRevocableLockCertificates` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-CDR-006 | 🟢 PASSED |
| `StudyArchiveExecutesZeroPerEnrollmentCasebookReadsCapsSqlQueriesIndependentlyOfParticipantCountAndLeasesConnections` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-CDR-006 | 🟢 PASSED |
| `StudyArchiveMatchesStandaloneCasebookDigestsPdfOdmLocksAndAuditTrailAcrossMultiVersionProtocolsQueriesLocksFiltersAndBlinding` | `Cadence.IntegrationTests.Kernel.KernelLockAndExportHostPostgresTests` | PRD-CDR-006 | 🟢 PASSED |
| `NavigationNeverCrossesTenants` | `Cadence.IntegrationTests.Kernel.KernelNavigationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `HostCorrectionRecordsCorrectsAndAuditsTheReasonAndRefusesStaleMissingReasonAndLocked` | `Cadence.IntegrationTests.Kernel.KernelObservationHostPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `HostVerificationRefusesOpenQueryAndDuplicateVerificationAndReturnsAssertionAuditOrderedBySequence` | `Cadence.IntegrationTests.Kernel.KernelObservationHostPostgresTests` | PRD-QRY-005 | 🟢 PASSED |
| `CorrectionCommitsValueRevisionAuditEventAndOutboxAsOneActivity` | `Cadence.IntegrationTests.Kernel.KernelObservationPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `OutboxRelayPoisonConsumerQuarantinesOnlyAffectedStreamAndIsolatesQuarantineByTenantRls` | `Cadence.IntegrationTests.Kernel.KernelOutboxAndSealingPostgresTests` | PRD-CDR-006 | 🟢 PASSED |
| `AgentReadsAndProposesOnlyWithinTheRequestingPersonsScope` | `Cadence.IntegrationTests.Kernel.KernelProposalExecutionPostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `ProposalExecutionApproverExecutesLinksProposalApprovalActivityAndEvents` | `Cadence.IntegrationTests.Kernel.KernelProposalExecutionPostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `ProposalExecutionRefusesEveryUnlinkedExecution` | `Cadence.IntegrationTests.Kernel.KernelProposalExecutionPostgresTests` | PRD-SYS-051 | 🟢 PASSED |
| `ForkKeepsTheParentApprovedNumbersTheDraftAndStoresTheAmendment` | `Cadence.IntegrationTests.Kernel.KernelProtocolVersionPostgresTests` | PRD-CRF-012 | 🟢 PASSED |
| `ProtocolVersionsTriggerFreezesApprovedContentForEveryDatabaseUser` | `Cadence.IntegrationTests.Kernel.KernelProtocolVersionPostgresTests` | PRD-CRF-012 | 🟢 PASSED |
| `SearchNeverReturnsAnotherTenantsObjects` | `Cadence.IntegrationTests.Kernel.KernelSearchPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `SimulateCannotReachAnotherTenantsVersions` | `Cadence.IntegrationTests.Kernel.KernelSimulationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `StudySiteAndLinkAreRegisteredThroughThePipelineWithEventsAndAudit` | `Cadence.IntegrationTests.Kernel.KernelStudyRegistrationPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `ApplicationRoleIsNotOwnerAndCannotBypassRowLevelSecurity` | `Cadence.IntegrationTests.Kernel.KernelTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `CrossTenantForeignKeyAndForeignTenantRowAreRejectedByTheDatabase` | `Cadence.IntegrationTests.Kernel.KernelTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `CrossTenantReadReturnsNothing` | `Cadence.IntegrationTests.Kernel.KernelTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `EveryKernelTableHasTenantIdAndForcedRowLevelSecurity` | `Cadence.IntegrationTests.Kernel.KernelTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `LeasedContextWhenTenantResetFailsDisposesConnectionAndContextAcrossSyncAndAsyncPaths` | `Cadence.IntegrationTests.Kernel.KernelTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `NoTenantCannotConnectAndSeesNothing` | `Cadence.IntegrationTests.Kernel.KernelTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `PersonIsVisibleOnlyToTenantsWithAMembership` | `Cadence.IntegrationTests.Kernel.KernelTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `PipelineCommandCommitsUnderRowLevelSecurityVisibleToItsTenantOnly` | `Cadence.IntegrationTests.Kernel.KernelTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `TenantDirectoryListsIdsOnlyThroughTheDirectoryFunction` | `Cadence.IntegrationTests.Kernel.KernelTenantIsolationPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `BitemporalExportsAndCasebooksExcludePostKnownAtProtocolEditsAndEliminateBlindedSideChannels` | `Cadence.IntegrationTests.Kernel.KernelUnifiedVisibilityAndExportGatePostgresTests` | PRD-CDR-006, PRD-MDR-006 | 🟢 PASSED |
| `ExportCommandsEnforceCapabilityGatesAuditDeniedAndPermittedExportsAndRemainBaselineWhenSubscriptionExpires` | `Cadence.IntegrationTests.Kernel.KernelUnifiedVisibilityAndExportGatePostgresTests` | PRD-CDR-006, PRD-SYS-001, PRD-SYS-192 | 🟢 PASSED |
| `ObservationExecutionFormsPreviewsQueriesAndAutoQueriesEnforceEnrollmentUnblindEvenForTenantCaller` | `Cadence.IntegrationTests.Kernel.KernelUnifiedVisibilityAndExportGatePostgresTests` | PRD-MDR-006 | 🟢 PASSED |
| `ValidationFindingsRulePackPreviewAndMcpToolsEnforceSiteVisibilityAndBlinding` | `Cadence.IntegrationTests.Kernel.KernelUnifiedVisibilityAndExportGatePostgresTests` | PRD-CRF-013, PRD-MDR-006 | 🟢 PASSED |
| `WorkQueueCannotReachAnotherTenant` | `Cadence.IntegrationTests.Kernel.KernelWorkQueuePostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `TraceFromAnotherTenantSeesNoEdges` | `Cadence.IntegrationTests.Kernel.LineagePostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `ModuleCommandCommitsModuleRowWithKernelAuditProvenanceEventAndIdempotency` | `Cadence.IntegrationTests.Kernel.ModuleCommandPathPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `RulePackDraftedAndReleasedAtRuntimeLoadsAndEvaluates` | `Cadence.IntegrationTests.Kernel.RulePackPostgresTests` | PRD-CRF-004 | 🟢 PASSED |
| `RegisterAndApproveStandardVersionAreAuditedAndReadBackExactly` | `Cadence.IntegrationTests.Kernel.StandardsRegistryPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `TerminologyResolutionIsTenantScoped` | `Cadence.IntegrationTests.Kernel.StandardsRegistryPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `FindingsAreIsolatedByTenant` | `Cadence.IntegrationTests.Kernel.ValidationFindingPostgresTests` | PRD-CRF-013 | 🟢 PASSED |
| `RerunAfterMappingFixResolvesTheFindingInsteadOfDuplicatingIt` | `Cadence.IntegrationTests.Kernel.ValidationFindingPostgresTests` | PRD-CRF-004 | 🟢 PASSED |
| `ACallerOutsideTheStudy_SeesNoRows_AndGetsNotFoundOnItsIds` | `Cadence.IntegrationTests.Payments.PaymentsStudySiteScopeTests` | PRD-SYS-192 | 🟢 PASSED |
| `FinancialMutations_RecordAppendOnlyPaymentAuditLogs_AndRejectDatabaseTampering` | `Cadence.IntegrationTests.Payments.PaymentsStudySiteScopeTests` | PRD-PAY-006 | 🟢 PASSED |
| `CompileThenApprove_OnPostgres_AuditsTheVerifiedCallers` | `Cadence.IntegrationTests.Safety.DsurApprovalPostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `CompileUpdateApprove_StoresUtcInstantsAndTheVerifiedCallerOfEachWrite` | `Cadence.IntegrationTests.Safety.SafetyPersistencePostgresTests` | PRD-SYS-001 | 🟢 PASSED |
| `Compile_StoresUnroundedPatientYearsAndCountsOnlySeriousCases` | `Cadence.IntegrationTests.Safety.SafetyPersistencePostgresTests` | PRD-PVG-004 | 🟢 PASSED |
| `EconsentCaptureAndDesignerBatchValidate_StampVerifiedTenant_WithZeroDefaultOrRandomTenants` | `Cadence.IntegrationTests.Security.StandaloneServiceScopeAuthorizationTests` | PRD-CRF-013 | 🟢 PASSED |
| `EconsentCapture_EnforcesPublishedStudyScopedTemplateAndVerifiedSignerRoles` | `Cadence.IntegrationTests.Security.StandaloneServiceScopeAuthorizationTests` | PRD-CRF-013 | 🟢 PASSED |
| `GetCountryMatrixAsync_ReturnsOnlyAuthorizedSites_AndHidesUnauthorizedAndCrossTenantGreenlightTokens` | `Cadence.IntegrationTests.Security.StandaloneServiceScopeAuthorizationTests` | PRD-SYS-192 | 🟢 PASSED |
| `GetProvenanceAuditAsync_ReturnsOnlyTargetCandidateAuditLogs_WithoutCrossStudyPrefixOrCrossTenantLeakage` | `Cadence.IntegrationTests.Security.StandaloneServiceScopeAuthorizationTests` | PRD-SYS-192 | 🟢 PASSED |
| `IngestFhirBundleAsync_BlocksCrossSiteSubjectProbeAndConflictingSite_WhilePreservingSameSiteDeduplication` | `Cadence.IntegrationTests.Security.StandaloneServiceScopeAuthorizationTests` | PRD-SYS-192 | 🟢 PASSED |
| `SiteScopedRoles_WithUnassignedOrCrossSiteScope_ReceiveForbidden_AcrossStandaloneServices` | `Cadence.IntegrationTests.Security.StandaloneServiceScopeAuthorizationTests` | PRD-SYS-192 | 🟢 PASSED |
| `UnassignedStudyAndMissingTenantCallers_ReceiveForbidden_AcrossAllSevenStandaloneClinicalServices` | `Cadence.IntegrationTests.Security.StandaloneServiceScopeAuthorizationTests` | PRD-CRF-013, PRD-SYS-192 | 🟢 PASSED |
| `KnowledgeContextualHelp_SeedsAndResolvesPublishedSopsInPostgres` | `Cadence.IntegrationTests.Tickets.TicketPersistenceAndAuditPostgresTests` | PRD-KNB-001, PRD-KNB-002 | 🟢 PASSED |
| `TicketsPersistedToPostgres_SurviveFreshDbContextReloadWithValidMerkleAuditChain` | `Cadence.IntegrationTests.Tickets.TicketPersistenceAndAuditPostgresTests` | PRD-SYS-001, PRD-SYS-003, PRD-TCK-001, PRD-TCK-002 | 🟢 PASSED |
| `CtmsDbContext_GivenEntityMutations_GeneratesMerkleChainedAuditLogEntries` | `Cadence.UnitTests.Audit.GxPAuditTrailGenerationTests` | PRD-SYS-001 | 🟢 PASSED |
| `EtmfDbContext_GivenDocumentMutations_GeneratesMerkleChainedAuditLogEntries` | `Cadence.UnitTests.Audit.GxPAuditTrailGenerationTests` | PRD-SYS-001 | 🟢 PASSED |
| `FileshareDbContext_GivenFileRecordMutations_GeneratesMerkleChainedAuditLogEntries` | `Cadence.UnitTests.Audit.GxPAuditTrailGenerationTests` | PRD-SYS-001 | 🟢 PASSED |
| `QualityDbContext_GivenDeviationMutations_GeneratesMerkleChainedAuditLogEntries` | `Cadence.UnitTests.Audit.GxPAuditTrailGenerationTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaveChanges_WithAnAuditedChangeAndNoActor_FailsWithoutWriting` | `Cadence.UnitTests.Audit.GxPAuditTrailGenerationTests` | PRD-SYS-001 | 🟢 PASSED |
| `DelegateTasks_WithEmptyJustification_Returns400BadRequest` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `DelegateTasks_WithNonExistentSite_Returns404NotFound` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `DelegateTasks_WithValidRequest_CreatesDelegationAndAuditLog` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `ExportSiteDoaPdf_GeneratesPkcs7SignedPdf_AndPassesVerification` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `ExportSiteDoaPdf_WithNonExistentSite_Returns404NotFound` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `GetSiteDoaLog_ReturnsDelegationsAndAuditHistory` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `GetSiteDoaLog_WithNonExistentSite_Returns404NotFound` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `PermissionMatrix_CtmsDoaSignOff_RestrictedToPiRolesAndSysadmin` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-192 | 🟢 PASSED |
| `RevokeDelegation_WhenAlreadyRevoked_Returns400BadRequest` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `RevokeDelegation_WithValidRecord_SetsInactiveAndAudits` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `RouteAuthorization_AdmittedAndForbiddenCallers` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `SignOffDelegation_ViaProgramWebFactory_ForbidsSubInvestigatorAndAdmitsPrincipalInvestigator` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-192 | 🟢 PASSED |
| `SignOffDelegation_WhenAlreadySignedOff_Returns400BadRequest` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `SignOffDelegation_WithNonExistentRecord_Returns404NotFound` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `SignOffDelegation_WithValidRecord_EndorsesSignOffAndAudits` | `Cadence.UnitTests.Ctms.DoaEndpointsTests` | PRD-SYS-001 | 🟢 PASSED |
| `CompleteVisit_WithFindings_UpdatesStatusAndPersistsFindingsAndAuditLog` | `Cadence.UnitTests.Ctms.MonitoringVisitEndpointsTests` | PRD-CTMS-001 | 🟢 PASSED |
| `ScheduleVisit_WithValidRequestAndHeaderReason_CreatesScheduledVisitAndAuditLog` | `Cadence.UnitTests.Ctms.MonitoringVisitEndpointsTests` | PRD-CTMS-001 | 🟢 PASSED |
| `SignOffVisit_OnCompletedVisit_StoresPart11SignatureAndAuditLog` | `Cadence.UnitTests.Ctms.MonitoringVisitEndpointsTests` | PRD-CTMS-001 | 🟢 PASSED |
| `SignOffVisit_PublishesClinicalVisitCompletedEvent` | `Cadence.UnitTests.Ctms.MonitoringVisitPublishEventTests` | PRD-CTMS-001 | 🟢 PASSED |
| `CompleteAndSignOff_TransitionsVisit_AndAtomicallyWritesOutbox` | `Cadence.UnitTests.Ctms.MonitoringVisitStateMachineTests` | PRD-CTMS-001 | 🟢 PASSED |
| `InvalidSignOffFromScheduled_IsRejected` | `Cadence.UnitTests.Ctms.MonitoringVisitStateMachineTests` | PRD-CTMS-001 | 🟢 PASSED |
| `TerminalStateSignedOff_CannotTransitionFurther` | `Cadence.UnitTests.Ctms.MonitoringVisitStateMachineTests` | PRD-CTMS-001 | 🟢 PASSED |
| `CreateMilestone_WithValidRequestAndHeaderReason_PersistsMilestoneAndAuditLog` | `Cadence.UnitTests.Ctms.SiteMilestoneEndpointsTests` | PRD-CTMS-001 | 🟢 PASSED |
| `UpdateMilestone_UpdatesStatusActualDateAndAuditLog` | `Cadence.UnitTests.Ctms.SiteMilestoneEndpointsTests` | PRD-CTMS-001 | 🟢 PASSED |
| `BatchCertify_AllowsOverriddenSites` | `Cadence.UnitTests.Ctms.StartupGreenlightEndpointsTests` | PRD-SSU-002 | 🟢 PASSED |
| `BatchCertify_CertifiesCompliantSites_WithIndividualTokensAndAuditLogs` | `Cadence.UnitTests.Ctms.StartupGreenlightEndpointsTests` | PRD-SSU-003 | 🟢 PASSED |
| `BatchCertify_Performance_CompletesUnder5SecondsFor50Sites` | `Cadence.UnitTests.Ctms.StartupGreenlightEndpointsTests` | PRD-SSU-001 | 🟢 PASSED |
| `BatchCertify_RejectsNonCompliantSites` | `Cadence.UnitTests.Ctms.StartupGreenlightEndpointsTests` | PRD-SSU-002 | 🟢 PASSED |
| `CertifySite_WithACompliantRecordedGate_IssuesATokenSignedByTheCaller` | `Cadence.UnitTests.Ctms.StartupGreenlightEndpointsTests` | PRD-SSU-003 | 🟢 PASSED |
| `GetCountryMatrix_ReturnsSixFacetReadinessForRecordedSites` | `Cadence.UnitTests.Ctms.StartupGreenlightEndpointsTests` | PRD-SSU-001 | 🟢 PASSED |
| `CompileEndpoint_FinalizesAndFilesToEtmf_AndDispatchesEmail` | `Cadence.UnitTests.Ctms.VisitLetterPdfPipelineTests` | PRD-CTMS-002 | 🟢 PASSED |
| `ConfirmationLetter_RendersHtmlTemplate_AndCompilesDraftPdf` | `Cadence.UnitTests.Ctms.VisitLetterPdfPipelineTests` | PRD-CTMS-002 | 🟢 PASSED |
| `FinalizedLetter_AppliesPart11Pkcs7Signature_AndPassesVerification` | `Cadence.UnitTests.Ctms.VisitLetterPdfPipelineTests` | PRD-CTMS-002 | 🟢 PASSED |
| `FollowUpLetter_WithFindings_RendersHtmlTable` | `Cadence.UnitTests.Ctms.VisitLetterPdfPipelineTests` | PRD-CTMS-002 | 🟢 PASSED |
| `ProcessCaptureConsentAsync_ReplayedLivenessTokenAcrossVersions_FailsClosed` | `Cadence.UnitTests.Econsent.EconsentEndpointsTests` | SRS-SYS-005 | 🟢 PASSED |
| `ProcessCaptureConsentAsync_UnkeyedMintingThrowsAndOversizedTtlTokenIsRejected` | `Cadence.UnitTests.Econsent.EconsentEndpointsTests` | SRS-SYS-005 | 🟢 PASSED |
| `ReplicatedScopeLocks_RejectConsentCaptureAndTemplatePublishWith423_WithoutSpendingBiometricLivenessToken` | `Cadence.UnitTests.Econsent.EconsentEndpointsTests` | PRD-CDR-006 | 🟢 PASSED |
| `SigTokenVerifier_ReusedTokenForEconsent_FailsClosedWithReauthenticationRequired` | `Cadence.UnitTests.Econsent.EconsentEndpointsTests` | SRS-SYS-005 | 🟢 PASSED |
| `SigTokenVerifier_TokenForDifferentActionUrl_FailsClosedWithReauthenticationRequired` | `Cadence.UnitTests.Econsent.EconsentEndpointsTests` | SRS-SYS-005 | 🟢 PASSED |
| `ActivateSiteAsync_BlockedPath_AuditEntryIsDurablyCommittedBeforeTheFailureIsObservedByTheCaller` | `Cadence.UnitTests.Execution.Compliance.SiteComplianceApplicationServiceTests` | PRD-SYS-001 | 🟢 PASSED |
| `ActivateSiteAsync_CalledTwiceOnCompliantSite_IsIdempotentAcrossReloadsAndWritesSingleAuditEntry` | `Cadence.UnitTests.Execution.Compliance.SiteComplianceApplicationServiceTests` | PRD-SYS-001 | 🟢 PASSED |
| `ActivateSiteAsync_GivenCompliantSite_SucceedsWritesSiteActivationAuditEntryAndDoesNotFlipIsComplete` | `Cadence.UnitTests.Execution.Compliance.SiteComplianceApplicationServiceTests` | PRD-SYS-001 | 🟢 PASSED |
| `ActivateSiteAsync_GivenIncompleteComplianceRow_FailsWithBlockedActivationAndWritesAuditEntry` | `Cadence.UnitTests.Execution.Compliance.SiteComplianceApplicationServiceTests` | PRD-SYS-001 | 🟢 PASSED |
| `ActivateSiteAsync_GivenNoComplianceRow_FailsWithBlockedActivationAndWritesAuditEntryFirst` | `Cadence.UnitTests.Execution.Compliance.SiteComplianceApplicationServiceTests` | PRD-SYS-001 | 🟢 PASSED |
| `ApplyEtmfWebhookAsync_GivenExistingRowForSameKey_IncrementsVersionAndAuditsTheCaller` | `Cadence.UnitTests.Execution.Compliance.SiteComplianceApplicationServiceTests` | PRD-SYS-001 | 🟢 PASSED |
| `ApplyEtmfWebhookAsync_GivenNoExistingRow_CreatesNewRowWithVersionOneAndAuditsTheCaller` | `Cadence.UnitTests.Execution.Compliance.SiteComplianceApplicationServiceTests` | PRD-SYS-001 | 🟢 PASSED |
| `ApplyEtmfWebhookBatchAsync_SkipsUnchangedExistingSites_PreservingVersionPeriodsAndAuditChain_WhileCommittingChangedAndNewSitesOnce` | `Cadence.UnitTests.Execution.Compliance.SiteComplianceApplicationServiceTests` | PRD-SYS-001 | 🟢 PASSED |
| `DispenseDeviceAsync_ExpiredDevice_ThrowsExpiredError` | `Cadence.UnitTests.Execution.Devices.DeviceApplicationServiceTests` | PRD-DEV-003 | 🟢 PASSED |
| `DispenseDeviceAsync_QuarantinedDevice_ThrowsQuarantinedError` | `Cadence.UnitTests.Execution.Devices.DeviceApplicationServiceTests` | PRD-DEV-003 | 🟢 PASSED |
| `DispenseDeviceAsync_ValidAvailableDevice_DispensesSuccessfully` | `Cadence.UnitTests.Execution.Devices.DeviceApplicationServiceTests` | PRD-DEV-003 | 🟢 PASSED |
| `GetInvestigationSummaryAsync_CalculatesMetricsCorrectly` | `Cadence.UnitTests.Execution.Devices.DeviceApplicationServiceTests` | PRD-DEV-002 | 🟢 PASSED |
| `LogDeficiencyAsync_TriggersQuarantineAndSafetyCaseAndOutboxEvents` | `Cadence.UnitTests.Execution.Devices.DeviceApplicationServiceTests` | PRD-DEV-002 | 🟢 PASSED |
| `RegisterInventoryAsync_BulkQuantity_RegistersSerializedDevices` | `Cadence.UnitTests.Execution.Devices.DeviceApplicationServiceTests` | PRD-DEV-001 | 🟢 PASSED |
| `RegisterInventoryAsync_WithRawBarcode_ParsesAndStoresAttributes` | `Cadence.UnitTests.Execution.Devices.DeviceApplicationServiceTests` | PRD-DEV-001 | 🟢 PASSED |
| `ReleaseQuarantineAsync_ReleasesDeviceAndQuarantineRecord` | `Cadence.UnitTests.Execution.Devices.DeviceApplicationServiceTests` | PRD-DEV-003 | 🟢 PASSED |
| `DispenseDevice_Returns200OK` | `Cadence.UnitTests.Execution.Devices.DeviceEndpointsTests` | PRD-DEV-003 | 🟢 PASSED |
| `GetInvestigationSummary_Returns200OK` | `Cadence.UnitTests.Execution.Devices.DeviceEndpointsTests` | PRD-DEV-003 | 🟢 PASSED |
| `LogDeficiency_Returns201Created` | `Cadence.UnitTests.Execution.Devices.DeviceEndpointsTests` | PRD-DEV-002 | 🟢 PASSED |
| `ParseUdi_Returns200WithParsedResult` | `Cadence.UnitTests.Execution.Devices.DeviceEndpointsTests` | PRD-DEV-001 | 🟢 PASSED |
| `RegisterInventory_Returns201Created` | `Cadence.UnitTests.Execution.Devices.DeviceEndpointsTests` | PRD-DEV-001 | 🟢 PASSED |
| `IsHibccMod43Valid_ValidAndInvalidCodes_EvaluatesCorrectly` | `Cadence.UnitTests.Execution.Devices.UdiParserTests` | PRD-DEV-001 | 🟢 PASSED |
| `Parse_Gs1128SequentialWithoutParentheses_ParsesFields` | `Cadence.UnitTests.Execution.Devices.UdiParserTests` | PRD-DEV-001 | 🟢 PASSED |
| `Parse_Gs1128WithParentheses_ReturnsParsedAttributes` | `Cadence.UnitTests.Execution.Devices.UdiParserTests` | PRD-DEV-001 | 🟢 PASSED |
| `Parse_Gs1DataMatrixPrefix_ReturnsDataMatrixCarrierFormat` | `Cadence.UnitTests.Execution.Devices.UdiParserTests` | PRD-DEV-001 | 🟢 PASSED |
| `Parse_Hibcc128PrimaryAndSecondary_ParsesComponents` | `Cadence.UnitTests.Execution.Devices.UdiParserTests` | PRD-DEV-001 | 🟢 PASSED |
| `Parse_HibccDataMatrixWithPrefix_ParsesComponentsAndCarrierFormat` | `Cadence.UnitTests.Execution.Devices.UdiParserTests` | PRD-DEV-001 | 🟢 PASSED |
| `Parse_HibccSecondarySerialNumber_ParsesSerialNumber` | `Cadence.UnitTests.Execution.Devices.UdiParserTests` | PRD-DEV-001 | 🟢 PASSED |
| `Parse_NullOrEmptyBarcode_ReturnsInvalidResult` | `Cadence.UnitTests.Execution.Devices.UdiParserTests` | PRD-DEV-001 | 🟢 PASSED |
| `ValidateGtinMod10_ValidAndInvalidGtins_EvaluatesCorrectly` | `Cadence.UnitTests.Execution.Devices.UdiParserTests` | PRD-DEV-001 | 🟢 PASSED |
| `All34MutatingRoutes_Return423ObservationLockedWhenStudyIsLocked_WhileAll7StatelessRoutesReturn200` | `Cadence.UnitTests.Execution.Endpoints.ExecutionLockGuardRoutingTests` | PRD-SYS-001 | 🟢 PASSED |
| `CommitImportAsync_ValidImport_PersistsRangesAndCreatesJob` | `Cadence.UnitTests.Execution.Observations.LabRangeImportServiceTests` | PRD-SYS-170 | 🟢 PASSED |
| `CrudOperations_CreateUpdateDeleteGet_SucceedsWithAuditTrail` | `Cadence.UnitTests.Execution.Observations.LabRangeImportServiceTests` | PRD-SYS-170 | 🟢 PASSED |
| `DryRunAsync_ValidCsv_ReturnsSuccessAndMappedFields` | `Cadence.UnitTests.Execution.Observations.LabRangeImportServiceTests` | PRD-SYS-170 | 🟢 PASSED |
| `ActionWithNoEntityChange_IsWrittenAsAnActionOnlyEntryOnTheSameChain` | `Cadence.UnitTests.Execution.Persistence.EfAuditLogWriterTests` | PRD-SYS-001 | 🟢 PASSED |
| `ChangeWithoutARecordedAction_IsStillAudited_WithTheEntityStateAsAction` | `Cadence.UnitTests.Execution.Persistence.EfAuditLogWriterTests` | PRD-SYS-001 | 🟢 PASSED |
| `SubjectUpdate_WritesOneEntryPerChange_AndTheChainVerifies` | `Cadence.UnitTests.Execution.Persistence.EfAuditLogWriterTests` | PRD-SYS-001 | 🟢 PASSED |
| `Verifier_DetectsAFork` | `Cadence.UnitTests.Execution.Persistence.EfAuditLogWriterTests` | PRD-SYS-003 | 🟢 PASSED |
| `Verifier_DetectsATamperedEntry` | `Cadence.UnitTests.Execution.Persistence.EfAuditLogWriterTests` | PRD-SYS-003 | 🟢 PASSED |
| `Verifier_VerifiesLegacyTableNameChainsAlongsideNewOnes_WithoutRewritingThem` | `Cadence.UnitTests.Execution.Persistence.EfAuditLogWriterTests` | PRD-SYS-003 | 🟢 PASSED |
| `SaveChangesAsync_AfterATransientFailure_RetriesAndWritesEachAuditEntryOnce` | `Cadence.UnitTests.Execution.Persistence.ExecutionRepositoryBaseTests` | PRD-SYS-001 | 🟢 PASSED |
| `TwoConcurrentChairAdjudications_OneSucceeds_TheOtherConflicts_AndTheAuditShowsOneChange` | `Cadence.UnitTests.Execution.Persistence.ExecutionRepositoryBaseTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaveChangesAsync_GivenClinicalSubjectAndSiteComplianceCacheModifiedInSameCall_ChainsEachRealAggregateTypeIndependently` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainIntegrationTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaveChangesAsync_GivenClinicalSubjectPersistedTwiceInSequence_ChainsSecondEntrysPredecessorHashToFirstsBlockHash` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainIntegrationTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaveChangesAsync_GivenSiteComplianceCachePersistedTwiceInSequence_ChainsSecondEntrysPredecessorHashToFirstsBlockHash` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainIntegrationTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaveChangesAsync_GivenSubjectConsentPersistedTwiceInSequence_ChainsSecondEntrysPredecessorHashToFirstsBlockHash` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainIntegrationTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaveChangesAsync_GivenThreeDistinctEntityNameAggregatesInOneSqliteSave_ExecutesSingleIndexedTipLookupAndVerifiesChains` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainIntegrationTests` | PRD-SYS-003 | 🟢 PASSED |
| `SaveChangesAsync_GivenIGxPAuditableEntityNotInheritingAggregateRootBase_WritesAuditLogEntryWithoutFieldStamping` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaveChangesAsync_GivenModifiedAggregate_IncrementsVersionIndexWithoutOverwritingCreatedBy` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaveChangesAsync_GivenNonStringTIdAggregate_StampsCreatedFields` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainTests` | PRD-SYS-001 | 🟢 PASSED |
| `SaveChangesAsync_GivenSequentialSavesWithIdenticalTimestamps_ProducesValidMerkleChain` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainTests` | PRD-SYS-003 | 🟢 PASSED |
| `SaveChangesAsync_GivenSharedAuditConfigurationOnSqlite_PrefetchesThreeChainsInOneIndexedQueryAndChainsSameTypeInMemory` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainTests` | PRD-SYS-003 | 🟢 PASSED |
| `SaveChangesAsync_GivenTwoEntityTypesModifiedInSameCall_ChainsEachEntityTypeIndependently` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainTests` | PRD-SYS-003 | 🟢 PASSED |
| `SaveChangesAsync_GivenTwoSequentialSaves_ChainsPredecessorHashForSameEntityType` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainTests` | PRD-SYS-003 | 🟢 PASSED |
| `SaveChanges_Synchronously_WithAnAuditedChange_FailsInsteadOfSkippingTheAudit` | `Cadence.UnitTests.Execution.Persistence.GxPAuditInterceptorMerkleChainTests` | PRD-SYS-001 | 🟢 PASSED |
| `Draft_Minimization_NeedsFactorsAndAPreferredArmProbabilityAboveOneHalf` | `Cadence.UnitTests.Execution.Randomization.RandomizationSchemeTests` | PRD-SUB-004 | 🟢 PASSED |
| `Draft_PermutedBlock_StratifiesByEveryFactorLevelCombination` | `Cadence.UnitTests.Execution.Randomization.RandomizationSchemeTests` | PRD-SUB-003 | 🟢 PASSED |
| `Subject_IsRandomisedOnlyFromEnrolled_AndOnlyOnce` | `Cadence.UnitTests.Execution.Randomization.RandomizationSchemeTests` | PRD-SUB-001 | 🟢 PASSED |
| `RunAs_OverridesTheAmbientCaller` | `Cadence.UnitTests.Execution.Security.CurrentAuditContextAccessorTests` | PRD-SYS-001 | 🟢 PASSED |
| `RunAs_WithNoHttpContext_AttributesToTheServiceAccount` | `Cadence.UnitTests.Execution.Security.CurrentAuditContextAccessorTests` | PRD-SYS-001 | 🟢 PASSED |
| `ServiceAccount_WithoutANamedSvcId_IsRejected` | `Cadence.UnitTests.Execution.Security.CurrentAuditContextAccessorTests` | PRD-SYS-001 | 🟢 PASSED |
| `UserId_GivenEmptySubClaim_Throws` | `Cadence.UnitTests.Execution.Security.CurrentAuditContextAccessorTests` | PRD-SYS-001 | 🟢 PASSED |
| `UserId_GivenNoHttpContext_Throws` | `Cadence.UnitTests.Execution.Security.CurrentAuditContextAccessorTests` | PRD-SYS-001 | 🟢 PASSED |
| `UserId_GivenNoSubClaim_Throws` | `Cadence.UnitTests.Execution.Security.CurrentAuditContextAccessorTests` | PRD-SYS-001 | 🟢 PASSED |
| `UserId_GivenWhitespaceOnlySubClaim_Throws` | `Cadence.UnitTests.Execution.Security.CurrentAuditContextAccessorTests` | PRD-SYS-001 | 🟢 PASSED |
| `HostStartup_WithoutAValidCgtBarcodeKey_FailsFast` | `Cadence.UnitTests.Execution.Security.DemographicsKeyStartupValidationTests` | SRS-SYS-005 | 🟢 PASSED |
| `HostStartup_WithoutAValidDemographicsKey_FailsFast` | `Cadence.UnitTests.Execution.Security.DemographicsKeyStartupValidationTests` | PRD-SYS-190 | 🟢 PASSED |
| `CrossStudyAndTenantCallers_CrcAlphaAndPharmAlpha_Receive403AcrossSeededStudyBetaRoutes_WithoutRevealingArm` | `Cadence.UnitTests.Execution.Security.ExecutionCallerScopeTests` | PRD-SYS-192 | 🟢 PASSED |
| `RemainingEndpointGroups_EnforceStudySiteAndGlobalSynonymScope_FailClosedWith403` | `Cadence.UnitTests.Execution.Security.ExecutionCallerScopeTests` | PRD-SYS-192 | 🟢 PASSED |
| `SiteScopedCallers_OmittingSiteIdOnListEndpoints_ReceiveOnlyAssignedSiteRows_AndEmptySitesReturn403` | `Cadence.UnitTests.Execution.Security.ExecutionCallerScopeTests` | PRD-SYS-192 | 🟢 PASSED |
| `SubjectMutations_CrossSiteWithinAssignedStudy_Return403AndLeaveSubjectUnchanged` | `Cadence.UnitTests.Execution.Security.ExecutionCallerScopeTests` | PRD-SYS-192 | 🟢 PASSED |
| `UnassignedPharmacist_FailsClosedWith403AcrossIpKitRoutes_WhileAssignedPharmacistReachesOnlyAssignedSite` | `Cadence.UnitTests.Execution.Security.ExecutionCallerScopeTests` | PRD-SYS-192 | 🟢 PASSED |
| `Create_ProducesSubjectInScreeningWithSuppliedFields` | `Cadence.UnitTests.Execution.Subjects.ClinicalSubjectTests` | PRD-SUB-001 | 🟢 PASSED |
| `TransitionTo_IllegalTransition_LeavesStatusUnchangedAndReturnsGuardFailure` | `Cadence.UnitTests.Execution.Subjects.ClinicalSubjectTests` | PRD-SUB-001 | 🟢 PASSED |
| `TransitionTo_LegalTransition_UpdatesStatusAndReturnsSuccess` | `Cadence.UnitTests.Execution.Subjects.ClinicalSubjectTests` | PRD-SUB-001 | 🟢 PASSED |
| `TransitionTo_SameState_NoOpSucceedsViaGuard` | `Cadence.UnitTests.Execution.Subjects.ClinicalSubjectTests` | PRD-SUB-001 | 🟢 PASSED |
| `Withdraw_AfterUnblinding_SetsWithdrawalFieldsFromClock` | `Cadence.UnitTests.Execution.Subjects.ClinicalSubjectTests` | PRD-SUB-001 | 🟢 PASSED |
| `Withdraw_CalledTwiceOnAlreadyWithdrawnSubject_SucceedsSilentlyAsNoOp` | `Cadence.UnitTests.Execution.Subjects.ClinicalSubjectTests` | PRD-SUB-001 | 🟢 PASSED |
| `Withdraw_OnScreenFailedSubject_ReturnsFailureWithoutThrowing` | `Cadence.UnitTests.Execution.Subjects.ClinicalSubjectTests` | PRD-SUB-001 | 🟢 PASSED |
| `DeleteDemographicsAsync_OnSuccess_WritesDeleteDemographicsAuditEntry` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceDemographicsTests` | PRD-SYS-001 | 🟢 PASSED |
| `AdvanceStateAsync_GivenCompliantSite_TargetingEnrolled_Succeeds` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceStateTests` | PRD-SUB-001 | 🟢 PASSED |
| `AdvanceStateAsync_GivenForbiddenTransition_ReturnsInvalidStateTransitionAndDoesNotMutate` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceStateTests` | PRD-SUB-001 | 🟢 PASSED |
| `AdvanceStateAsync_GivenLegalTransition_SucceedsAndPersistsNewStatus` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceStateTests` | PRD-SUB-001 | 🟢 PASSED |
| `AdvanceStateAsync_GivenLegalTransition_WritesTransitionAuditEntryNamedForTargetState` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceStateTests` | PRD-SUB-001 | 🟢 PASSED |
| `AdvanceStateAsync_GivenNeitherStatusNorState_ReturnsInvalidStateTransitionRatherThanThrowing` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceStateTests` | PRD-SUB-001 | 🟢 PASSED |
| `AdvanceStateAsync_GivenSuccessfulTransitionToEnrolled_ResponseAndStoredStatusAreEnrolled` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceStateTests` | PRD-SUB-001 | 🟢 PASSED |
| `AdvanceStateAsync_GivenUnmappedStateString_ReturnsInvalidStateTransition_SameCodeAsForbiddenTransition` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceStateTests` | PRD-SUB-001 | 🟢 PASSED |
| `EvaluateAndTransitionScreeningAsync_GivenEligible_TransitionsToEnrolled` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceStateTests` | PRD-SUB-001 | 🟢 PASSED |
| `EvaluateAndTransitionScreeningAsync_GivenIneligible_TransitionsToScreenFailed` | `Cadence.UnitTests.Execution.Subjects.SubjectApplicationServiceStateTests` | PRD-SUB-001 | 🟢 PASSED |
| `Guard_FullTransitionMatrix_MatchesSpecGraph` | `Cadence.UnitTests.Execution.Subjects.SubjectTransitionGraphTests` | PRD-SUB-001 | 🟢 PASSED |
| `Guard_NullCurrentTargetingNonScreening_FailsWithInvalidStateTransition` | `Cadence.UnitTests.Execution.Subjects.SubjectTransitionGraphTests` | PRD-SUB-001 | 🟢 PASSED |
| `Guard_NullCurrentTargetingScreening_Succeeds` | `Cadence.UnitTests.Execution.Subjects.SubjectTransitionGraphTests` | PRD-SUB-001 | 🟢 PASSED |
| `Guard_ReconsentRequiredFanOut_CoversEveryOtherState` | `Cadence.UnitTests.Execution.Subjects.SubjectTransitionGraphTests` | PRD-SUB-001 | 🟢 PASSED |
| `Guard_SameStateNoOp_AlwaysSucceeds` | `Cadence.UnitTests.Execution.Subjects.SubjectTransitionGraphTests` | PRD-SUB-001 | 🟢 PASSED |
| `ProcessBatchReconciliationAsync_UpdatesKitStatuses_AndGeneratesCertificate` | `Cadence.UnitTests.Execution.Supply.IpKitApplicationServiceTests` | PRD-SCM-006 | 🟢 PASSED |
| `SeedSiteInventoryAsync_NormalizesStatusToActiveAtSite_AndEncryptsTreatmentArmForAssignment` | `Cadence.UnitTests.Execution.Supply.IpKitApplicationServiceTests` | PRD-SUB-003 | 🟢 PASSED |
| `FormEndpointsGetAsyncSurfacesCanRecordFalseAndCaptureExplanationWhenQualificationMissing` | `Cadence.UnitTests.Folio.Ecrf.ExecutionFormModuleTests` | PRD-TRN-002 | 🟢 PASSED |
| `HostStartup_OutsideDevelopment_WithoutOidcAudience_FailsFast` | `Cadence.UnitTests.Gateway.GatewayAudienceTests` | PRD-SYS-190 | 🟢 PASSED |
| `CallerOverTheLimit_Gets429WithRetryAfter_WhileOtherCallersAreServed` | `Cadence.UnitTests.Gateway.GatewayRateLimitingTests` | PRD-SYS-189 | 🟢 PASSED |
| `HealthProbes_AreNeverRateLimited` | `Cadence.UnitTests.Gateway.GatewayRateLimitingTests` | PRD-SYS-189 | 🟢 PASSED |
| `EveryCluster_HasTimeoutAndActiveAndPassiveHealthChecks` | `Cadence.UnitTests.Gateway.GatewayResilienceTests` | PRD-SYS-191 | 🟢 PASSED |
| `ServiceThatIsNotReady_Gets503WithoutForwarding_UntilItIsReadyAgain` | `Cadence.UnitTests.Gateway.GatewayResilienceTests` | PRD-SYS-191 | 🟢 PASSED |
| `ServiceThatStopsResponding_Gets504AfterTheProxyTimeout` | `Cadence.UnitTests.Gateway.GatewayResilienceTests` | PRD-SYS-191 | 🟢 PASSED |
| `EveryRoute_LeadsToMappedEndpoints_AndEveryServiceApiIsRouted` | `Cadence.UnitTests.Gateway.GatewayRouteCoverageTests` | PRD-SYS-191 | 🟢 PASSED |
| `HostStartup_OutsideDevelopment_WithoutServiceUrls_FailsFast` | `Cadence.UnitTests.Gateway.GatewayServiceUrlValidationTests` | PRD-SYS-190 | 🟢 PASSED |
| `HostStartup_WithARelativeServiceUrl_FailsFast` | `Cadence.UnitTests.Gateway.GatewayServiceUrlValidationTests` | PRD-SYS-190 | 🟢 PASSED |
| `TheStudyAssignmentsInTheToken_AreForwardedAndSigned` | `Cadence.UnitTests.Gateway.GatewayStudyAssignmentTests` | PRD-SYS-192 | 🟢 PASSED |
| `KeycloakVerifier_MapsIdentityProviderAnswers` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `KeycloakVerifier_UsesADirectGrantThenEndsThatSession` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `SignatureVerification_ForAnAuditor_Returns403WithoutCheckingCredentials` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `SignatureVerification_NamingAnotherUser_Returns403` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `SignatureVerification_RepeatedAttempts_AreRateLimitedPerSigner` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `SignatureVerification_WithAWrongPassword_Returns401WithoutAToken` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `SignatureVerification_WithTheCallersPassword_IssuesAVerifiableSingleUseToken` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `SignatureVerification_WithoutABoundAction_Returns400` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `SignatureVerification_WithoutSignIn_Returns401` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `TokenEndpoint_IsDerivedFromTheOidcSettings` | `Cadence.UnitTests.Gateway.SignatureTokenEndpointTests` | SRS-SYS-005 | 🟢 PASSED |
| `IngestBatchAsync_AbortsDatabasePersistence_WhenDeidentificationFails` | `Cadence.UnitTests.Imaging.DicomIngestionServiceTests` | PRD-IMG-002 | 🟢 PASSED |
| `IngestBatchAsync_NonSeekableZipArchive_AbortsPersistenceAndDeletesSpoolFile_WhenPixelMaskingFails` | `Cadence.UnitTests.Imaging.DicomIngestionServiceTests` | PRD-IMG-002 | 🟢 PASSED |
| `IngestInstanceAsync_AbortsDatabasePersistence_WhenDeidentificationFails` | `Cadence.UnitTests.Imaging.DicomIngestionServiceTests` | PRD-IMG-002 | 🟢 PASSED |
| `GetCertificateByIdAsync_VerifiesWithTheConfiguredKey_AndRejectsAlteredCertificates` | `Cadence.UnitTests.Imaging.DicomWebEndpointsTests` | PRD-IMG-002 | 🟢 PASSED |
| `StoreBatchInstancesAsync_Returns400EmptyPayload_WhenMultipartHasOnlyFormFields` | `Cadence.UnitTests.Imaging.DicomWebEndpointsTests` | PRD-IMG-002 | 🟢 PASSED |
| `StoreBatchInstancesAsync_ReturnsBadRequestWithEmptyPayloadCode_WhenRequestPayloadIsZeroBytes` | `Cadence.UnitTests.Imaging.DicomWebEndpointsTests` | PRD-IMG-002 | 🟢 PASSED |
| `StoreInstancesAsync_ReturnsBadRequestWithEmptyPayloadCode_WhenRequestPayloadIsZeroBytes` | `Cadence.UnitTests.Imaging.DicomWebEndpointsTests` | PRD-IMG-002 | 🟢 PASSED |
| `RunAsync_RecordsStartAndCompletion_WithConfigurationVersionAndUsage` | `Cadence.UnitTests.Intelligence.AgentRunnerTests` | PRD-SYS-051 | 🟢 PASSED |
| `RunAsync_RecordsTheRouteAndScrubCounts` | `Cadence.UnitTests.Intelligence.AgentRunnerTests` | PRD-SYS-051 | 🟢 PASSED |
| `RunAsync_WhenBudgetIsSpent_Refuses` | `Cadence.UnitTests.Intelligence.AgentRunnerTests` | PRD-SYS-051 | 🟢 PASSED |
| `RunAsync_WhenKillSwitchIsOff_RefusesWithoutCallingTheModel` | `Cadence.UnitTests.Intelligence.AgentRunnerTests` | PRD-SYS-051 | 🟢 PASSED |
| `RunAsync_WhenTheConfigurationChangedSinceQualification_Refuses` | `Cadence.UnitTests.Intelligence.AgentRunnerTests` | PRD-SYS-051 | 🟢 PASSED |
| `RunAsync_WhenTheConfigurationIsNotQualified_RefusesWithoutCallingTheModel` | `Cadence.UnitTests.Intelligence.AgentRunnerTests` | PRD-SYS-051 | 🟢 PASSED |
| `RunAsync_WhenTheConfigurationIsSuspended_Refuses` | `Cadence.UnitTests.Intelligence.AgentRunnerTests` | PRD-SYS-051 | 🟢 PASSED |
| `RunAsync_WhenTheRouteIsRefused_RefusesWithoutCallingTheModel` | `Cadence.UnitTests.Intelligence.AgentRunnerTests` | PRD-SYS-051 | 🟢 PASSED |
| `RunClientFactory_RefusesOrRecordsTheRoute` | `Cadence.UnitTests.Intelligence.InferenceRouterTests` | PRD-SYS-051 | 🟢 PASSED |
| `AgentRun_CompletesOnce_AndItsHashDetectsChanges` | `Cadence.UnitTests.Intelligence.IntelligenceDomainTests` | PRD-SYS-051 | 🟢 PASSED |
| `ContentHash_ChangesWhenAnyFieldChanges` | `Cadence.UnitTests.Intelligence.IntelligenceDomainTests` | PRD-SYS-051 | 🟢 PASSED |
| `QualificationGaps_NameWhatIsMissing` | `Cadence.UnitTests.Intelligence.IntelligenceDomainTests` | PRD-SYS-051 | 🟢 PASSED |
| `TaskQualification_UsableOnlyWhileQualifiedAndUnchanged` | `Cadence.UnitTests.Intelligence.IntelligenceDomainTests` | PRD-SYS-051 | 🟢 PASSED |
| `DirectIdentifiers_AreScrubbedOneWay_DatesAndReferencesStay` | `Cadence.UnitTests.Intelligence.OutboundGuardTests` | PRD-SYS-051 | 🟢 PASSED |
| `IdentityLayerContent_RefusesTheCall_BeforeAnythingIsSent` | `Cadence.UnitTests.Intelligence.OutboundGuardTests` | PRD-SYS-051 | 🟢 PASSED |
| `AcceptCandidate_CommitsValueAndWritesGxPAuditAndESignature` | `Cadence.UnitTests.Interop.EsourceReconciliationTests` | PRD-SYS-001 | 🟢 PASSED |
| `BatchAcceptCandidates_CommitsAllValidCandidatesAndWritesAuditLogs` | `Cadence.UnitTests.Interop.EsourceReconciliationTests` | PRD-SYS-001 | 🟢 PASSED |
| `BatchRejectCandidates_RequiresRationaleAndUpdatesStatus` | `Cadence.UnitTests.Interop.EsourceReconciliationTests` | PRD-SYS-001 | 🟢 PASSED |
| `GenerateAndVerifySmartAssertion_SignsWithTheEndpointsServerSideKey` | `Cadence.UnitTests.Interop.EsourceReconciliationTests` | PRD-ESR-001 | 🟢 PASSED |
| `GetProvenanceAudit_ReturnsRawFhirPayloadAndAuditTrail` | `Cadence.UnitTests.Interop.EsourceReconciliationTests` | PRD-SYS-001 | 🟢 PASSED |
| `IngestFhirBundle_MapsEachSupportedObservationFromTheBundle` | `Cadence.UnitTests.Interop.EsourceReconciliationTests` | PRD-ESR-001 | 🟢 PASSED |
| `RegisterAndListEndpoints_SuccessfullyManagesEhrEndpoints` | `Cadence.UnitTests.Interop.EsourceReconciliationTests` | PRD-ESR-001 | 🟢 PASSED |
| `RejectCandidate_RequiresRationaleAndPreservesOriginalPayload` | `Cadence.UnitTests.Interop.EsourceReconciliationTests` | PRD-SYS-001 | 🟢 PASSED |
| `ValidateLockfile_TamperedDigest_ReturnsTamperedStatus` | `Cadence.UnitTests.Interop.StatisticalComputingEnvironmentTests` | PRD-CDR-005 | 🟢 PASSED |
| `BatchInForceLockEndpoint_EnforcesNonConfirming404OnHiddenSitesAndEvaluatesBatchLocksForSystemService` | `Cadence.UnitTests.Kernel.Api.KernelApiHostTests` | PRD-SYS-001 | 🟢 PASSED |
| `EveryRead_IsRefused_WhenTheSignedTenantIsNotAKernelTenant` | `Cadence.UnitTests.Kernel.Api.KernelApiHostTests` | PRD-CRF-013 | 🟢 PASSED |
| `Navigation_ReadsInTheCallersTenant` | `Cadence.UnitTests.Kernel.Api.KernelApiHostTests` | PRD-CRF-013 | 🟢 PASSED |
| `EvaluateAutomationAgentIsBoundedByTheRequestingPerson` | `Cadence.UnitTests.Kernel.AuthorityTests` | PRD-SYS-051 | 🟢 PASSED |
| `EvaluateAutomationAgentOnlyReadsAndProposes` | `Cadence.UnitTests.Kernel.AuthorityTests` | PRD-SYS-051 | 🟢 PASSED |
| `EnrollmentTransitionsFollowTheLifecycle` | `Cadence.UnitTests.Kernel.EnrollmentTests` | PRD-SUB-001 | 🟢 PASSED |
| `KernelDbContextTenantScopedEntitiesUseCompositeTenantForeignKeys` | `Cadence.UnitTests.Kernel.KernelDbContextModelTests` | PRD-CRF-013 | 🟢 PASSED |
| `DisposeAsyncWhenTenantResetFailsDisposesConnectionAndContext` | `Cadence.UnitTests.Kernel.KernelTenantConnectionLeaseTests` | PRD-CRF-013 | 🟢 PASSED |
| `DisposeWhenTenantResetFailsDisposesConnectionAndContext` | `Cadence.UnitTests.Kernel.KernelTenantConnectionLeaseTests` | PRD-CRF-013 | 🟢 PASSED |
| `AllSixCaptureCapabilitiesDenyUntrainedStaffWithKAuth6AndUnlockAfterTrainingRecordQualification` | `Cadence.UnitTests.Kernel.KernelTrustAndTrainingConsolidationTests` | PRD-TRN-002, PRD-TRN-004 | 🟢 PASSED |
| `CapabilityDenialMasksUnauthorizedNodeRefsOnWireWhilePreservingUnredactedAuditDenial` | `Cadence.UnitTests.Kernel.KernelTrustAndTrainingConsolidationTests` | PRD-TRN-002 | 🟢 PASSED |
| `MapKernelTrustMountsAllEightAuthorityAndQualificationCommandRoutesAndBitemporalReads` | `Cadence.UnitTests.Kernel.KernelTrustAndTrainingConsolidationTests` | PRD-TRN-004 | 🟢 PASSED |
| `BuildSnapshot_FinalDatabaseLock_EnforcesScreeningEnrollmentsNotYetOpenVisitsNotAskedFormsAndObservationReviews` | `Cadence.UnitTests.Kernel.LockReadinessEvaluatorTests` | PRD-CDR-006 | 🟢 PASSED |
| `CheckExecution_IsForTheApproverWithARequestedCapabilityBeforeExpiry` | `Cadence.UnitTests.Kernel.ProposalTests` | PRD-SYS-051 | 🟢 PASSED |
| `ForkLeavesTheParentApprovedAndStartsAnAmendedDraft` | `Cadence.UnitTests.Kernel.ProtocolVersionTests` | PRD-CRF-012 | 🟢 PASSED |
| `LifecycleAllowsOnlyTheSpecifiedTransitions` | `Cadence.UnitTests.Kernel.ProtocolVersionTests` | PRD-CRF-012 | 🟢 PASSED |
| `SubmitForReviewSetsTheContentHashReturnToDraftClearsIt` | `Cadence.UnitTests.Kernel.ProtocolVersionTests` | PRD-CRF-012 | 🟢 PASSED |
| `EvaluatorIsDeterministicOverGeneratedPacksAndRecords` | `Cadence.UnitTests.Kernel.Rules.RulePackTests` | PRD-CRF-004 | 🟢 PASSED |
| `Map_GlucoseInConventionalUnits_ConvertsToSi` | `Cadence.UnitTests.Kernel.Standards.MappingSpecificationTests` | PRD-LBM-001 | 🟢 PASSED |
| `Map_SystolicBloodPressure_WritesOriginalAndStandardResults` | `Cadence.UnitTests.Kernel.Standards.MappingSpecificationTests` | PRD-CDR-002 | 🟢 PASSED |
| `LedgerGeneratedHistoriesResolveExactlyWhenTheLatestRunMissesTheFinding` | `Cadence.UnitTests.Kernel.Validation.ValidationFindingTests` | PRD-CRF-004 | 🟢 PASSED |
| `LedgerRerunWithoutDetectionResolvesWithTheRunAsEvidence` | `Cadence.UnitTests.Kernel.Validation.ValidationFindingTests` | PRD-CRF-004 | 🟢 PASSED |
| `Categories_RepeatedCallsForSeededTenant_SkipBaselineBodyScanQueries` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001 | 🟢 PASSED |
| `EnsureSeededAsync_AppendsNewLockedSnapshotWithoutMutatingExistingLockedV1Snapshot` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001, PRD-SYS-001 | 🟢 PASSED |
| `EnsureSeededAsync_UpgradesIncompleteV2SnapshotToLockedV3WithoutMutatingV2` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001, PRD-SYS-001 | 🟢 PASSED |
| `ListArticles_ProjectsSummariesWithoutReadingBodies_AndFiltersActiveVersionInSql` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001 | 🟢 PASSED |
| `ResolveContextualHelp_QueriesSingleWinningVersionAndOmitsRelatedBodies` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001, PRD-KNB-002 | 🟢 PASSED |
| `ResolveContextualHelp_QueryFilteredStudyCanvasRoutesOutrankPathOnlyMappingsWithFallback` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-002 | 🟢 PASSED |
| `ResolveContextualHelp_ResolvesSectionSpecificCanvasAndSystemSops` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001, PRD-KNB-002 | 🟢 PASSED |
| `ResolveContextualHelp_ReturnsPublishedSopAndLockedVersionAcrossAllRoutesAndPersonas` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001, PRD-KNB-002 | 🟢 PASSED |
| `Scorer_BreaksEqualRouteTiesByExactPersonaThenPriorityThenRecency` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-002 | 🟢 PASSED |
| `Scorer_EnforcesHierarchicalSpecificityOrder_ExactOverParamOverPrefixOverGlobal` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-002 | 🟢 PASSED |
| `Scorer_ScoresCanonicalStageAndSectionQueriesAboveBareStudyPatterns` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-002 | 🟢 PASSED |
| `SearchArticles_GetArticle_AndCategories_FilterPublishedSopsAndRecordAuditChain` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001, PRD-SYS-001 | 🟢 PASSED |
| `SeededCatalog_RendersAllSixtyFiveClinicalStepsAcrossThirtyOneSopsAndMatchesAllSeventyEightAnchors` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001, PRD-KNB-002 | 🟢 PASSED |
| `SeededSops_RenderAllThirteenProceduralStepsAndValidSectionAnchorIdsAcrossAllMappings` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001, PRD-KNB-002 | 🟢 PASSED |
| `SopHtmlCompiler_EscapesRawHtmlAndCompilesHeadingIdsAndNumberedSteps` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001 | 🟢 PASSED |
| `SopHtmlCompiler_ReturnsExistingCompleteHtmlInstance_AndRecompilesIncompleteHtml` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-KNB-001 | 🟢 PASSED |
| `SubjectCaller_IsForbiddenFromStaffContextualHelp` | `Cadence.UnitTests.Knowledge.ContextualHelpEndpointsTests` | PRD-SYS-192 | 🟢 PASSED |
| `CompleteAssignment_SignedByDifferentUser_Returns403` | `Cadence.UnitTests.Knowledge.DelegationSignOffAuthorityTests` | PRD-TRN-003 | 🟢 PASSED |
| `CompleteAssignment_WithTokenForAnotherAssignment_Returns401` | `Cadence.UnitTests.Knowledge.DelegationSignOffAuthorityTests` | SRS-SYS-005 | 🟢 PASSED |
| `CompleteAssignment_WithUnknownAssignmentId_Returns404AndCreatesNothing` | `Cadence.UnitTests.Knowledge.DelegationSignOffAuthorityTests` | PRD-TRN-003 | 🟢 PASSED |
| `CompleteAssignment_WithValidSigToken_SealsAsVerifiedCallerAndRegisters050204AndQualification` | `Cadence.UnitTests.Knowledge.DelegationSignOffAuthorityTests` | PRD-TRN-003, PRD-TRN-004 | 🟢 PASSED |
| `CompleteAssignment_WithoutSigToken_Returns401AndSealsNothing` | `Cadence.UnitTests.Knowledge.DelegationSignOffAuthorityTests` | SRS-SYS-005 | 🟢 PASSED |
| `CompleteAssignment_WithoutTrainingCompletePermission_Returns403` | `Cadence.UnitTests.Knowledge.DelegationSignOffAuthorityTests` | PRD-TRN-003 | 🟢 PASSED |
| `RetiredDelegationRoutes_Return404OnKnowledgeHost` | `Cadence.UnitTests.Knowledge.DelegationSignOffAuthorityTests` | PRD-TRN-001 | 🟢 PASSED |
| `BatchAssign_ResolvesCanonicalKernelGrantsAndSkipsDuplicates_WithoutDelegationRecordTable` | `Cadence.UnitTests.Knowledge.TrainingEndpointsTests` | PRD-TRN-001 | 🟢 PASSED |
| `CompleteAssignment_EvaluatesQuizAndFiles050204CertificateAndKernelQualification` | `Cadence.UnitTests.Knowledge.TrainingEndpointsTests` | PRD-TRN-004 | 🟢 PASSED |
| `CreateCurriculum_PersistsModulesAndQuizQuestions_AndWritesAuditLog` | `Cadence.UnitTests.Knowledge.TrainingEndpointsTests` | PRD-TRN-001 | 🟢 PASSED |
| `Consume_ValidEconsentReconsentRequired_CreatesNotificationRecordDeliveriesAndAuditLogs` | `Cadence.UnitTests.Notifications.Consumers.EconsentReconsentConsumerTests` | PRD-SYS-001 | 🟢 PASSED |
| `PreTool_RefusesDestructiveCommands` | `Cadence.UnitTests.Packages.AgentHookGuardTests` | PRD-SYS-053 | 🟢 PASSED |
| `PreTool_RefusesPayloads` | `Cadence.UnitTests.Packages.AgentHookGuardTests` | PRD-SYS-053 | 🟢 PASSED |
| `SiteAccessEvaluator_AndClinicalScopeGuard_FailClosedForPharmacistAndSubjectRoles` | `Cadence.UnitTests.Packages.CadenceSecurityUnitTests` | PRD-SYS-192 | 🟢 PASSED |
| `SiteAccessEvaluator_DualSponsorAndPharmacistRoles_RestrictsToAssignedSites` | `Cadence.UnitTests.Packages.CadenceSecurityUnitTests` | PRD-SYS-192 | 🟢 PASSED |
| `StudyAccessEvaluator_FailsClosed` | `Cadence.UnitTests.Packages.CadenceSecurityUnitTests` | PRD-SYS-192 | 🟢 PASSED |
| `SubscriptionScopingGuard_FailsClosedOnOversizedUnseekableOrMalformedJson_AndSkipsNonJsonBinaryUploads` | `Cadence.UnitTests.Packages.CadenceSecurityUnitTests` | PRD-SYS-001, PRD-SYS-192 | 🟢 PASSED |
| `SubscriptionScopingGuard_InspectsPaddedJsonAbove64KiB_NestedObjectsArraysUsdmCodes_AndEmbeddedUsdmJsonStrings` | `Cadence.UnitTests.Packages.CadenceSecurityUnitTests` | PRD-SYS-001, PRD-SYS-192 | 🟢 PASSED |
| `DeidentifySlice_ThrowsDicomPixelDeidException_WhenPixelMaskingFails` | `Cadence.UnitTests.Packages.DeidEngineUnitTests` | PRD-IMG-002 | 🟢 PASSED |
| `Deidentify_DoesNotGenerateOrSignCertificate_WhenPixelMaskingFails` | `Cadence.UnitTests.Packages.DeidEngineUnitTests` | PRD-IMG-002 | 🟢 PASSED |
| `MaskBurnedInPixels_ThrowsDicomPixelDeidException_WhenPixelMaskingDecodingFails` | `Cadence.UnitTests.Packages.DeidEngineUnitTests` | PRD-IMG-002 | 🟢 PASSED |
| `ForwardedHttps_FromATrustedProxyOnly_GetsHsts` | `Cadence.UnitTests.Packages.HttpHardeningTests` | PRD-SYS-189 | 🟢 PASSED |
| `HttpsResponses_CarryHsts_OutsideDevelopment` | `Cadence.UnitTests.Packages.HttpHardeningTests` | PRD-SYS-189 | 🟢 PASSED |
| `TrustedProxies_AcceptAddressesAndCidrRanges` | `Cadence.UnitTests.Packages.HttpHardeningTests` | PRD-SYS-189 | 🟢 PASSED |
| `TrustedProxies_WithAnInvalidEntry_Throw` | `Cadence.UnitTests.Packages.HttpHardeningTests` | PRD-SYS-189 | 🟢 PASSED |
| `MultiRoleEnterpriseCaller_RetainsSponsorGrants_WhileTrialCoordinatorOnlyWritesAreIgnored` | `Cadence.UnitTests.Packages.PermissionPolicyTests` | PRD-SYS-192 | 🟢 PASSED |
| `PathsThatMatchNoRoute_AnswerNotFoundOnlyAfterAuthentication` | `Cadence.UnitTests.Packages.PermissionPolicyTests` | PRD-SYS-192 | 🟢 PASSED |
| `RoutesThatDeclareNothing_AreDeniedByDefault` | `Cadence.UnitTests.Packages.PermissionPolicyTests` | PRD-SYS-192 | 🟢 PASSED |
| `StudyScope_AdmitsOnlyCallersAssignedToTheRouteStudy` | `Cadence.UnitTests.Packages.PermissionPolicyTests` | PRD-SYS-192 | 🟢 PASSED |
| `TrialCoordinatorWriteGrants_AreAdmittedOnlyInVerifiedTrialTenants_WhileReadGrantsRemainIntact` | `Cadence.UnitTests.Packages.PermissionPolicyTests` | PRD-SYS-192 | 🟢 PASSED |
| `Issue_ForAnAuditor_IsRefused` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `Issue_WritesTheV3ContractClaims_WithASixtySecondLifetime` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `VerifyDualTokens_ValidatesBothBeforeConsumingEither` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `Verify_AcceptsABoundTokenOnce` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `Verify_AcceptsATokenOnlyWithinItsWindow` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `Verify_ExpiredToken_IsRejected` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `Verify_ReplayInTheSkewAfterExpiry_IsRejected` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `Verify_SingleUseSpansExactlyTheSharedStore` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `Verify_TokenSignedWithAnotherSecret_IsRejected` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `Verify_TokensOutsideTheV3Contract_AreRejected` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `Verify_WithAnotherSignerActionOrBatch_IsRejectedWithoutConsumingTheToken` | `Cadence.UnitTests.Packages.SignatureTokenTests` | SRS-SYS-005 | 🟢 PASSED |
| `ChainedTransitions_MaintainCryptographicSha256HashChain` | `Cadence.UnitTests.Packages.StateMachineTests` | PRD-SYS-001 | 🟢 PASSED |
| `ClearDomainEvents_ClearsEventsAndOutboxMessages` | `Cadence.UnitTests.Packages.StateMachineTests` | PRD-EVT-001 | 🟢 PASSED |
| `CustomInvalidTransitionMessage_ReturnedWhenConfigured` | `Cadence.UnitTests.Packages.StateMachineTests` | PRD-SYS-001 | 🟢 PASSED |
| `GuardFailure_BlocksTransition_WithActionableDetail` | `Cadence.UnitTests.Packages.StateMachineTests` | PRD-SYS-001 | 🟢 PASSED |
| `InvalidTransition_ReturnsStructuredDomainError_AndLeavesStateIntact` | `Cadence.UnitTests.Packages.StateMachineTests` | PRD-SYS-001 | 🟢 PASSED |
| `TerminalState_BlocksAllSubsequentTransitions` | `Cadence.UnitTests.Packages.StateMachineTests` | PRD-SYS-001 | 🟢 PASSED |
| `ValidTransition_AdvancesState_AndGeneratesAuditAndOutbox` | `Cadence.UnitTests.Packages.StateMachineTests` | PRD-SYS-001 | 🟢 PASSED |
| `Consume_ClinicalVisitCompleted_CreatesTriggeredPayablesAllocationsAndHoldbacks` | `Cadence.UnitTests.Payments.Consumers.ClinicalVisitCompletedConsumerTests` | PRD-SYS-001 | 🟢 PASSED |
| `Consume_ClinicalVisitCompleted_IsIdempotentOnDuplicateTriggerEventId` | `Cadence.UnitTests.Payments.Consumers.ClinicalVisitCompletedConsumerTests` | PRD-SYS-001 | 🟢 PASSED |
| `Consume_ClinicalVisitCompleted_SubsequentInvoiceCompile_IncludesGeneratedPayables` | `Cadence.UnitTests.Payments.Consumers.ClinicalVisitCompletedConsumerTests` | PRD-SYS-001 | 🟢 PASSED |
| `Consume_ClinicalVisitCompleted_WithUnmatchedVisitCode_LogsAuditAndDoesNotThrow` | `Cadence.UnitTests.Payments.Consumers.ClinicalVisitCompletedConsumerTests` | PRD-SYS-001 | 🟢 PASSED |
| `ExtractReceiptOcr_ParsesMetadataAndRecordsAudit` | `Cadence.UnitTests.Payments.ExpenseClaimAutoApprovalTests` | PRD-PAT-002 | 🟢 PASSED |
| `ReviewExpenseClaim_RejectsSelfApproval_BoundsAdjustedAmount_AndRecomputesServerTaxAndNet` | `Cadence.UnitTests.Payments.ExpenseClaimAutoApprovalTests` | PRD-PAT-002, PRD-PAY-006 | 🟢 PASSED |
| `SubmitExpenseClaim_Exceeding100Threshold_RoutesToPendingReview` | `Cadence.UnitTests.Payments.ExpenseClaimAutoApprovalTests` | PRD-PAT-002 | 🟢 PASSED |
| `SubmitExpenseClaim_MealSurpassingPerDiemCap_RoutesToPendingReview` | `Cadence.UnitTests.Payments.ExpenseClaimAutoApprovalTests` | PRD-PAT-002 | 🟢 PASSED |
| `SubmitExpenseClaim_Under100WithHighConfidence_AutoApprovesAndDispatchesACH` | `Cadence.UnitTests.Payments.ExpenseClaimAutoApprovalTests` | PRD-PAT-002, PRD-PAY-006, PRD-SYS-182 | 🟢 PASSED |
| `SubmitExpenseClaim_UnscannedStaffMealWithSpoofedPerDiemCap_HoldsForReviewWithServerTaxDeduction` | `Cadence.UnitTests.Payments.ExpenseClaimAutoApprovalTests` | PRD-PAT-002, PRD-SYS-182 | 🟢 PASSED |
| `SubmitExpenseClaim_UnverifiedW9Over600Ytd_RoutesToPendingReview` | `Cadence.UnitTests.Payments.ExpenseClaimAutoApprovalTests` | PRD-SYS-182 | 🟢 PASSED |
| `CrossParticipantAndStaffEndpoints_FailAuthorizationWithZeroMutations` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAY-006 | 🟢 PASSED |
| `ExpensePolicyAndDualReview_BlocksSpoofedOcrAndPerDiemCap_AndRejectsSelfApprovalBySubmittingCrc` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAT-002, PRD-PAY-006, PRD-SYS-182 | 🟢 PASSED |
| `OcrExtract_BlankOrCorruptedImages_NeverFabricatesFallbackValues` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAT-002 | 🟢 PASSED |
| `OcrExtract_BlurryReceiptImage_LowersConfidenceAndRoutesClaimToPendingReview` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAT-002 | 🟢 PASSED |
| `OcrExtract_DistinctRasterPngReceipts_ExtractsRealTransitFuelAndMealMetadata` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAT-002 | 🟢 PASSED |
| `SelfServiceDiaryStipend_GatesOnSingleUseSyncToken_RuleEligibility_AndAutoDisbursementThresholds` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAY-006 | 🟢 PASSED |
| `SelfServiceDiaryStipend_UsesServerRule_EnforcesIdempotency_AndRejectsClientAmount` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAY-006 | 🟢 PASSED |
| `SelfServiceDisburse_ReplayingSameIdempotencyKey_DeduplicatesPartialAndFullPayouts_AndIsolatesWallets` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAY-006 | 🟢 PASSED |
| `SelfServiceDisburse_TransfersAvailableBalanceToZero_AndEnforcesW9Gate` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAY-006 | 🟢 PASSED |
| `SelfServiceExpense_CompliantUnder100AutoApproves_AndPolicyBreachesHoldForReview` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAT-002, PRD-SYS-182 | 🟢 PASSED |
| `SelfServiceExpense_HoldsTokenReplayDuplicateReceiptDigestsBlurryScansAndManualEditsInPendingReview` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAT-002, PRD-SYS-182 | 🟢 PASSED |
| `SelfServiceExpense_ReplayingSameIdempotencyKey_ReturnsPriorResult_IsolatesAcrossWallets_AndValidatesLength` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAT-002, PRD-PAY-006 | 🟢 PASSED |
| `SelfServiceWallet_ReturnsLiveLedgerBalancesMaskedAccountsAndTransactions` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-PAY-006 | 🟢 PASSED |
| `UnassignedOrCrossSiteSubject_FailsClosedWith403AcrossSelfServiceRoutes_WithZeroMutations` | `Cadence.UnitTests.Payments.ParticipantSelfServiceAndOcrTests` | PRD-SYS-192 | 🟢 PASSED |
| `PngHighRatioZlibBombs_AcrossAllFourOcrAndExpenseRoutes_FailFastWithBoundedMemoryAndHoldInPendingReview` | `Cadence.UnitTests.Payments.ReceiptOcrPngQuotaTests` | PRD-PAT-002 | 🟢 PASSED |
| `PngQuotasAndPayloadBounds_AllowSmallHighRatioMetadataUnder16KiB_AndRejectMalformedOrderChunkFloodAndOver10MiBPayloads` | `Cadence.UnitTests.Payments.ReceiptOcrPngQuotaTests` | PRD-PAT-002 | 🟢 PASSED |
| `Approve_ALockedReport_Returns409` | `Cadence.UnitTests.Safety.DsurApprovalAuthorityTests` | PRD-PVG-004 | 🟢 PASSED |
| `Approve_WithTokenAndReason_SignsAsTheVerifiedCaller` | `Cadence.UnitTests.Safety.DsurApprovalAuthorityTests` | PRD-PVG-008 | 🟢 PASSED |
| `Approve_WithoutATokenForThisReport_Returns401ReauthenticationRequired` | `Cadence.UnitTests.Safety.DsurApprovalAuthorityTests` | PRD-PVG-008 | 🟢 PASSED |
| `Approve_WithoutTheApprovePermission_Returns403` | `Cadence.UnitTests.Safety.DsurApprovalAuthorityTests` | PRD-PVG-008 | 🟢 PASSED |
| `Approve_Twice_Returns409AndKeepsTheFirstSignature` | `Cadence.UnitTests.Safety.DsurCompilationTests` | PRD-PVG-004 | 🟢 PASSED |
| `Compile_CountsSeriousCasesAsSaesAndGroupsComparatorArmsOnce` | `Cadence.UnitTests.Safety.DsurCompilationTests` | PRD-PVG-004 | 🟢 PASSED |
| `Compile_PatientYearsAndMedDraCrossTabulation_MatchTheHandComputedFixture` | `Cadence.UnitTests.Safety.DsurCompilationTests` | PRD-PVG-004 | 🟢 PASSED |
| `Update_AfterApproval_Returns409AndChangesNothing` | `Cadence.UnitTests.Safety.DsurCompilationTests` | PRD-PVG-004 | 🟢 PASSED |
| `ApproveDsur_AppliesPart11SignatureBlock_AndLocksRecord` | `Cadence.UnitTests.Safety.DsurCompilerEngineTests` | PRD-PVG-008 | 🟢 PASSED |
| `ApproveDsur_WritesAuditEntryNamingTheCallerAndReason` | `Cadence.UnitTests.Safety.DsurCompilerEngineTests` | PRD-SYS-001 | 🟢 PASSED |
| `CompileDsur_CalculatesPatientYearsExposureAndMedDraCrossTabulation` | `Cadence.UnitTests.Safety.DsurCompilerEngineTests` | PRD-PVG-004 | 🟢 PASSED |
| `Endpoints_CompileAndApprove_ReturnCreatedAndOkWithValidSignature` | `Cadence.UnitTests.Safety.DsurCompilerEngineTests` | PRD-PVG-004 | 🟢 PASSED |
| `UpdateDsur_GivenLockedRecord_Returns409Conflict` | `Cadence.UnitTests.Safety.DsurCompilerEngineTests` | PRD-PVG-004 | 🟢 PASSED |
| `EverySafetyRoute_Refuses401Unsigned_And403WithoutThePermission` | `Cadence.UnitTests.Safety.SafetyRouteAuthorityTests` | PRD-SYS-192 | 🟢 PASSED |
| `PrivateKeyPem_IsRejectedInInteropVerificationConfig` | `Cadence.UnitTests.Security.DatabaseLockCertificateAndScopeHierarchyTests` | PRD-CDR-006 | 🟢 PASSED |
| `SignedCertificate_VerifiesOfflineWithPublicKeyOnly` | `Cadence.UnitTests.Security.DatabaseLockCertificateAndScopeHierarchyTests` | PRD-CDR-006 | 🟢 PASSED |
| `TamperedCertificateOrWrongStudyOrWrongTenantOrRevoked_FailsOfflineVerification` | `Cadence.UnitTests.Security.DatabaseLockCertificateAndScopeHierarchyTests` | PRD-CDR-006 | 🟢 PASSED |
| `AllProtectedStandaloneRoutes_ReturnProblemDetailsWithExplanation_On403Denial` | `Cadence.UnitTests.Security.RbacProblemDetailsTests` | PRD-SYS-192 | 🟢 PASSED |
| `ACallerHoldingTheRoutePermission_IsAdmitted` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | PRD-SYS-192 | 🟢 PASSED |
| `ACallerWithoutTheRoutePermission_IsRefusedBeforeTheHandlerRuns` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | PRD-SYS-192 | 🟢 PASSED |
| `AllExecutionMutatingRoutes_RequireChangeReasonHeaderFilter` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | SRS-SYS-005 | 🟢 PASSED |
| `EveryListedSignedInCallerRoute_StillExists` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | PRD-SYS-192 | 🟢 PASSED |
| `EveryRoute_DeclaresWhoMayCallIt` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | PRD-SYS-192 | 🟢 PASSED |
| `ExecutionMutatingRoutes_Return400BeforeHandler_WhenChangeReasonMissingOrUnderTenChars_AndDecodeRfc8187` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | PRD-SYS-001 | 🟢 PASSED |
| `NewlyGatedSignatureRoutes_CarryElectronicSignatureMetadata` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | SRS-SYS-005 | 🟢 PASSED |
| `NewlyGatedSignatureRoutes_Return401ReauthenticationRequired_WhenSigTokenMissingOrReplayed` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | PRD-SUB-005, SRS-SYS-005 | 🟢 PASSED |
| `StandaloneHandlers_ExecuteCrossTenantCrossStudyAndCrossSiteDenialProbes_WithoutShortCircuit` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | PRD-CRF-013, PRD-SYS-192 | 🟢 PASSED |
| `StandaloneRoutes_DeclareExplicitScopeMetadata_AndEnforceTenantStudyAndSiteAdmission` | `Cadence.UnitTests.Security.RouteAuthorizationTests` | PRD-CRF-013, PRD-SYS-192 | 🟢 PASSED |
| `EveryHostWithASignedRoute_RegistersADurableTokenUseStore` | `Cadence.UnitTests.Security.SigTokenUseStoreWiringTests` | SRS-SYS-005 | 🟢 PASSED |
| `StartupCheck_InProductionWithASignedRouteAndTheProcessLocalStore_RefusesToStart` | `Cadence.UnitTests.Security.SigTokenUseStoreWiringTests` | SRS-SYS-005 | 🟢 PASSED |
| `AuditLogEntryComputesDeterministicMerkleHashChainedToPredecessor` | `Cadence.UnitTests.SecurityAndDomainTests` | PRD-SYS-003 | 🟢 PASSED |
| `Comments_EnforceInternalSponsorIsolation_SitePostingGuard_AndPiiRejection` | `Cadence.UnitTests.Tickets.TicketEndpointsTests` | PRD-SYS-192, PRD-TCK-001 | 🟢 PASSED |
| `CreateAndListTickets_EnforcesChangeReasonScopeIsolationAndMerkleAuditChain` | `Cadence.UnitTests.Tickets.TicketEndpointsTests` | PRD-SYS-001, PRD-SYS-003, PRD-SYS-192 | 🟢 PASSED |
| `CreateAndListTickets_PreservesUnmangledEnrollmentSourceRoute_FiltersBySubjectId_AndRejectsInvalidSourceRoutes` | `Cadence.UnitTests.Tickets.TicketEndpointsTests` | PRD-TCK-001, PRD-TCK-002 | 🟢 PASSED |
| `CreateTicket_ContextualEscalationWithoutCrfForm_PreservesOverviewRoutingAndEcrfClinicalScope` | `Cadence.UnitTests.Tickets.TicketEndpointsTests` | PRD-TCK-001, PRD-TCK-002 | 🟢 PASSED |
| `CreateTicket_DeterministicallyRoutesAllSixQueuesAndComputesDualTargetSla` | `Cadence.UnitTests.Tickets.TicketEndpointsTests` | PRD-TCK-001, PRD-TCK-002 | 🟢 PASSED |
| `CreateTicket_RejectsDirectParticipantPiiAndWritesNothing` | `Cadence.UnitTests.Tickets.TicketEndpointsTests` | PRD-TCK-001 | 🟢 PASSED |
| `Transitions_Sign_AndAuditTrail_PauseSla_EnforceSingleUsePart11Token_AndLockSignedTicket` | `Cadence.UnitTests.Tickets.TicketEndpointsTests` | PRD-TCK-002, SRS-SYS-005 | 🟢 PASSED |
| `TrialCoordinator_EnforcesVerifiedTrialTenantWrites_SiteBoundReads_AndSponsorCommentAllowlist` | `Cadence.UnitTests.Tickets.TicketEndpointsTests` | PRD-SYS-192, PRD-TCK-001, PRD-TCK-002 | 🟢 PASSED |
| `auto-approves low-risk claim (<=$100), dispatches direct ACH reimbursement, and records lifetime reimbursements` | `apps/subject-portal/tests/expense-ocr-autodisburse.test.js` | PRD-PAT-002, PRD-SYS-182 | 🟢 PASSED |
| `extracts distinct transit, fuel, and meal receipt image contents without filename sniffing and writes Part 11 audit logs` | `apps/subject-portal/tests/expense-ocr-autodisburse.test.js` | PRD-PAT-002 | 🟢 PASSED |
| `renders live authenticated My Wallet view, extracts receipt OCR, and disburses available balance with duplicate-click guard` | `apps/subject-portal/tests/expense-ocr-autodisburse.test.js` | PRD-PAT-002, PRD-SYS-182 | 🟢 PASSED |
| `disables eCRF fieldset and blocks submission when isTrainingGated is true` | `apps/web/tests/components/CrcFormRenderer.spec.ts` | PRD-TRN-002 | 🟢 PASSED |
| `evaluates live edit checks in real-time displaying Warning and Discrepancy badges` | `apps/web/tests/components/CrcFormRenderer.spec.ts` | PRD-CRF-004 | 🟢 PASSED |
| `triggers explicit Re-Consent Gate blocking modal when subject has pending re-consent` | `apps/web/tests/components/CrcFormRenderer.spec.ts` | PRD-SUB-007 | 🟢 PASSED |
| `locks inputs, blocks submission, displays K-AUTH-6 explanation, and links to /training when can_record is false` | `apps/web/tests/components/EcrfFormPanel.spec.ts` | PRD-TRN-002 | 🟢 PASSED |
| `displays 'Approved' badge and signer metadata when fileRecord.approval_status is APPROVED` | `apps/web/tests/components/MediaPreviewModal_Approval.spec.ts` | PRD-DOC-003 | 🟢 PASSED |
| `invokes fileshareService.approveFile when ReAuthModal confirms and updates document state` | `apps/web/tests/components/MediaPreviewModal_Approval.spec.ts` | PRD-DOC-003 | 🟢 PASSED |
| `authors a protocol curriculum via POST /api/v1/training/curricula` | `apps/web/tests/components/ProtocolTrainingConsoleBatch.spec.ts` | PRD-TRN-001 | 🟢 PASSED |
| `scores quiz answers and executes Part 11 signature to file TMF 05.02.04 certificate and Kernel Qualification` | `apps/web/tests/components/ProtocolTrainingConsoleBatch.spec.ts` | PRD-TRN-001, PRD-TRN-004 | 🟢 PASSED |
| `emits confirm with entered credential and signing reason and clears buffer` | `apps/web/tests/components/ReAuthModal.spec.ts` | PRD-DOC-003 | 🟢 PASSED |
| `renders credential input, signing reasons, and filename context when isOpen is true` | `apps/web/tests/components/ReAuthModal.spec.ts` | PRD-DOC-003 | 🟢 PASSED |
| `01_protocol_designer_and_soa_matrix` | `apps/web/tests/e2e/suites/01_designer_suite.spec.ts` | PRD-SYS-050 | 🟢 PASSED |
| `02_crc_ecrf_data_capture_and_queries` | `apps/web/tests/e2e/suites/02_crc_ecrf_suite.spec.ts` | PRD-SYS-050 | 🟢 PASSED |
| `03_cra_ctms_and_ssu_monitoring` | `apps/web/tests/e2e/suites/03_cra_monitoring_suite.spec.ts` | PRD-SYS-050 | 🟢 PASSED |
| `04_data_manager_rules_coding_and_lakehouse` | `apps/web/tests/e2e/suites/04_data_manager_suite.spec.ts` | PRD-SYS-050 | 🟢 PASSED |
| `05_safety_pv_and_cec_adjudication` | `apps/web/tests/e2e/suites/05_safety_physician_suite.spec.ts` | PRD-SYS-050 | 🟢 PASSED |
| `06_advanced_imaging_devices_and_audit` | `apps/web/tests/e2e/suites/06_advanced_compliance_suite.spec.ts` | PRD-SYS-050 | 🟢 PASSED |
| `successfully issues card and reloads data` | `apps/web/tests/views/ParticipantWalletView.spec.ts` | PRD-SYS-182 | 🟢 PASSED |
| `masks routing identifiers and never renders raw routing numbers` | `apps/web/tests/views/ParticipantWalletView.spec.ts` | PRD-SYS-182 | 🟢 PASSED |
| `renders camelCase .NET wallet columns, balance inquiry, visit verification, claim review, payout, and ledger transactions without runtime errors` | `apps/web/tests/views/ParticipantWalletView.spec.ts` | PRD-SYS-182 | 🟢 PASSED |
| `uploads base64 receipt bytes to /api/v1/payments/participant/expenses/ocr-extract and populates extracted fields` | `apps/web/tests/views/ParticipantWalletView.spec.ts` | PRD-PAT-002 | 🟢 PASSED |
| `successfully verifies W9 form and refreshes state` | `apps/web/tests/views/ParticipantWalletView.spec.ts` | PRD-SYS-182 | 🟢 PASSED |

## 4. Performance Qualification (PQ) & Scenario Validation

Qualified Requirements: 59 of 196

## 5. Qualification Review & Authorization

```
Lead Systems Validation Engineer:   ___________________________   Date: _______________
Director of Clinical Quality Assurance: ___________________________   Date: _______________
```

---

## Integrity Stamp

- **Status:** Unsigned working copy, generated by `pnpm cadence gxp snapshot`. Not an electronic signature.
- **Content Hash (SHA-256):** 8700a7bc874037cd424ed2baef89415188e911a488861aa0fd2ef521ee508844
