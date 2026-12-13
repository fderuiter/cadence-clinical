import { computed, toValue, type MaybeRefOrGetter } from "vue";
import { useMutation, useQuery, useQueryClient } from "@tanstack/vue-query";
import {
  patientIdentityApi,
  type IdentifierTypePolicy,
  type PatientSearchParams,
  type PatientSearchResponse,
  type RegisteredPatientIdentity,
  type RegisterPatientRequest,
} from "../api/patientIdentityApi";

export const patientIdentityQueryKeys = {
  all: ["kernel", "patient-identity"] as const,
  identifierTypes: () =>
    [...patientIdentityQueryKeys.all, "identifier-types"] as const,
  search: (params: PatientSearchParams) =>
    [
      ...patientIdentityQueryKeys.all,
      "search",
      params.q.trim().toLowerCase(),
      params.identifierType ?? "",
      params.locationId ?? "",
      params.limit ?? 25,
    ] as const,
};

export function useIdentifierTypesQuery(
  enabled: MaybeRefOrGetter<boolean> = true
) {
  return useQuery<IdentifierTypePolicy[]>({
    queryKey: patientIdentityQueryKeys.identifierTypes(),
    queryFn: () => patientIdentityApi.listIdentifierTypes(),
    enabled: computed(() => Boolean(toValue(enabled))),
    staleTime: 60_000,
  });
}

export function useRegisterPatientMutation() {
  const queryClient = useQueryClient();
  return useMutation<
    RegisteredPatientIdentity,
    Error,
    { payload: RegisterPatientRequest; idempotencyKey?: string }
  >({
    mutationFn: ({ payload, idempotencyKey }) =>
      patientIdentityApi.registerPatient(payload, { idempotencyKey }),
    onSuccess: () => {
      void queryClient.invalidateQueries({
        queryKey: patientIdentityQueryKeys.all,
      });
    },
  });
}

export function usePatientCandidateSearchQuery(
  params: MaybeRefOrGetter<PatientSearchParams>,
  options?: {
    enabled?: MaybeRefOrGetter<boolean>;
    minSearchLength?: MaybeRefOrGetter<number>;
  }
) {
  const normalizedParams = computed<PatientSearchParams>(() => {
    const raw = toValue(params);
    return {
      q: (raw.q ?? "").trim(),
      identifierType: raw.identifierType,
      locationId: raw.locationId,
      limit: raw.limit ?? 25,
    };
  });

  const minLength = computed(() =>
    Math.max(1, toValue(options?.minSearchLength) ?? 2)
  );
  const isEnabled = computed(() => {
    const flag =
      options?.enabled === undefined ? true : Boolean(toValue(options.enabled));
    return flag && normalizedParams.value.q.length >= minLength.value;
  });

  return useQuery<PatientSearchResponse>({
    queryKey: computed(() =>
      patientIdentityQueryKeys.search(normalizedParams.value)
    ),
    queryFn: ({ signal }) =>
      patientIdentityApi.searchPatients(normalizedParams.value, signal),
    enabled: isEnabled,
    retry: false,
    staleTime: 15_000,
  });
}
