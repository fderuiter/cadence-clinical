import { computed, type ComputedRef } from "vue";
import { isDemoBuild } from "../utils/demoMode";
import { pickFirstUuid } from "../utils/uuidScope";

export interface LiveProductScopeOptions {
  studyCandidates: () => ReadonlyArray<unknown>;
  siteCandidates?: () => ReadonlyArray<unknown>;
}

export interface LiveProductScopeResult {
  liveStudyKey: ComputedRef<string>;
  liveSiteKey: ComputedRef<string>;
  isLiveUuidScope: ComputedRef<boolean>;
}

export function useLiveProductScope(
  options: LiveProductScopeOptions
): LiveProductScopeResult {
  const liveStudyKey = computed(() => pickFirstUuid(options.studyCandidates()));
  const liveSiteKey = computed(() =>
    options.siteCandidates ? pickFirstUuid(options.siteCandidates()) : ""
  );
  const isLiveUuidScope = computed(
    () => !isDemoBuild() && Boolean(liveStudyKey.value)
  );
  return { liveStudyKey, liveSiteKey, isLiveUuidScope };
}
