import { computed } from "vue";
import {
  canAnswerQueries,
  canManageParticipants,
  canManageQueries,
  canManageRulePacks,
  canReadEtmf,
  canReviewSource,
  canUnblindParticipant,
  canVerifySource,
} from "../../canvas/authority";
import type { useAuthStore } from "../../stores/auth";

type AuthStore = ReturnType<typeof useAuthStore>;

export function useCanvasAuthority(authStore: AuthStore) {
  const canManage = computed(() => canManageQueries(authStore));
  const canAnswer = computed(() => canAnswerQueries(authStore));
  const canManageRules = computed(() => canManageRulePacks(authStore));
  const canVerify = computed(() => canVerifySource(authStore));
  const canReview = computed(() => canReviewSource(authStore));
  const canChangeParticipants = computed(() =>
    canManageParticipants(authStore)
  );
  const canUnblindParticipants = computed(() =>
    canUnblindParticipant(authStore)
  );
  const callerAuthKey = computed(() =>
    [
      authStore.isAuthenticated ? "1" : "0",
      authStore.currentPersona ?? "",
      authStore.user?.id ?? "",
      authStore.user?.username ?? "",
      ...(authStore.rawRoles ?? []),
      ...(authStore.assignedSiteIds ?? []),
      ...(authStore.assignedStudyIds ?? []),
    ].join("|")
  );
  const canReadDocuments = computed(() =>
    !authStore.isAuthenticated && (authStore.rawRoles?.length ?? 0) === 0
      ? true
      : canReadEtmf(authStore)
  );

  return {
    canManage,
    canAnswer,
    canManageRules,
    canVerify,
    canReview,
    canChangeParticipants,
    canUnblindParticipants,
    callerAuthKey,
    canReadDocuments,
  };
}
