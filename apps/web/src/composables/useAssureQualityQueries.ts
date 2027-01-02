import { computed, type Ref } from "vue";
import { QueryClient, useMutation, useQuery } from "@tanstack/vue-query";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";
import { hasRequiredRole } from "../canvas/paletteScope";
import { isDemoBuild } from "../utils/demoMode";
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

export const ASSURE_CAPABILITY_KEYS = Object.freeze([
  "assure.ctq.write",
  "assure.capa.write",
  "assure.lock.readiness",
  "assure.lock.enforce",
  "assure.inspection.export",
] as const);

export interface AssureCapabilities {
  readonly canWriteCtq: boolean;
  readonly canWriteCapa: boolean;
  readonly canEvaluateLockReadiness: boolean;
  readonly canEnforceLock: boolean;
  readonly canExportInspectionBinder: boolean;
}

export const EMPTY_ASSURE_CAPABILITIES: AssureCapabilities = Object.freeze({
  canWriteCtq: false,
  canWriteCapa: false,
  canEvaluateLockReadiness: false,
  canEnforceLock: false,
  canExportInspectionBinder: false,
});

const DEMO_ASSURE_WRITE_ROLES: readonly string[] = Object.freeze([
  "sponsor_admin",
  "super_admin",
  "data_manager",
  "sponsor_designer",
]);

export function mapCapabilityRecordToAssureCapabilities(
  record: Record<string, boolean> | null | undefined
): AssureCapabilities {
  if (!record) return EMPTY_ASSURE_CAPABILITIES;
  return Object.freeze({
    canWriteCtq: record["assure.ctq.write"] === true,
    canWriteCapa: record["assure.capa.write"] === true,
    canEvaluateLockReadiness: record["assure.lock.readiness"] === true,
    canEnforceLock: record["assure.lock.enforce"] === true,
    canExportInspectionBinder: record["assure.inspection.export"] === true,
  });
}

export function resolveDemoAssureCapabilities(
  roles: readonly string[]
): AssureCapabilities {
  const canMutate = hasRequiredRole(roles, DEMO_ASSURE_WRITE_ROLES);
  return Object.freeze({
    canWriteCtq: canMutate,
    canWriteCapa: canMutate,
    canEvaluateLockReadiness: canMutate,
    canEnforceLock: hasRequiredRole(roles, ["sponsor_admin", "super_admin"]),
    canExportInspectionBinder: canMutate,
  });
}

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

export function useAssureCapabilitiesQuery(
  studyKey: Ref<string | null>,
  tenantKey: Ref<string>,
  roles: Ref<readonly string[]>
) {
  return useQuery<AssureCapabilities>(
    {
      queryKey: computed(() => [
        ASSURE_QUALITY_QUERY_KEY_PREFIX,
        "capabilities",
        tenantKey.value,
        studyKey.value ?? "",
        isDemoBuild() ? [...roles.value].sort().join(",") : "live",
      ]),
      enabled: computed(() => Boolean(studyKey.value && tenantKey.value)),
      refetchOnWindowFocus: true,
      queryFn: async () => {
        if (!studyKey.value || !tenantKey.value) {
          return EMPTY_ASSURE_CAPABILITIES;
        }
        if (isDemoBuild()) {
          return resolveDemoAssureCapabilities(roles.value);
        }
        const evaluated = await assureQualityApi.evaluateCapabilities(
          ASSURE_CAPABILITY_KEYS,
          studyKey.value
        );
        return mapCapabilityRecordToAssureCapabilities(evaluated);
      },
    },
    assureQualityQueryClient
  );
}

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
