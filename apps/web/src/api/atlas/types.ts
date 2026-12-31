import type { components } from "../generated/atlas";

export type SiteGreenlightRequest =
  components["schemas"]["Platform_SiteGreenlightRequest"];
export type SiteGreenlightStatus =
  components["schemas"]["Platform_SiteGreenlightStatus"];
export type DoaAssignmentRequest =
  components["schemas"]["Platform_DoaAssignmentRequest"];
export type DoaRevocationRequest =
  components["schemas"]["Platform_DoaRevocationRequest"];
export type DoaPropagationReceipt =
  components["schemas"]["Platform_DoaPropagationReceipt"];
export type MonitoringVisitRequest =
  components["schemas"]["Platform_MonitoringVisitRequest"];
export type MonitoringVisitSummary =
  components["schemas"]["Platform_MonitoringVisitSummary"];
export type FileMonitoringReportRequest =
  components["schemas"]["Platform_FileMonitoringReportRequest"];
export type FileEssentialDocumentBody =
  components["schemas"]["Platform_FileEssentialDocumentBody"];
export type EssentialDocumentDescriptor =
  components["schemas"]["Platform_EssentialDocumentDescriptor"];
export type AtlasFilingCompletenessReport =
  components["schemas"]["Platform_AtlasFilingCompletenessReport"];
export type AtlasArtifactCompletenessItem =
  components["schemas"]["Platform_AtlasArtifactCompletenessItem"];
export type EssentialDocumentSignatureEvidence =
  components["schemas"]["Platform_EssentialDocumentSignatureEvidence"];
export type ComplianceStatusResponse =
  components["schemas"]["Platform_ComplianceStatusResponse"];
export type AtlasOperationEnvelopeResponse =
  components["schemas"]["Platform_AtlasOperationEnvelopeResponse"];

export interface EvaluateSiteGreenlightInput {
  tenantKey: string;
  studyKey: string;
  siteKey: string;
  countryCode: string;
  regulatoryApproved: boolean;
  contractExecuted: boolean;
  essentialDocumentsFiled: boolean;
  staffDelegated: boolean;
  trainingComplete: boolean;
  supplyReady: boolean;
  reasonForChange: string;
  studyCode?: string | null;
  siteCode?: string | null;
  isOverridden?: boolean;
  overrideJustification?: string | null;
  expectedReadinessRevision?: string | null;
  idempotencyKey?: string;
}

export interface CertifySiteGreenlightInput extends EvaluateSiteGreenlightInput {
  expectedReadinessRevision: string;
  sigToken: string;
}

export interface AtlasDoaMutationInput {
  tenantKey: string;
  studyKey: string;
  siteKey: string;
  assigneeActorId: string;
  capability: string;
  scopeKey?: string | null;
  signerDisplayName: string;
  signingIntent: string;
  reasonForChange: string;
  sigToken: string;
  signatureTokenId?: string | null;
  idempotencyKey?: string;
}

export interface ScheduleAtlasMonitoringVisitInput {
  tenantKey: string;
  studyKey: string;
  siteKey: string;
  visitType: string;
  monitorActorId: string;
  scheduledDateUtc: string;
  findings?: string[] | null;
  reasonForChange: string;
  idempotencyKey?: string;
}

export interface FileAtlasMonitoringReportInput {
  visitId: string;
  studyKey?: string;
  findings: string[];
  reasonForChange: string;
  sigToken: string;
  expectedVersionIndex?: number | null;
  idempotencyKey?: string;
}

export interface FileAtlasEssentialDocumentInput {
  studyKey: string;
  siteKey: string;
  tmfZoneCode: string;
  title: string;
  fileName: string;
  contentType: string;
  contentBase64: string;
  reasonForChange: string;
  status?: string | null;
  signer?: string | null;
  signedAtUtc?: string | null;
  signatureReceiptId?: string | null;
  signatureManifestation?: string | null;
  idempotencyKey?: string;
  sigToken?: string;
}

export interface AtlasDocumentCompletenessQueryOptions {
  siteKey?: string;
  expectedArtifactCodes?: string[];
  cutoffUtc?: string;
}

export interface AtlasEtmfCompletenessWebhookInput {
  studyKey: string;
  siteKey?: string | null;
  milestone: string;
  isComplete: boolean;
  missingArtifacts?: string[];
  reasonForChange: string;
  idempotencyKey?: string;
}

export interface AtlasEtmfBatchSiteItem {
  site_key: string;
  is_complete: boolean;
  missing_artifacts?: string[];
}

export interface AtlasEtmfCompletenessBatchWebhookInput {
  studyKey: string;
  milestone: string;
  sites: AtlasEtmfBatchSiteItem[];
  reasonForChange: string;
  idempotencyKey?: string;
}

export interface ActivateAtlasSiteInput {
  siteId: string;
  studyId: string;
  reasonForChange: string;
  idempotencyKey?: string;
  sigToken?: string;
}

export interface AtlasSiteComplianceQueryOptions {
  studyId?: string;
  studyKey?: string;
  milestone?: string;
  validAt?: string;
  knownAt?: string;
}
