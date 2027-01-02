import { computed, type Ref } from "vue";
import { useMutation, useQuery } from "@tanstack/vue-query";
import {
  ASSURE_QUALITY_QUERY_KEY_PREFIX,
  assureQualityQueryClient,
} from "./useAssureQualityQueries";
import {
  assureDispositionApi,
  type RecordReleaseDispositionInput,
  type ReleaseDispositionSummary,
} from "./assureDispositionApi";

export * from "./assureDispositionApi";

export function useAssureReleaseDispositionsQuery(
  studyKey: Ref<string | null>,
  enabled?: Ref<boolean>
) {
  return useQuery<ReleaseDispositionSummary[]>(
    {
      queryKey: computed(() => [
        ASSURE_QUALITY_QUERY_KEY_PREFIX,
        "release-dispositions",
        studyKey.value ?? "",
      ]),
      enabled: computed(
        () => Boolean(studyKey.value) && (enabled ? enabled.value : true)
      ),
      queryFn: () => {
        if (!studyKey.value) {
          throw new Error(
            "Study key is required to load release dispositions."
          );
        }
        return assureDispositionApi.listDispositions(studyKey.value);
      },
    },
    assureQualityQueryClient
  );
}

export function useRecordReleaseDispositionMutation() {
  return useMutation<
    ReleaseDispositionSummary,
    Error,
    RecordReleaseDispositionInput
  >(
    {
      mutationFn: (input) => assureDispositionApi.recordDisposition(input),
      onSuccess: (_data, variables) => {
        assureQualityQueryClient.invalidateQueries({
          queryKey: [
            ASSURE_QUALITY_QUERY_KEY_PREFIX,
            "release-dispositions",
            variables.studyKey,
          ],
        });
      },
    },
    assureQualityQueryClient
  );
}
