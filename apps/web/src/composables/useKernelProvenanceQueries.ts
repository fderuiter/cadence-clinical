import { computed, ref, type Ref } from "vue";
import { useMutation, useQuery } from "@tanstack/vue-query";
import {
  kernelAuditProvenanceApi,
  type KernelAuditCheckpoint,
  type KernelAuditCheckpointVerification,
  type KernelDispositionDecision,
  type KernelLegalHold,
  type KernelPlaceLegalHoldInput,
  type KernelReleaseLegalHoldInput,
  type KernelVerifyAuditCheckpointInput,
  type LegalHoldCapabilityStatus,
} from "../api/kernel/auditProvenance";
import {
  AUDITOR_QUERY_KEY_PREFIX,
  auditorQueryClient,
} from "./useAuditorQueries";

export { triggerBrowserDownload } from "../api/kernel/shared";
export {
  CAPABILITY_LEGAL_HOLD_PLACE,
  CAPABILITY_LEGAL_HOLD_RELEASE,
  createLegalHoldIdempotencyKey,
  formatKernelProvenanceError,
  getKernelErrorStatus,
  kernelAuditProvenanceApi,
  LEGAL_HOLD_SCOPES,
  MAX_CHECKPOINT_VERIFY_BYTES,
  MAX_CHECKPOINT_VERIFY_ENTRIES,
  validateCheckpointVerifyPayload,
  VERIFICATION_SCOPE_CALLER,
  VERIFICATION_SCOPE_HOST,
  type CheckpointVerifyPreflightResult,
  type KernelAuditCheckpoint,
  type KernelAuditCheckpointVerification,
  type KernelAuditEvidenceEntry,
  type KernelDispositionDecision,
  type KernelLegalHold,
  type KernelPlaceLegalHoldInput,
  type KernelReleaseLegalHoldInput,
  type KernelVerifyAuditCheckpointInput,
  type KernelVerifyAuditCheckpointRequest,
  type LegalHoldCapabilityStatus,
  type LegalHoldScope,
} from "../api/kernel/auditProvenance";

export const KERNEL_PROVENANCE_QUERY_KEYS = {
  latestCheckpoint: [
    AUDITOR_QUERY_KEY_PREFIX,
    "kernel-audit-checkpoint-latest",
  ] as const,
  legalHolds: (includeReleased: boolean) =>
    [AUDITOR_QUERY_KEY_PREFIX, "kernel-legal-holds", includeReleased] as const,
  legalHoldsAll: [AUDITOR_QUERY_KEY_PREFIX, "kernel-legal-holds"] as const,
  dispositionDecisions: [
    AUDITOR_QUERY_KEY_PREFIX,
    "kernel-disposition-decisions",
  ] as const,
  legalHoldCapabilities: (resource: string) =>
    [
      AUDITOR_QUERY_KEY_PREFIX,
      "kernel-legal-hold-capabilities",
      resource,
    ] as const,
};

export function useLatestAuditCheckpointQuery(
  enabled: Ref<boolean> = ref(true)
) {
  return useQuery<KernelAuditCheckpoint>(
    {
      queryKey: KERNEL_PROVENANCE_QUERY_KEYS.latestCheckpoint,
      enabled,
      queryFn: () => kernelAuditProvenanceApi.getLatestAuditCheckpoint(),
    },
    auditorQueryClient
  );
}

export function useVerifyAuditCheckpointMutation() {
  return useMutation<
    KernelAuditCheckpointVerification,
    Error,
    KernelVerifyAuditCheckpointInput
  >(
    {
      mutationFn: (input) =>
        kernelAuditProvenanceApi.verifyAuditCheckpoint(input),
    },
    auditorQueryClient
  );
}

export function useLegalHoldsQuery(
  includeReleased: Ref<boolean>,
  enabled: Ref<boolean> = ref(true)
) {
  return useQuery<KernelLegalHold[]>(
    {
      queryKey: computed(() =>
        KERNEL_PROVENANCE_QUERY_KEYS.legalHolds(includeReleased.value)
      ),
      enabled,
      queryFn: () =>
        kernelAuditProvenanceApi.listLegalHolds(includeReleased.value),
    },
    auditorQueryClient
  );
}

export function useDispositionDecisionsQuery(
  enabled: Ref<boolean> = ref(true)
) {
  return useQuery<KernelDispositionDecision[]>(
    {
      queryKey: KERNEL_PROVENANCE_QUERY_KEYS.dispositionDecisions,
      enabled,
      queryFn: () => kernelAuditProvenanceApi.listDispositionDecisions(),
    },
    auditorQueryClient
  );
}

export function useLegalHoldCapabilitiesQuery(
  resource: Ref<string> = ref("tenant:current"),
  enabled: Ref<boolean> = ref(true)
) {
  return useQuery<LegalHoldCapabilityStatus>(
    {
      queryKey: computed(() =>
        KERNEL_PROVENANCE_QUERY_KEYS.legalHoldCapabilities(resource.value)
      ),
      enabled,
      queryFn: () =>
        kernelAuditProvenanceApi.checkLegalHoldCapabilities(resource.value),
      staleTime: 30_000,
    },
    auditorQueryClient
  );
}

export function usePlaceLegalHoldMutation() {
  return useMutation<KernelLegalHold, Error, KernelPlaceLegalHoldInput>(
    {
      mutationFn: (input) => kernelAuditProvenanceApi.placeLegalHold(input),
      onSuccess: () => {
        auditorQueryClient.invalidateQueries({
          queryKey: KERNEL_PROVENANCE_QUERY_KEYS.legalHoldsAll,
        });
        auditorQueryClient.invalidateQueries({
          queryKey: KERNEL_PROVENANCE_QUERY_KEYS.dispositionDecisions,
        });
      },
    },
    auditorQueryClient
  );
}

export function useReleaseLegalHoldMutation() {
  return useMutation<KernelLegalHold, Error, KernelReleaseLegalHoldInput>(
    {
      mutationFn: (input) => kernelAuditProvenanceApi.releaseLegalHold(input),
      onSuccess: () => {
        auditorQueryClient.invalidateQueries({
          queryKey: KERNEL_PROVENANCE_QUERY_KEYS.legalHoldsAll,
        });
        auditorQueryClient.invalidateQueries({
          queryKey: KERNEL_PROVENANCE_QUERY_KEYS.dispositionDecisions,
        });
      },
    },
    auditorQueryClient
  );
}
