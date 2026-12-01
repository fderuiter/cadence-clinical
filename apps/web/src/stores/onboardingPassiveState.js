import { getActivePinia } from "pinia";

export function resolveStorePinia(store) {
  return store?._p || getActivePinia() || null;
}

function resolvePersonaKey(authStore) {
  return authStore?.currentPersona || "super_admin";
}

export function readPassiveOnboardingBypassOverview(pinia, personaKey) {
  const onboardingState = pinia?.state?.value?.onboarding;
  if (onboardingState && typeof onboardingState.bypassOverview === "boolean") {
    return onboardingState.bypassOverview;
  }
  if (typeof window !== "undefined" && window.localStorage) {
    try {
      const key = `onboarding_${personaKey || "super_admin"}_bypass_overview`;
      return window.localStorage.getItem(key) === "true";
    } catch {
      return false;
    }
  }
  return false;
}

export function readPassiveOnboardingTourActive(pinia, authStore) {
  const onboardingState = pinia?.state?.value?.onboarding;
  if (onboardingState) {
    return Boolean(onboardingState.isActive && !onboardingState.disabled);
  }
  if (typeof window !== "undefined" && window.localStorage) {
    try {
      const personaKey = resolvePersonaKey(authStore);
      const disabled =
        window.localStorage.getItem(`onboarding_${personaKey}_disabled`) ===
          "true" ||
        (personaKey === "super_admin" &&
          window.localStorage.getItem("onboarding_disabled") === "true");
      if (disabled) return false;
      const storedActive =
        window.localStorage.getItem(`onboarding_${personaKey}_is_active`) ??
        (personaKey === "super_admin"
          ? window.localStorage.getItem("onboarding_is_active")
          : null);
      return storedActive === "true";
    } catch {
      return false;
    }
  }
  return false;
}
