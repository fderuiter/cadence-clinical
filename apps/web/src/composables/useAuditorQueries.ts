import { computed, type Ref } from "vue";
import { QueryClient, useMutation, useQuery } from "@tanstack/vue-query";
import {
  auditorService,
  type AssembleInspectionBinderInput,
  type ExecutionIntegrityResult,
  type InspectionBinderListPage,
  type InspectionBinderSummary,
  type InspectionBinderVerificationResult,
} from "../api/auditor";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";

export type {
  AssembleInspectionBinderInput,
  ExecutionIntegrityResult,
  InspectionBinderListPage,
  InspectionBinderSummary,
  InspectionBinderVerificationResult,
} from "../api/auditor";

export function downloadInspectionBinderFile(
  binderId: string,
  binderCode?: string
) {
  return auditorService.downloadInspectionBinder(binderId, binderCode);
}

export const AUDITOR_QUERY_KEY_PREFIX = "auditor";

export const auditorQueryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 15_000,
      gcTime: 120_000,
      retry: false,
      refetchOnWindowFocus: false,
    },
  },
});

export function clearAuditorQueryCache(): void {
  auditorQueryClient.removeQueries({
    queryKey: [AUDITOR_QUERY_KEY_PREFIX],
  });
  auditorQueryClient.clear();
}

registerLogoutCleanup(clearAuditorQueryCache);
registerSessionCacheClearHandler(() => {
  clearAuditorQueryCache();
});

export function useAuditIntegrityQuery() {
  return useQuery<ExecutionIntegrityResult>(
    {
      queryKey: [AUDITOR_QUERY_KEY_PREFIX, "integrity"],
      queryFn: () => auditorService.getExecutionIntegrity(),
    },
    auditorQueryClient
  );
}

export function useInspectionBindersQuery(studyKey: Ref<string | undefined>) {
  return useQuery<InspectionBinderListPage>(
    {
      queryKey: computed(() => [
        AUDITOR_QUERY_KEY_PREFIX,
        "inspection-binders",
        studyKey.value ?? "all",
      ]),
      queryFn: () => auditorService.listInspectionBinders(studyKey.value),
    },
    auditorQueryClient
  );
}

export function useVerifyInspectionBinderQuery(binderId: Ref<string | null>) {
  return useQuery<InspectionBinderVerificationResult>(
    {
      queryKey: computed(() => [
        AUDITOR_QUERY_KEY_PREFIX,
        "inspection-binder-verify",
        binderId.value,
      ]),
      enabled: computed(() => Boolean(binderId.value)),
      queryFn: () => {
        if (!binderId.value) {
          throw new Error("Binder ID is required for verification.");
        }
        return auditorService.verifyInspectionBinder(binderId.value);
      },
      staleTime: 0,
    },
    auditorQueryClient
  );
}

export function useAssembleInspectionBinderMutation() {
  return useMutation<
    InspectionBinderSummary,
    Error,
    AssembleInspectionBinderInput
  >(
    {
      mutationFn: (input) => auditorService.assembleInspectionBinder(input),
      onSuccess: () => {
        auditorQueryClient.invalidateQueries({
          queryKey: [AUDITOR_QUERY_KEY_PREFIX, "inspection-binders"],
        });
        auditorQueryClient.invalidateQueries({
          queryKey: [AUDITOR_QUERY_KEY_PREFIX, "integrity"],
        });
      },
    },
    auditorQueryClient
  );
}
