import { computed, type Ref } from "vue";
import { useMutation, useQuery } from "@tanstack/vue-query";
import {
  atlasApi,
  type ActivateAtlasSiteInput,
  type AtlasDoaMutationInput,
  type AtlasOperationEnvelopeResponse,
  type CertifySiteGreenlightInput,
  type ComplianceStatusResponse,
  type DoaPropagationReceipt,
  type EvaluateSiteGreenlightInput,
  type SiteGreenlightStatus,
} from "../../api/atlasApi";
import { ATLAS_QUERY_KEY_PREFIX, atlasQueryClient } from "./queryClient";

export function useAtlasSiteGreenlightQuery(
  studyKey: Ref<string | null>,
  siteKey: Ref<string | null>
) {
  return useQuery<SiteGreenlightStatus>(
    {
      queryKey: computed(() => [
        ATLAS_QUERY_KEY_PREFIX,
        "greenlight",
        studyKey.value ?? "",
        siteKey.value ?? "",
      ]),
      enabled: computed(
        () => Boolean(studyKey.value?.trim()) && Boolean(siteKey.value?.trim())
      ),
      queryFn: () => {
        if (!studyKey.value?.trim() || !siteKey.value?.trim()) {
          throw new Error(
            "Study key and site key are required to load greenlight status."
          );
        }
        return atlasApi.getSiteGreenlight(studyKey.value, siteKey.value);
      },
    },
    atlasQueryClient
  );
}

export function useEvaluateSiteGreenlightMutation() {
  return useMutation<SiteGreenlightStatus, Error, EvaluateSiteGreenlightInput>(
    {
      mutationFn: (input) => atlasApi.evaluateSiteGreenlight(input),
      onSuccess: (_data, variables) => {
        void atlasQueryClient.invalidateQueries({
          queryKey: [
            ATLAS_QUERY_KEY_PREFIX,
            "greenlight",
            variables.studyKey.trim(),
            variables.siteKey.trim(),
          ],
        });
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "compliance"],
        });
      },
    },
    atlasQueryClient
  );
}

export function useCertifySiteGreenlightMutation() {
  return useMutation<SiteGreenlightStatus, Error, CertifySiteGreenlightInput>(
    {
      mutationFn: (input) => atlasApi.certifySiteGreenlight(input),
      onSuccess: (_data, variables) => {
        void atlasQueryClient.invalidateQueries({
          queryKey: [
            ATLAS_QUERY_KEY_PREFIX,
            "greenlight",
            variables.studyKey.trim(),
            variables.siteKey.trim(),
          ],
        });
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "compliance"],
        });
      },
    },
    atlasQueryClient
  );
}

export function useAtlasSiteComplianceStatusQuery(
  siteId: Ref<string | null>,
  studyId: Ref<string | null>,
  milestone?: Ref<string | null>
) {
  return useQuery<ComplianceStatusResponse>(
    {
      queryKey: computed(() => [
        ATLAS_QUERY_KEY_PREFIX,
        "compliance",
        siteId.value ?? "",
        studyId.value ?? "",
        milestone?.value ?? "",
      ]),
      enabled: computed(
        () => Boolean(siteId.value?.trim()) && Boolean(studyId.value?.trim())
      ),
      queryFn: () => {
        if (!siteId.value?.trim() || !studyId.value?.trim()) {
          throw new Error(
            "Site ID and study ID are required to load compliance status."
          );
        }
        return atlasApi.getSiteComplianceStatus(siteId.value, {
          studyId: studyId.value,
          milestone: milestone?.value || undefined,
        });
      },
    },
    atlasQueryClient
  );
}

export function useActivateSiteMutation() {
  return useMutation<
    AtlasOperationEnvelopeResponse,
    Error,
    ActivateAtlasSiteInput
  >(
    {
      mutationFn: (input) => atlasApi.activateSite(input),
      onSuccess: () => {
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "compliance"],
        });
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "greenlight"],
        });
      },
    },
    atlasQueryClient
  );
}

export function useAtlasDelegationsQuery(
  studyKey: Ref<string | null>,
  siteKey: Ref<string | null>
) {
  return useQuery<DoaPropagationReceipt[]>(
    {
      queryKey: computed(() => [
        ATLAS_QUERY_KEY_PREFIX,
        "delegation",
        studyKey.value ?? "",
        siteKey.value ?? "",
      ]),
      enabled: computed(
        () => Boolean(studyKey.value?.trim()) && Boolean(siteKey.value?.trim())
      ),
      queryFn: () => {
        if (!studyKey.value?.trim() || !siteKey.value?.trim()) {
          throw new Error(
            "Study key and site key are required to load delegations."
          );
        }
        return atlasApi.listDelegations(studyKey.value, siteKey.value);
      },
    },
    atlasQueryClient
  );
}

export function useGrantDelegationMutation() {
  return useMutation<DoaPropagationReceipt, Error, AtlasDoaMutationInput>(
    {
      mutationFn: (input) => atlasApi.grantDelegation(input),
      onSuccess: (_data, variables) => {
        void atlasQueryClient.invalidateQueries({
          queryKey: [
            ATLAS_QUERY_KEY_PREFIX,
            "delegation",
            variables.studyKey.trim(),
            variables.siteKey.trim(),
          ],
        });
      },
    },
    atlasQueryClient
  );
}

export function useRevokeDelegationMutation() {
  return useMutation<DoaPropagationReceipt, Error, AtlasDoaMutationInput>(
    {
      mutationFn: (input) => atlasApi.revokeDelegation(input),
      onSuccess: (_data, variables) => {
        void atlasQueryClient.invalidateQueries({
          queryKey: [
            ATLAS_QUERY_KEY_PREFIX,
            "delegation",
            variables.studyKey.trim(),
            variables.siteKey.trim(),
          ],
        });
      },
    },
    atlasQueryClient
  );
}
