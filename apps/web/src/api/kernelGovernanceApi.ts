import { buildMutationHeaders, buildSignedMutationHeaders } from "ui/transport";
import { createOpenApiClient, unwrapResponse } from "./client";
import type { components as CoreComponents } from "./generated/kernel";
import type { components, paths } from "./generated/kernel_governance";
import { kernelGovernanceArtifactsSlice } from "./kernel/governanceArtifacts";
import { unversioned } from "./kernel/shared";
import type { KernelLockMeaning, KernelProtocolVersion } from "./kernelApi";

type Schemas = components["schemas"];
type CoreSchemas = CoreComponents["schemas"];
const governanceClient = createOpenApiClient<paths>();
export type KernelArtifact = Schemas["Kernel_KernelArtifactResponse"];
export type KernelArtifactReviewAttestation =
  CoreSchemas["Kernel_KernelArtifactReviewAttestationResponse"];
export type KernelProtocolApprovalReadiness =
  Schemas["Kernel_KernelProtocolApprovalReadinessResponse"];
export type KernelEffectivity = Schemas["Kernel_KernelEffectivityResponse"];
export type KernelEffectiveVersion =
  Schemas["Kernel_KernelEffectiveVersionResponse"];
export type KernelStudySite = Schemas["Kernel_KernelStudySiteResponse"];
export type KernelAmendmentClassification =
  "Substantial" | "NonSubstantial" | "UrgentSafetyMeasure";
export type KernelTransitionPolicy =
  "NewParticipantsOnly" | "RequiresReconsent" | "Automatic" | "ByCohort";
/** Gateway step-up semantic action for `POST /api/v1/kernel/protocol-versions/{versionRef}/approve`. */
export const PROTOCOL_APPROVE_SEMANTIC_ACTION =
  "kernel.protocol_version.approve";
/** Gateway step-up semantic action for `POST /api/v1/kernel/protocol-versions/{versionRef}/withdraw`. */
export const PROTOCOL_WITHDRAW_SEMANTIC_ACTION =
  "kernel.protocol_version.withdraw";
/** Gateway step-up semantic action for `POST /api/v1/kernel/artifact-versions/{artifactVersionRef}/review`. */
export const ARTIFACT_VERSION_REVIEW_SEMANTIC_ACTION =
  "kernel.artifact_version.review";
/** Gateway step-up target URL for `POST /api/v1/kernel/protocol-versions/{versionRef}/approve`. */
export function protocolVersionApproveAction(versionRef: string): string {
  return `/api/v1/kernel/protocol-versions/${unversioned(versionRef)}/approve`;
}

/** Gateway step-up target URL for `POST /api/v1/kernel/protocol-versions/{versionRef}/withdraw`. */
export function protocolVersionWithdrawAction(versionRef: string): string {
  return `/api/v1/kernel/protocol-versions/${unversioned(versionRef)}/withdraw`;
}

/** Gateway step-up target URL for `POST /api/v1/kernel/artifact-versions/{artifactVersionRef}/review`. */
export function artifactVersionReviewAction(
  artifactVersionRef: string
): string {
  return `/api/v1/kernel/artifact-versions/${unversioned(artifactVersionRef)}/review`;
}

export interface KernelForkProtocolVersionInput {
  parentVersionRef: string;
  intent: string;
  rationale: string;
  classification?: KernelAmendmentClassification | string | null;
  summaryOfChanges?: string | null;
  impactedElements?: string[] | null;
  transitionPolicy?: KernelTransitionPolicy | string | null;
  protocolVersionId?: string | null;
  reason: string;
  idempotencyKey: string;
}

export interface KernelProtocolLifecycleRequest {
  versionRef: string;
  reason: string;
  idempotencyKey: string;
}

export interface KernelApproveProtocolVersionInput {
  versionRef: string;
  meaning?: KernelLockMeaning;
  expectedContentHash?: string | null;
  attestationId?: string | null;
  reviewAttestationRef?: string | null;
  sigToken: string;
  reason: string;
  idempotencyKey: string;
}

export interface KernelWithdrawProtocolVersionInput {
  versionRef: string;
  meaning?: "Withdrawn" | string;
  expectedContentHash?: string | null;
  attestationId?: string | null;
  sigToken: string;
  reason: string;
  idempotencyKey: string;
}

export interface KernelReviewArtifactVersionInput {
  artifactVersionRef: string;
  meaning?: "Reviewed" | string;
  expectedContentHash?: string | null;
  attestationId?: string | null;
  sigToken: string;
  reason: string;
  idempotencyKey: string;
}

export interface KernelSaveSimulationReportInput {
  studyRef: string;
  title: string;
  result: CoreSchemas["Kernel_KernelSimulationResponse"];
  artifactId?: string | null;
  artifactVersionId?: string | null;
  reason: string;
  idempotencyKey: string;
}

export interface KernelRegisterArtifactInput {
  studyRef: string;
  kind: string;
  title: string;
  contentHash: string;
  mediaType?: string | null;
  sizeBytes?: number;
  byteLength?: number;
  storageRef?: string | null;
  storageKey?: string | null;
  artifactId?: string | null;
  artifactVersionId?: string | null;
  reason: string;
  idempotencyKey: string;
}

export interface KernelDeclareEffectivityInput {
  versionRef: string;
  scopeLevel?: "Study" | "Country" | "StudySite" | string;
  country?: string | null;
  studySiteRef?: string | null;
  declaredAt?: string | null;
  effectivityId?: string | null;
  reason: string;
  idempotencyKey: string;
}

