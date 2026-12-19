import { computed, type Ref } from "vue";
import { QueryClient, useMutation, useQuery } from "@tanstack/vue-query";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";
import {
  blueprintApi,
  type AmendmentBlastRadiusReport,
  type AnalyzeAmendmentImpactInput,
  type BlueprintCompilationArtifact,
  type CompileProtocolInput,
} from "../api/blueprintApi";

export * from "../api/blueprintApi";

export const BLUEPRINT_QUERY_KEY_PREFIX = "blueprint";

export const blueprintQueryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 15_000,
      gcTime: 120_000,
      retry: false,
      refetchOnWindowFocus: false,
    },
  },
});

export function clearBlueprintQueryCache(): void {
  blueprintQueryClient.removeQueries({
    queryKey: [BLUEPRINT_QUERY_KEY_PREFIX],
  });
  blueprintQueryClient.clear();
}

registerLogoutCleanup(clearBlueprintQueryCache);
registerSessionCacheClearHandler(() => {
  clearBlueprintQueryCache();
});

export function useBlueprintCompilationsQuery(
  studyKey: Ref<string | null>,
  protocolVersion?: Ref<string | null>
) {
  return useQuery<BlueprintCompilationArtifact[]>(
    {
      queryKey: computed(() => [
        BLUEPRINT_QUERY_KEY_PREFIX,
        "compilations",
        studyKey.value ?? "",
        protocolVersion?.value ?? "",
      ]),
      enabled: computed(() => Boolean(studyKey.value?.trim())),
      queryFn: () => {
        if (!studyKey.value?.trim()) {
          throw new Error(
            "Study key is required to load Blueprint compilations."
          );
        }
        return blueprintApi.listCompilations(
          studyKey.value,
          protocolVersion?.value || undefined
        );
      },
    },
    blueprintQueryClient
  );
}

export function useCompileProtocolMutation() {
  return useMutation<BlueprintCompilationArtifact, Error, CompileProtocolInput>(
    {
      mutationFn: (input) => blueprintApi.compileProtocol(input),
      onSuccess: (_data, variables) => {
        void blueprintQueryClient.invalidateQueries({
          queryKey: [
            BLUEPRINT_QUERY_KEY_PREFIX,
            "compilations",
            variables.studyKey.trim(),
          ],
        });
      },
    },
    blueprintQueryClient
  );
}

export function useBlueprintAmendmentImpactsQuery(
  studyKey: Ref<string | null>
) {
  return useQuery<AmendmentBlastRadiusReport[]>(
    {
      queryKey: computed(() => [
        BLUEPRINT_QUERY_KEY_PREFIX,
        "amendments",
        studyKey.value ?? "",
      ]),
      enabled: computed(() => Boolean(studyKey.value?.trim())),
      queryFn: () => {
        if (!studyKey.value?.trim()) {
          throw new Error(
            "Study key is required to load Blueprint amendment impact reports."
          );
        }
        return blueprintApi.listAmendmentImpacts(studyKey.value);
      },
    },
    blueprintQueryClient
  );
}

export function useAnalyzeAmendmentImpactMutation() {
  return useMutation<
    AmendmentBlastRadiusReport,
    Error,
    AnalyzeAmendmentImpactInput
  >(
    {
      mutationFn: (input) => blueprintApi.analyzeAmendmentImpact(input),
      onSuccess: (_data, variables) => {
        void blueprintQueryClient.invalidateQueries({
          queryKey: [
            BLUEPRINT_QUERY_KEY_PREFIX,
            "amendments",
            variables.studyKey.trim(),
          ],
        });
      },
    },
    blueprintQueryClient
  );
}
