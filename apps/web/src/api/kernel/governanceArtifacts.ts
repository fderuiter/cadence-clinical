import { buildMutationHeaders, buildSignedMutationHeaders } from "ui";
import { unwrapResponse } from "../client";
import { kernelClient } from "./client";
import { unversioned } from "./shared";
import type {
  KernelActivateStudySiteInput,
  KernelArtifact,
  KernelArtifactReviewAttestation,
  KernelChangeEffectivityStatusInput,
  KernelDeclareEffectivityInput,
  KernelEffectivity,
  KernelLinkStudySiteInput,
  KernelRegisterArtifactInput,
  KernelReviewArtifactVersionInput,
  KernelSaveSimulationReportInput,
  KernelStudySite,
} from "../kernelGovernanceApi";

/**
 * Evidence artifacts, bitemporal protocol effectivities, and study-site activation slice
 * co-located with `kernelGovernanceApi.ts` to keep governance modules below 500 non-empty lines.
 */
export const kernelGovernanceArtifactsSlice = {
  /** Saves an unmasked SimulationResult as an attestable SimulationReport artifact version (K-SIM-5). */
  saveSimulationReport({
    studyRef,
    title,
    result,
    artifactId,
    artifactVersionId,
    reason,
    idempotencyKey,
  }: KernelSaveSimulationReportInput): Promise<KernelArtifact> {
    return unwrapResponse(
      kernelClient.POST(
        "/api/v1/kernel/studies/{studyRef}/simulation-reports",
        {
          params: { path: { studyRef: unversioned(studyRef) } },
          body: {
            title,
            result,
            ...(artifactId ? { artifact_id: artifactId } : {}),
            ...(artifactVersionId
              ? { artifact_version_id: artifactVersionId }
              : {}),
          },
          headers: buildMutationHeaders(reason, idempotencyKey),
        }
      )
    );
  },

  /** Signs a 21 CFR Part 11 Reviewed attestation over an immutable ArtifactVersion such as a SimulationReport (K-SIM-5). */
  reviewArtifactVersion({
    artifactVersionRef,
    meaning = "Reviewed",
    expectedContentHash,
    attestationId,
    sigToken,
    reason,
    idempotencyKey,
  }: KernelReviewArtifactVersionInput): Promise<KernelArtifactReviewAttestation> {
    return unwrapResponse(
      kernelClient.POST(
        "/api/v1/kernel/artifact-versions/{artifactVersionRef}/review",
        {
          params: {
            path: { artifactVersionRef: unversioned(artifactVersionRef) },
          },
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

  /** Lists evidence artifacts registered for a study, newest first. */
  listStudyArtifacts(studyRef: string): Promise<KernelArtifact[]> {
    return unwrapResponse(
      kernelClient.GET("/api/v1/kernel/studies/{studyRef}/artifacts", {
        params: { path: { studyRef: unversioned(studyRef) } },
      })
    );
  },

  /** Registers an immutable evidence artifact version (e.g. EthicsApproval, RegulatoryApproval, CtaAcknowledgement). */
  registerStudyArtifact({
    studyRef,
    kind,
    title,
    contentHash,
    mediaType,
    sizeBytes,
    byteLength,
    storageRef,
    storageKey,
    artifactId,
    artifactVersionId,
    reason,
    idempotencyKey,
  }: KernelRegisterArtifactInput): Promise<KernelArtifact> {
    const resolvedSizeBytes = Math.max(1, sizeBytes ?? byteLength ?? 1);
    const resolvedMediaType =
      (mediaType ?? "application/pdf").trim().toLowerCase() ||
      "application/pdf";
    const resolvedStorageRef =
      (storageRef ?? storageKey ?? "").trim() ||
      `urn:cadence:artifact:${idempotencyKey}`;
    return unwrapResponse(
      kernelClient.POST("/api/v1/kernel/studies/{studyRef}/artifacts", {
        params: { path: { studyRef: unversioned(studyRef) } },
        body: {
          kind,
          title,
          content_hash: contentHash,
          media_type: resolvedMediaType,
          size_bytes: resolvedSizeBytes,
          storage_ref: resolvedStorageRef,
          artifact_id: artifactId ?? null,
          artifact_version_id: artifactVersionId ?? null,
        },
        headers: buildMutationHeaders(reason, idempotencyKey),
      })
    );
  },

  /** Lists bitemporal protocol-version effectivities declared for a study. */
  listStudyEffectivities(studyRef: string): Promise<KernelEffectivity[]> {
    return unwrapResponse(
      kernelClient.GET("/api/v1/kernel/studies/{studyRef}/effectivities", {
        params: { path: { studyRef: unversioned(studyRef) } },
      })
    );
  },

  /** Declares a Pending protocol-version effectivity for a study, country, or study site. */
  declareProtocolEffectivity({
    versionRef,
    scopeLevel = "Study",
    country,
    studySiteRef,
    declaredAt,
    effectivityId,
    reason,
    idempotencyKey,
  }: KernelDeclareEffectivityInput): Promise<KernelEffectivity> {
    return unwrapResponse(
      kernelClient.POST(
        "/api/v1/kernel/protocol-versions/{versionRef}/effectivities",
        {
          params: { path: { versionRef: unversioned(versionRef) } },
          body: {
            scope_level: scopeLevel,
            country: country ?? null,
            study_site_ref: studySiteRef ? unversioned(studySiteRef) : null,
            declared_at: declaredAt ?? null,
            effectivity_id: effectivityId ?? null,
          },
          headers: buildMutationHeaders(reason, idempotencyKey),
        }
      )
    );
  },

  /** Transitions an effectivity's status (e.g. Pending -> Effective) with supporting approval artifact evidence. */
  changeEffectivityStatus({
    effectivityRef,
    status,
    effectiveAt,
    evidenceRefs,
    reason,
    idempotencyKey,
  }: KernelChangeEffectivityStatusInput): Promise<KernelEffectivity> {
    return unwrapResponse(
      kernelClient.POST(
        "/api/v1/kernel/effectivities/{effectivityRef}/status",
        {
          params: { path: { effectivityRef: unversioned(effectivityRef) } },
          body: {
            status,
            effective_at: effectiveAt ?? null,
            evidence_artifact_version_refs: (evidenceRefs ?? []).map((ref) =>
              unversioned(ref)
            ),
          },
          headers: buildMutationHeaders(reason, idempotencyKey),
        }
      )
    );
  },

  /** Lists study sites linked to a study in the kernel together with their active governing protocol versions. */
  listStudySites(
    studyRef: string,
    query: { validAt?: string; knownAt?: string } = {}
  ): Promise<KernelStudySite[]> {
    return unwrapResponse(
      kernelClient.GET("/api/v1/kernel/studies/{studyRef}/sites", {
        params: {
          path: { studyRef: unversioned(studyRef) },
          query: {
            valid_at: query.validAt || undefined,
            known_at: query.knownAt || undefined,
          },
        },
      })
    );
  },

  /** Registers/links a site to a study in the kernel (Selected status). */
  linkStudySite({
    studyRef,
    siteCode,
    siteName,
    country,
    institutionRef,
    siteId,
    studySiteId,
    reason,
    idempotencyKey,
  }: KernelLinkStudySiteInput): Promise<KernelStudySite> {
    return unwrapResponse(
      kernelClient.POST("/api/v1/kernel/studies/{studyRef}/sites", {
        params: { path: { studyRef: unversioned(studyRef) } },
        body: {
          site_code: siteCode,
          site_name: siteName ?? null,
          country: country ?? null,
          institution_ref: institutionRef ? unversioned(institutionRef) : null,
          site_id: siteId ?? null,
          study_site_id: studySiteId ?? null,
        },
        headers: buildMutationHeaders(reason, idempotencyKey),
      })
    );
  },

  /** Activates a linked study site in the kernel once at least one Approved protocol version is Effective for it. */
  activateStudySite({
    studySiteRef,
    reason,
    idempotencyKey,
  }: KernelActivateStudySiteInput): Promise<KernelStudySite> {
    return unwrapResponse(
      kernelClient.POST("/api/v1/kernel/study-sites/{studySiteRef}/activate", {
        params: { path: { studySiteRef: unversioned(studySiteRef) } },
        headers: buildMutationHeaders(reason, idempotencyKey),
      })
    );
  },
};
