import { computed, type Ref } from "vue";
import { useMutation, useQuery } from "@tanstack/vue-query";
import {
  ASSURE_QUALITY_QUERY_KEY_PREFIX,
  assureQualityQueryClient,
} from "./useAssureQualityQueries";
import {
  assureKriApi,
  type CreateKriMeasureMappingInput,
  type CreateKriPolicyInput,
  type EvaluateKriSignalsInput,
  type KriMeasureMappingSummary,
  type KriPolicySummary,
  type KriSignalEvaluationSummary,
  type KriSignalReviewSummary,
  type RecordKriSignalReviewInput,
} from "./assureKriApi";

export * from "./assureKriApi";

export function useAssureKriPoliciesQuery(
  studyKey: Ref<string | null>,
  enabled?: Ref<boolean>
) {
  return useQuery<KriPolicySummary[]>(
    {
      queryKey: computed(() => [
        ASSURE_QUALITY_QUERY_KEY_PREFIX,
        "kri-policies",
        studyKey.value ?? "",
      ]),
      enabled: computed(
        () => Boolean(studyKey.value) && (enabled ? enabled.value : true)
      ),
      queryFn: () => {
        if (!studyKey.value) {
          throw new Error("Study key is required to load KRI policies.");
        }
        return assureKriApi.listPolicies(studyKey.value);
      },
    },
    assureQualityQueryClient
  );
}

export function useAssureKriMappingsQuery(
  studyKey: Ref<string | null>,
  policyId?: Ref<string | undefined>,
  enabled?: Ref<boolean>
) {
  return useQuery<KriMeasureMappingSummary[]>(
    {
      queryKey: computed(() => [
        ASSURE_QUALITY_QUERY_KEY_PREFIX,
        "kri-mappings",
        studyKey.value ?? "",
        policyId?.value ?? "",
      ]),
      enabled: computed(
        () => Boolean(studyKey.value) && (enabled ? enabled.value : true)
      ),
      queryFn: () => {
        if (!studyKey.value) {
          throw new Error("Study key is required to load KRI mappings.");
        }
        return assureKriApi.listMeasureMappings(
          studyKey.value,
          policyId?.value
        );
      },
    },
    assureQualityQueryClient
  );
}

export function useAssureKriEvaluationsQuery(
  studyKey: Ref<string | null>,
  policyId?: Ref<string | undefined>,
  enabled?: Ref<boolean>
) {
  return useQuery<KriSignalEvaluationSummary[]>(
    {
      queryKey: computed(() => [
        ASSURE_QUALITY_QUERY_KEY_PREFIX,
        "kri-evaluations",
        studyKey.value ?? "",
        policyId?.value ?? "",
      ]),
      enabled: computed(
        () => Boolean(studyKey.value) && (enabled ? enabled.value : true)
      ),
      queryFn: () => {
        if (!studyKey.value) {
          throw new Error("Study key is required to load KRI evaluations.");
        }
        return assureKriApi.listSignalEvaluations(
          studyKey.value,
          policyId?.value
        );
      },
    },
    assureQualityQueryClient
  );
}

export function useAssureKriReviewsQuery(
  evaluationId: Ref<string | null>,
  studyKey: Ref<string | null>,
  enabled?: Ref<boolean>
) {
  return useQuery<KriSignalReviewSummary[]>(
    {
      queryKey: computed(() => [
        ASSURE_QUALITY_QUERY_KEY_PREFIX,
        "kri-reviews",
        evaluationId.value ?? "",
        studyKey.value ?? "",
      ]),
      enabled: computed(
        () =>
          Boolean(evaluationId.value && studyKey.value) &&
          (enabled ? enabled.value : true)
      ),
      queryFn: () => {
        if (!evaluationId.value || !studyKey.value) {
          throw new Error(
            "Evaluation and study keys are required to load KRI reviews."
          );
        }
        return assureKriApi.listSignalReviews(
          evaluationId.value,
          studyKey.value
        );
      },
    },
    assureQualityQueryClient
  );
}

export function useCreateKriPolicyMutation() {
  return useMutation<KriPolicySummary, Error, CreateKriPolicyInput>(
    {
      mutationFn: (input) => assureKriApi.createPolicy(input),
      onSuccess: (_data, variables) => {
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "kri-policies",
            variables.studyKey,
          ],
        });
      },
    },
    assureQualityQueryClient
  );
}

export function useCreateKriMappingMutation() {
  return useMutation<
    KriMeasureMappingSummary,
    Error,
    CreateKriMeasureMappingInput
  >(
    {
      mutationFn: (input) => assureKriApi.createMeasureMapping(input),
      onSuccess: (_data, variables) => {
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "kri-mappings",
            variables.studyKey,
          ],
        });
      },
    },
    assureQualityQueryClient
  );
}

export function useEvaluateKriSignalsMutation() {
  return useMutation<
    KriSignalEvaluationSummary,
    Error,
    EvaluateKriSignalsInput
  >(
    {
      mutationFn: (input) => assureKriApi.evaluateSignals(input),
      onSuccess: (_data, variables) => {
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "kri-evaluations",
            variables.studyKey,
          ],
        });
      },
    },
    assureQualityQueryClient
  );
}

export function useRecordKriSignalReviewMutation() {
  return useMutation<KriSignalReviewSummary, Error, RecordKriSignalReviewInput>(
    {
      mutationFn: (input) => assureKriApi.recordSignalReview(input),
      onSuccess: (_data, variables) => {
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "kri-reviews",
            variables.evaluationId,
            variables.studyKey,
          ],
        });
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "kri-evaluations",
            variables.studyKey,
          ],
        });
      },
    },
    assureQualityQueryClient
  );
}
