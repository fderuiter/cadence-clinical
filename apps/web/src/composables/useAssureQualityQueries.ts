import { computed, type Ref } from "vue";
import { QueryClient, useMutation, useQuery } from "@tanstack/vue-query";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";
import {
  assureQualityApi,
  type AssembleAssureInspectionBinderInput,
  type AssureCapaSummary,
  type CloseAssureCapaInput,
  type CtqFactorSummary,
  type EvaluateLockReadinessInput,
  type InspectionBinderSummary,
  type LockReadinessSnapshot,
  type LockStudyInput,
  type OpenAssureCapaInput,
  type RegisterCtqFactorInput,
  type StudyLockEnforcementResult,
} from "./assureQualityApi";

export * from "./assureQualityApi";

export const ASSURE_QUALITY_QUERY_KEY_PREFIX = "assure-quality";

export const assureQualityQueryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 15_000,
      gcTime: 120_000,
      retry: false,
      refetchOnWindowFocus: false,
    },
  },
});

export function clearAssureQualityQueryCache(): void {
  assureQualityQueryClient.removeQueries({
    queryKey: [ASSURE_QUALITY_QUERY_KEY_PREFIX],
  });
  assureQualityQueryClient.clear();
}

registerLogoutCleanup(clearAssureQualityQueryCache);
registerSessionCacheClearHandler(() => {
  clearAssureQualityQueryCache();
});

export function useAssureCtqFactorsQuery(studyKey: Ref<string | null>) {
  return useQuery<CtqFactorSummary[]>(
    {
      queryKey: computed(() => [
        ASSURE_QUALITY_QUERY_KEY_PREFIX,
        "ctq",
        studyKey.value ?? "",
      ]),
      enabled: computed(() => Boolean(studyKey.value)),
      queryFn: () => {
        if (!studyKey.value) {
          throw new Error("Study key is required to load CTQ factors.");
        }
        return assureQualityApi.listCtqFactors(studyKey.value);
      },
    },
    assureQualityQueryClient
  );
}

export function useAssureCapasQuery(studyKey: Ref<string | null>) {
  return useQuery<AssureCapaSummary[]>(
    {
      queryKey: computed(() => [
        ASSURE_QUALITY_QUERY_KEY_PREFIX,
        "capas",
        studyKey.value ?? "",
      ]),
      enabled: computed(() => Boolean(studyKey.value)),
      queryFn: () => {
        if (!studyKey.value) {
          throw new Error("Study key is required to load CAPA records.");
        }
        return assureQualityApi.listCapas(studyKey.value);
      },
    },
    assureQualityQueryClient
  );
}

export function useRegisterCtqFactorMutation() {
  return useMutation<CtqFactorSummary, Error, RegisterCtqFactorInput>(
    {
      mutationFn: (input) => assureQualityApi.registerCtqFactor(input),
      onSuccess: (_data, variables) => {
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "ctq",
            variables.studyKey,
          ],
        });
      },
    },
    assureQualityQueryClient
  );
}

export function useOpenAssureCapaMutation() {
  return useMutation<AssureCapaSummary, Error, OpenAssureCapaInput>(
    {
      mutationFn: (input) => assureQualityApi.openCapa(input),
      onSuccess: (_data, variables) => {
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "capas",
            variables.studyKey,
          ],
        });
      },
    },
    assureQualityQueryClient
  );
}

export function useCloseAssureCapaMutation() {
  return useMutation<AssureCapaSummary, Error, CloseAssureCapaInput>(
    {
      mutationFn: (input) => assureQualityApi.closeCapa(input),
      onSuccess: (_data, variables) => {
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "capas",
            variables.studyKey,
          ],
        });
      },
    },
    assureQualityQueryClient
  );
}

export function useEvaluateLockReadinessMutation() {
  return useMutation<LockReadinessSnapshot, Error, EvaluateLockReadinessInput>(
    {
      mutationFn: (input) => assureQualityApi.evaluateLockReadiness(input),
    },
    assureQualityQueryClient
  );
}

export function useLockStudyMutation() {
  return useMutation<StudyLockEnforcementResult, Error, LockStudyInput>(
    {
      mutationFn: (input) => assureQualityApi.lockStudy(input),
      onSuccess: (_data, variables) => {
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "ctq",
            variables.studyKey,
          ],
        });
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "capas",
            variables.studyKey,
          ],
        });
      },
    },
    assureQualityQueryClient
  );
}

export function useAssembleInspectionBinderMutation() {
  return useMutation<
    InspectionBinderSummary,
    Error,
    AssembleAssureInspectionBinderInput
  >(
    {
      mutationFn: (input) => assureQualityApi.assembleInspectionBinder(input),
    },
    assureQualityQueryClient
  );
}
