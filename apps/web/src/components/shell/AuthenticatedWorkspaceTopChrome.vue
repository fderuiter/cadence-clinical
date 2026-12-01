<template>
  <AppShellHeader
    ref="shellHeaderCompRef"
    :workspace-scope="workspaceScope"
    :active-study-code="activeStudyCode"
    :is-canvas-route="isCanvasRoute"
    :is-conduct-canvas-route="isConductCanvasRoute"
    :onboarding-summary="onboardingSummary"
    :pending-checklist-open="overlayState.pendingChecklistOpen"
    :is-contextual-help-open="isContextualHelpOpen"
    :status-announcement="statusAnnouncement"
    @action="onHeaderAction"
  >
    <template #theme-toggle>
      <slot name="theme-toggle" />
    </template>
  </AppShellHeader>

  <div
    v-if="
      authStore.isAuthenticated &&
      (authStore.isTrialExpired || authStore.subscriptionExpiredNotice)
    "
    id="shell-expired-subscription-banner"
    class="shell-expired-banner"
    role="region"
    aria-label="Workspace subscription expiry notice"
  >
    <div class="shell-expired-copy">
      <strong>Read &amp; Export mode active:</strong>
      <span>
        {{
          authStore.subscriptionExpiredNotice ||
          "Your 30-day workspace trial has ended. Clinical reads, regulated exports, and electronic signatures remain available while new mutations are paused."
        }}
      </span>
    </div>
    <router-link
      id="shell-expired-upgrade-link"
      :to="{ path: '/plans', hash: '#scoped-upgrade-intake' }"
      class="btn btn-sm btn-primary shell-expired-cta"
      @click="handleExpiredUpgradeLinkClick"
    >
      Complete Study Scoping &amp; Activate
    </router-link>
  </div>

  <ClinicalContextBar
    v-if="showContextBar"
    id="shell-context-bar"
    aria-label="Clinical context"
    :study-code="activeStudyCode"
    :workspace-scope="workspaceScope"
    :route-name="String(route?.name || '')"
    :route-path="String(route?.path || '')"
  />
</template>

<script>
import { defineLazyOverlay } from "../../utils/lazyOverlay.js";

const ClinicalContextBar = defineLazyOverlay(
  () => import("./LazyClinicalContextBar.js")
);
</script>

<script setup>
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import { handoffFocus, useSignOutGuard } from "ui";
import { rehydrateOnboardingPersona } from "../../auth/sessionCoordinator.js";
import { isRouteAuthorizedForRoles } from "../../router";
import { useAuthStore } from "../../stores/auth";
import {
  readPassiveOnboardingSummary,
  readPassiveOnboardingTourActive,
  resolveStorePinia,
} from "../../stores/onboardingSummary.js";
import { hasUserScopedDrafts } from "../../utils/userScopedStorage.js";
import AppShellHeader from "./AppShellHeader.vue";
import {
  hasShellBlockingModalOverlay,
  useAppShellWorkspaceNavigation,
} from "./appShellScope.js";

const props = defineProps({
  overlayState: {
    type: Object,
    required: true,
  },
});

const emit = defineEmits(["menu-change"]);

const authStore = useAuthStore();
const pinia = resolveStorePinia(authStore);
const route = useRoute();
const router = useRouter();
const shellHeaderCompRef = ref(null);
const statusAnnouncement = ref("");

const onboardingSummary = computed(() =>
  readPassiveOnboardingSummary(resolveStorePinia(authStore) || pinia, authStore)
);
const isOnboardingTourActive = computed(() =>
  readPassiveOnboardingTourActive(
    resolveStorePinia(authStore) || pinia,
    authStore
  )
);
const isContextualHelpOpen = computed(() =>
  Boolean(
    (resolveStorePinia(authStore) || pinia)?.state?.value?.knowledge?.isOpen
  )
);
const passiveCanvasState = computed(
  () =>
    (resolveStorePinia(authStore) || pinia)?.state?.value?.studyCanvas || null
);

const {
  normalizedRoles,
  workspaceScope,
  activeStudyCode,
  isCanvasRoute,
  isConductCanvasRoute,
  showContextBar,
  activeTab,
  showOnboardingTour,
} = useAppShellWorkspaceNavigation({
  route,
  authStore,
  passiveCanvasState,
  isOnboardingTourActive,
});

const {
  isConfirmOpen: isSignOutConfirmOpen,
  requestSignOut: handleLogout,
  confirmSignOut,
  cancelSignOut,
} = useSignOutGuard({
  hasExternalDrafts: () => hasUserScopedDrafts(),
  onConfirmSignOut: async () => {
    await authStore.logout();
    if (route?.path !== "/login") {
      await router?.replace?.("/login");
    }
  },
});

const overlayState = props.overlayState;
overlayState.confirmSignOut = confirmSignOut;
overlayState.cancelSignOut = cancelSignOut;

watch(
  activeTab,
  (tab) => {
    overlayState.activeTab = tab;
  },
  { immediate: true }
);

watch(
  showOnboardingTour,
  (allowed) => {
    overlayState.showOnboardingTour = allowed;
    if (!allowed) {
      overlayState.hasActivatedOnboardingTour = false;
    }
  },
  { immediate: true }
);

watch(
  () => showOnboardingTour.value && isOnboardingTourActive.value,
  (active) => {
    if (active) {
      overlayState.hasActivatedOnboardingTour = true;
    }
  },
  { immediate: true }
);

watch(
  () => authStore.isAuthenticated && onboardingSummary.value.isDrawerOpen,
  (open) => {
    if (open) {
      overlayState.hasActivatedChecklistDrawer = true;
    }
  },
  { immediate: true }
);

