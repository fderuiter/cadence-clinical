import { computed, onBeforeUnmount, ref, watch, type Ref } from "vue";
import type { PatientSearchCandidate } from "../api/patientIdentityApi";

export type { PatientSearchCandidate };

export async function searchPatientCandidates(
  q: string,
  limit = 10,
  signal?: AbortSignal
): Promise<PatientSearchCandidate[]> {
  const { patientIdentityApi } = await import("../api/patientIdentityApi");
  const response = await patientIdentityApi.searchPatients(
    { q, limit },
    signal
  );
  return Array.isArray(response?.items) ? response.items : [];
}

export interface UsePatientCandidateSearchOptions {
  debounceMs?: number;
  minLength?: number;
  limit?: number;
  enabled?: Ref<boolean>;
}

function getErrorStatus(error: unknown): number | null {
  if (error && typeof error === "object" && "status" in error) {
    const status = Number((error as { status?: unknown }).status);
    return Number.isFinite(status) ? status : null;
  }
  return null;
}

function classifySearchError(error: unknown): {
  unauthorized: boolean;
  message: string;
} {
  const status = getErrorStatus(error);
  if (status === 403 || status === 401) {
    return { unauthorized: true, message: "" };
  }
  if (status === 400 || status === 404) {
    return { unauthorized: false, message: "" };
  }
  return {
    unauthorized: false,
    message: error instanceof Error ? error.message : String(error),
  };
}

export function usePatientCandidateSearch(
  query: Ref<string>,
  options: UsePatientCandidateSearchOptions = {}
) {
  const debounceMs = options.debounceMs ?? 250;
  const minLength = options.minLength ?? 2;
  const limit = options.limit ?? 15;

  const candidates = ref<PatientSearchCandidate[]>([]);
  const totalDistinctPatients = ref(0);
  const identityRevealed = ref(false);
  const isSearching = ref(false);
  const isUnauthorized = ref(false);
  const errorMessage = ref("");

  let debounceTimer: ReturnType<typeof setTimeout> | undefined;
  let activeController: AbortController | null = null;
  let requestSeq = 0;

  function reset() {
    candidates.value = [];
    totalDistinctPatients.value = 0;
    identityRevealed.value = false;
    isSearching.value = false;
    isUnauthorized.value = false;
    errorMessage.value = "";
  }

  function applyResults(
    items: PatientSearchCandidate[] | undefined,
    total: number | undefined,
    revealed: boolean | undefined
  ) {
    const next = Array.isArray(items) ? items : [];
    candidates.value = next;
    totalDistinctPatients.value = Number(total ?? next.length);
    identityRevealed.value = Boolean(revealed);
  }

  async function executeSearch(trimmed: string, seq: number) {
    activeController?.abort();
    const controller = new AbortController();
    activeController = controller;
    isSearching.value = true;
    errorMessage.value = "";
    isUnauthorized.value = false;

    try {
      const { patientIdentityApi } = await import("../api/patientIdentityApi");
      const response = await patientIdentityApi.searchPatients(
        { q: trimmed, limit },
        controller.signal
      );
      if (seq === requestSeq) {
        applyResults(
          response?.items,
          response?.total_distinct_patients,
          response?.identity_revealed
        );
      }
    } catch (error) {
      if (seq === requestSeq && !controller.signal.aborted) {
        applyResults([], 0, false);
        const classified = classifySearchError(error);
        isUnauthorized.value = classified.unauthorized;
        errorMessage.value = classified.message;
      }
    } finally {
      if (seq === requestSeq) {
        isSearching.value = false;
      }
    }
  }

  const enabledRef = computed(() =>
    options.enabled ? Boolean(options.enabled.value) : true
  );

  watch(
    [query, enabledRef],
    ([rawQuery, isEnabled]) => {
      clearTimeout(debounceTimer);
      activeController?.abort();
      const seq = ++requestSeq;
      const trimmed = (rawQuery ?? "").trim();

      if (!isEnabled || trimmed.length < minLength) {
        reset();
        return;
      }

      isSearching.value = true;
      debounceTimer = setTimeout(() => {
        void executeSearch(trimmed, seq);
      }, debounceMs);
    },
    { immediate: false }
  );

  onBeforeUnmount(() => {
    clearTimeout(debounceTimer);
    activeController?.abort();
  });

  return {
    candidates,
    totalDistinctPatients,
    identityRevealed,
    isSearching,
    isUnauthorized,
    errorMessage,
    reset,
  };
}