export interface KernelChangeEffectivityStatusInput {
  effectivityRef: string;
  status: string;
  effectiveAt?: string | null;
  evidenceRefs?: string[];
  reason: string;
  idempotencyKey: string;
}

export interface KernelLinkStudySiteInput {
  studyRef: string;
  siteCode: string;
  siteName?: string | null;
  country?: string | null;
  institutionRef?: string | null;
  siteId?: string | null;
  studySiteId?: string | null;
  reason: string;
  idempotencyKey: string;
}

export interface KernelActivateStudySiteInput {
  studySiteRef: string;
  reason: string;
  idempotencyKey: string;
}

/**
 * Route-scoped kernel client for protocol governance, evidence artifacts, bitemporal effectivities, and study-site
 * activation (ADR-2606). Separated from `kernelApi` so lazy Design/Startup views do not add governance endpoints to
 * the `index.html` cold-boot bundle.
 */
export const kernelGovernanceApi = {
  /** Forks a Draft protocol amendment version from an Approved parent protocol version (K-PROT-2). */
  forkProtocolVersion({
    parentVersionRef,
    intent,
    rationale,
    classification = "Substantial",
    summaryOfChanges,
    impactedElements,
    transitionPolicy = "RequiresReconsent",
    protocolVersionId,
    reason,
    idempotencyKey,
  }: KernelForkProtocolVersionInput): Promise<KernelProtocolVersion> {
    return unwrapResponse(
      governanceClient.POST(
        "/api/v1/kernel/protocol-versions/{versionRef}/fork",
        {
          params: { path: { versionRef: unversioned(parentVersionRef) } },
          body: {
            intent,
            rationale,
            classification,
            summary_of_changes: summaryOfChanges ?? null,
            impacted_elements: impactedElements ?? [],
            transition_policy: transitionPolicy,
            ...(protocolVersionId
              ? { protocol_version_id: protocolVersionId }
              : {}),
          },
          headers: buildMutationHeaders(reason, idempotencyKey),
        }
      )
    );
  },

  /** Queries approval readiness for a protocol version before consuming a single-use X-Sig-Token (K-PROT-2, K-SIM-5). */
  getProtocolApprovalReadiness(
    versionRef: string
  ): Promise<KernelProtocolApprovalReadiness> {
    return unwrapResponse(
      governanceClient.GET(
        "/api/v1/kernel/protocol-versions/{versionRef}/approval-readiness",
        {
          params: { path: { versionRef: unversioned(versionRef) } },
        }
      )
    );
  },

  /** Submits a Draft protocol version for review, freezing its design and computing its content hash. */
  submitProtocolVersionForReview({
    versionRef,
    reason,
    idempotencyKey,
  }: KernelProtocolLifecycleRequest): Promise<KernelProtocolVersion> {
    return unwrapResponse(
      governanceClient.POST(
        "/api/v1/kernel/protocol-versions/{versionRef}/submit-for-review",
        {
          params: { path: { versionRef: unversioned(versionRef) } },
          headers: buildMutationHeaders(reason, idempotencyKey),
        }
      )
    );
  },

  /** Returns an InReview protocol version back to Draft so its design can be revised. */
  returnProtocolVersionToDraft({
    versionRef,
    reason,
    idempotencyKey,
  }: KernelProtocolLifecycleRequest): Promise<KernelProtocolVersion> {
    return unwrapResponse(
      governanceClient.POST(
        "/api/v1/kernel/protocol-versions/{versionRef}/return-to-draft",
        {
          params: { path: { versionRef: unversioned(versionRef) } },
          headers: buildMutationHeaders(reason, idempotencyKey),
        }
      )
    );
  },

  /** Approves an InReview protocol version with a 21 CFR Part 11 step-up signature bound to its frozen content hash. */
  approveProtocolVersion({
    versionRef,
    meaning = "Approved",
    expectedContentHash,
    attestationId,
    reviewAttestationRef,
    sigToken,
    reason,
    idempotencyKey,
  }: KernelApproveProtocolVersionInput): Promise<KernelProtocolVersion> {
    return unwrapResponse(
      governanceClient.POST(
        "/api/v1/kernel/protocol-versions/{versionRef}/approve",
        {
          params: { path: { versionRef: unversioned(versionRef) } },
          body: {
            meaning,
            ...(expectedContentHash
              ? { expected_content_hash: expectedContentHash }
              : {}),
            ...(attestationId ? { attestation_id: attestationId } : {}),
            ...(reviewAttestationRef
              ? { review_attestation_ref: reviewAttestationRef }
              : {}),
          },
          headers: buildSignedMutationHeaders(reason, idempotencyKey, sigToken),
        }
      )
    );
  },

  /** Withdraws an InReview or Approved protocol version with a 21 CFR Part 11 Withdrawn signature (K-PROT-2). */
  withdrawProtocolVersion({
    versionRef,
    meaning = "Withdrawn",
    expectedContentHash,
    attestationId,
    sigToken,
    reason,
    idempotencyKey,
  }: KernelWithdrawProtocolVersionInput): Promise<KernelProtocolVersion> {
    return unwrapResponse(
      governanceClient.POST(
        "/api/v1/kernel/protocol-versions/{versionRef}/withdraw",
        {
          params: { path: { versionRef: unversioned(versionRef) } },
          body: {
            meaning,
            ...(expectedContentHash
              ? { expected_content_hash: expectedContentHash }
              : {}),
            ...(attestationId ? { attestation_id: attestationId } : {}),
          },
          headers: buildSignedMutationHeaders(reason, idempotencyKey, sigToken),
        }
      )
    );
  },

  ...kernelGovernanceArtifactsSlice,
};