watch(
  () => overlayState.isCommandPaletteOpen && Boolean(authStore.isAuthenticated),
  (open) => {
    if (open) {
      overlayState.hasActivatedCommandPalette = true;
    }
  },
  { immediate: true }
);

watch(
  isSignOutConfirmOpen,
  (open) => {
    overlayState.isSignOutConfirmOpen = open;
    if (open) {
      overlayState.hasActivatedSignOutModal = true;
    }
  },
  { immediate: true }
);

const checkActiveRouteAuth = () =>
  authStore.isAuthenticated &&
  route?.path !== "/forbidden" &&
  route?.path !== "/login" &&
  !isRouteAuthorizedForRoles(route, normalizedRoles.value) &&
  router?.replace?.("/forbidden");

async function handlePersonaChange(event) {
  const nextPersona = event?.target?.value;
  if (nextPersona) {
    authStore.switchPersona(nextPersona);
    rehydrateOnboardingPersona(
      authStore.currentPersona || nextPersona,
      resolveStorePinia(authStore) || pinia
    );
    const matched = (authStore.availablePersonas || []).find(
      (p) => p.key === nextPersona
    );
    statusAnnouncement.value = `Switched workspace view to ${matched?.label || nextPersona}`;
    await checkActiveRouteAuth();
  }
}

function handleToggleChecklist() {
  const targetPinia = resolveStorePinia(authStore) || pinia;
  const mountedOnboarding = targetPinia?._s?.get("onboarding");
  if (
    mountedOnboarding &&
    typeof mountedOnboarding.toggleDrawer === "function"
  ) {
    overlayState.hasActivatedChecklistDrawer = true;
    mountedOnboarding.toggleDrawer();
    return;
  }
  overlayState.hasActivatedChecklistDrawer = true;
  overlayState.pendingChecklistOpen = true;
}

function handleToggleContextualHelp() {
  const targetPinia = resolveStorePinia(authStore) || pinia;
  const mountedKnowledge = targetPinia?._s?.get("knowledge");
  if (mountedKnowledge && typeof mountedKnowledge.toggleDrawer === "function") {
    mountedKnowledge.toggleDrawer();
    return;
  }
  void import("../../stores/knowledge").then(({ useKnowledgeStore }) => {
    const store = targetPinia
      ? useKnowledgeStore(targetPinia)
      : useKnowledgeStore();
    store.toggleDrawer();
  });
}

function handleExpiredUpgradeLinkClick() {
  if (route?.path === "/plans" && route?.hash === "#scoped-upgrade-intake") {
    void nextTick(() =>
      handoffFocus(() => document.getElementById("scoped-upgrade-intake"), {
        scrollIfOffscreen: true,
      })
    );
  }
}

function handleDemoReset(message) {
  statusAnnouncement.value = message;
}

async function handleLogin() {
  if (typeof authStore.login === "function") {
    await authStore.login();
  } else {
    router.push("/login");
  }
}

async function handleRegister() {
  if (typeof authStore.register === "function") {
    const href = router.resolve("/onboarding/trial").href;
    await authStore.register({
      redirectUri: new URL(href, window.location.origin).toString(),
    });
  } else {
    router.push("/plans");
  }
}

function onHeaderAction(kind, payload) {
  if (kind === "palette") overlayState.isCommandPaletteOpen = true;
  else if (kind === "persona") void handlePersonaChange(payload);
  else if (kind === "checklist") handleToggleChecklist();
  else if (kind === "help") handleToggleContextualHelp();
  else if (kind === "logout") handleLogout();
  else if (kind === "reset") handleDemoReset(payload);
  else if (kind === "register") void handleRegister();
  else if (kind === "login") void handleLogin();
  else if (kind === "menu") emit("menu-change");
}

function handleGlobalKeydown(event) {
  if (event.key === "Escape" && !event.defaultPrevented) {
    shellHeaderCompRef.value?.handleEscapeKey?.(event);
    return;
  }
  if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "e") {
    (resolveStorePinia(authStore) || pinia)?._s
      ?.get("studyCanvas")
      ?.handleExplainShortcut?.(event);
    return;
  }
  if (!authStore.isAuthenticated) return;
  if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "k") {
    event.preventDefault();
    if (hasShellBlockingModalOverlay("canvas-palette")) return;
    overlayState.isCommandPaletteOpen = !overlayState.isCommandPaletteOpen;
  }
}

watch(
  () => [authStore.currentPersona, normalizedRoles.value],
  () => {
    void checkActiveRouteAuth();
  }
);

onMounted(() => {
  window.addEventListener("keydown", handleGlobalKeydown);
});

onUnmounted(() => {
  window.removeEventListener("keydown", handleGlobalKeydown);
  if (!authStore.isAuthenticated) {
    overlayState.hasActivatedOnboardingTour = false;
    overlayState.hasActivatedChecklistDrawer = false;
    overlayState.pendingChecklistOpen = false;
    overlayState.hasActivatedCommandPalette = false;
    overlayState.isCommandPaletteOpen = false;
  }
});

defineExpose({
  getHeaderElement: () => shellHeaderCompRef.value?.getHeaderElement?.(),
});
</script>

<style scoped>
.shell-expired-banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 12px;
  padding: 10px 24px;
  background: var(--semantic-color-error-bg);
  border-bottom: 1px solid var(--semantic-color-error-border);
  color: var(--semantic-color-error-dark);
  font-size: 0.86rem;
}

.shell-expired-copy {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: baseline;
}

.shell-expired-cta {
  text-decoration: none;
  white-space: nowrap;
}

@media (max-width: 640px) {
  .shell-expired-banner {
    padding: 10px 12px;
  }

  .shell-expired-cta {
    white-space: normal;
  }
}
</style>
