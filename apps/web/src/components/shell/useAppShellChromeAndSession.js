import { nextTick, onMounted, onUnmounted, ref, watch } from "vue";
import { useSignOutGuard } from "ui";
import { rehydrateOnboardingPersona } from "../../auth/sessionCoordinator.js";
import {
  buildStudiesWorkspacePath,
  readInstantiatedClinicalScope,
  resolveSiteReadinessPath,
} from "../../canvas/palette";
import { isRouteAuthorizedForRoles } from "../../router";
import { isScreenAvailable } from "../../router/availability";
import { resolveStorePinia } from "../../stores/onboardingSummary.js";
import {
  getExplicitWorkspaceScopeFlags,
  intersectWorkspaceScopeWithGrants,
} from "../../stores/studyScopeBridge";
import { isDemoBuild } from "../../utils/demoMode.js";
import {
  clearShellStickyHeaderHeight,
  ensureFocusedElementClearsStickyChrome,
  recordStickyChromePointerDown,
  syncRootStickyChromeOffset,
  updateShellStickyHeaderHeight,
} from "../../utils/stickyChromeOffset";
import { hasUserScopedDrafts } from "../../utils/userScopedStorage.js";
import { hasShellBlockingModalOverlay } from "./appShellScope.js";

function pickQueryVal(query, keys) {
  if (!query) return "";
  for (const key of keys) {
    const raw = query[key];
    const v = Array.isArray(raw) ? raw[0] : raw;
    if (typeof v === "string" && v.trim()) return v.trim();
  }
  return "";
}

function readShellRouteScope(targetRoute) {
  const q = targetRoute?.query;
  return {
    studyId: pickQueryVal(q, ["studyId", "study_id", "study"]),
    siteId: pickQueryVal(q, ["siteId", "site_id", "site"]),
    subjectId: pickQueryVal(q, [
      "subjectId",
      "subject_id",
      "subject",
      "participant",
    ]),
  };
}

export function useAppShellChromeAndSession({
  authStore,
  pinia,
  route,
  router,
  shellHeaderCompRef,
  normalizedRoles,
  onboardingSummary,
  isOnboardingTourActive,
  showOnboardingTour,
}) {
  const isCommandPaletteOpen = ref(false);
  const hasActivatedCommandPalette = ref(false);
  const pendingChecklistOpen = ref(false);
  const hasActivatedChecklistDrawer = ref(false);
  const hasActivatedOnboardingTour = ref(false);
  const hasActivatedSignOutModal = ref(false);
  const statusAnnouncement = ref("");
  const headerHeight = ref(48);
  const effectiveHeaderHeight = ref(48);
  let headerResizeObserver = null;
  let handlingPersonaSwitch = false;

  function focusSkipTarget(targetId) {
    const target = document.getElementById(targetId);
    if (!target) return;
    target.focus();
    target.scrollIntoView?.({ block: "nearest" });
  }

  function syncHeaderHeight() {
    const el = shellHeaderCompRef.value?.getHeaderElement?.();
    if (el && typeof el.getBoundingClientRect === "function") {
      const measured = Math.round(el.getBoundingClientRect().height);
      if (measured > 0) headerHeight.value = measured;
    }
    const synced = updateShellStickyHeaderHeight(headerHeight.value);
    effectiveHeaderHeight.value = synced.shellHeight;
  }

  function onMenuStateChange() {
    nextTick(syncHeaderHeight);
  }

  function handleViewportResize() {
    syncHeaderHeight();
    syncRootStickyChromeOffset();
  }

  function handleGlobalFocusIn(event) {
    const target = event?.target;
    ensureFocusedElementClearsStickyChrome(target);
    if (
      typeof window !== "undefined" &&
      typeof window.requestAnimationFrame === "function"
    ) {
      window.requestAnimationFrame(() => {
        if (
          typeof document !== "undefined" &&
          document.activeElement === target
        ) {
          ensureFocusedElementClearsStickyChrome(target);
        }
      });
    }
  }

  function resolveRoleSplitEquivalent(intersectedScope) {
    const routeName = String(route?.name || "");
    const routePath = String(route?.path || "");
    const explicitFlags = getExplicitWorkspaceScopeFlags(
      resolveStorePinia(authStore) || pinia
    );
    const allowFallbackStudy =
      !isDemoBuild() || Boolean(explicitFlags?.studyExplicit);
    const allowFallbackSite =
      !isDemoBuild() || Boolean(explicitFlags?.siteExplicit);
    const fallbackClinical = readInstantiatedClinicalScope();
    const routeScope = readShellRouteScope(route);
    const scope = {
      studyCode:
        intersectedScope?.studyId ??
        (routeScope.studyId ||
          (allowFallbackStudy ? fallbackClinical?.activeStudyId : "") ||
          ""),
      siteId:
        intersectedScope?.siteId ??
        (routeScope.siteId ||
          (allowFallbackSite ? fallbackClinical?.activeSiteId : "") ||
          ""),
      subjectCode:
        intersectedScope?.subjectId ??
        (routeScope.subjectId ||
          (allowFallbackStudy ? fallbackClinical?.activeSubjectId : "") ||
          ""),
    };
    if (
      routeName === "ctms" ||
      routePath === "/ctms" ||
      routeName === "ssu" ||
      routePath === "/ssu"
    ) {
      const mapped = resolveSiteReadinessPath(normalizedRoles.value, scope);
      if (mapped && mapped.split("?")[0] !== routePath) {
        const rawTab =
          typeof route?.query?.tab === "string" ? route.query.tab.trim() : "";
        if (rawTab) {
          const separator = mapped.includes("?") ? "&" : "?";
          return `${mapped}${separator}tab=${encodeURIComponent(rawTab)}`;
        }
        return mapped;
      }
    }
    if (
      (routeName === "ecrf" || routePath === "/ecrf") &&
      isScreenAvailable("study") &&
      scope.studyCode
    ) {
      return buildStudiesWorkspacePath(scope);
    }
    return null;
  }

  const checkActiveRouteAuth = (intersectedScope = null) => {
    if (
      !authStore.isAuthenticated ||
      route?.path === "/forbidden" ||
      route?.path === "/login"
    ) {
      return false;
    }
    if (!isRouteAuthorizedForRoles(route, normalizedRoles.value)) {
      const mappedEquivalent = resolveRoleSplitEquivalent(intersectedScope);
      return router?.replace?.(mappedEquivalent || "/forbidden");
    }
    return false;
  };

  async function handlePersonaChange(event) {
    const nextPersona = event?.target?.value;
    if (!nextPersona) return;
    handlingPersonaSwitch = true;
    try {
      const capturedRouteScope = readShellRouteScope(route);
      const explicitFlags = getExplicitWorkspaceScopeFlags(
        resolveStorePinia(authStore) || pinia
      );
      const allowFallbackStudy =
        !isDemoBuild() || Boolean(explicitFlags?.studyExplicit);
      const allowFallbackSite =
        !isDemoBuild() || Boolean(explicitFlags?.siteExplicit);
      const fallbackClinical = readInstantiatedClinicalScope();
      const paramStudyCode =
        typeof route?.params?.studyCode === "string"
          ? route.params.studyCode.trim()
          : "";
      const hasStandaloneScopeQuery = Boolean(
        capturedRouteScope.studyId ||
        capturedRouteScope.siteId ||
        capturedRouteScope.subjectId
      );
      authStore.switchPersona(nextPersona);
      const intersected = intersectWorkspaceScopeWithGrants({
        reason: "persona-switch",
        personaKey: nextPersona,
        studyIds: authStore.studyIds,
        assignedStudies: authStore.assignedStudies,
        hasAllStudiesScope: authStore.hasAllStudiesScope,
        siteIds: authStore.siteIds,
        assignedSites: authStore.assignedSites,
        routeScope: {
          studyId:
            paramStudyCode ||
            capturedRouteScope.studyId ||
            (allowFallbackStudy ? fallbackClinical?.activeStudyId : "") ||
            "",
          siteId: hasStandaloneScopeQuery
            ? capturedRouteScope.siteId
            : capturedRouteScope.siteId ||
              (allowFallbackSite ? fallbackClinical?.activeSiteId : "") ||
              "",
          subjectId: hasStandaloneScopeQuery
            ? capturedRouteScope.subjectId
            : capturedRouteScope.subjectId ||
              (allowFallbackStudy ? fallbackClinical?.activeSubjectId : "") ||
              "",
        },
      });
      rehydrateOnboardingPersona(
        authStore.currentPersona || nextPersona,
        resolveStorePinia(authStore) || pinia
      );
      const matched = (authStore.availablePersonas || []).find(
        (p) => p.key === nextPersona
      );
      statusAnnouncement.value = `Switched workspace view to ${matched?.label || nextPersona}`;
      const redirected = await checkActiveRouteAuth(intersected);
      const isCanvasRoute =
        route?.name === "study" ||
        Boolean(route?.path && route.path.startsWith("/studies"));
      if (!redirected && !isCanvasRoute && hasStandaloneScopeQuery) {
        const scopeDropped =
          (capturedRouteScope.studyId &&
            capturedRouteScope.studyId !== intersected.studyId) ||
          (capturedRouteScope.siteId &&
            capturedRouteScope.siteId !== intersected.siteId) ||
          (capturedRouteScope.subjectId &&
            capturedRouteScope.subjectId !== intersected.subjectId);
        if (scopeDropped && typeof router?.replace === "function") {
          const nextQuery = { ...(route?.query || {}) };
          for (const k of [
            "studyId",
            "study_id",
            "study",
            "siteId",
            "site_id",
            "site",
            "subjectId",
            "subject_id",
            "subject",
            "participant",
          ]) {
            delete nextQuery[k];
          }
          if (intersected.studyId) nextQuery.studyId = intersected.studyId;
          if (intersected.siteId) nextQuery.siteId = intersected.siteId;
          if (intersected.subjectId) {
            nextQuery.subjectId = intersected.subjectId;
          } else {
            delete nextQuery.enrollmentId;
          }
          await router.replace({ query: nextQuery });
        }
      }
    } finally {
      handlingPersonaSwitch = false;
    }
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

  watch(
    () => authStore.isAuthenticated && onboardingSummary.value.isDrawerOpen,
    (open) => {
      if (open) hasActivatedChecklistDrawer.value = true;
    },
    { immediate: true }
  );
  watch(
    () => isCommandPaletteOpen.value && Boolean(authStore.isAuthenticated),
    (open) => {
      if (open) hasActivatedCommandPalette.value = true;
    },
    { immediate: true }
  );
  watch(
    isSignOutConfirmOpen,
    (open) => {
      if (open) hasActivatedSignOutModal.value = true;
    },
    { immediate: true }
  );
  watch(
    () => showOnboardingTour.value && isOnboardingTourActive.value,
    (active) => {
      if (active) hasActivatedOnboardingTour.value = true;
    },
    { immediate: true }
  );
  watch(showOnboardingTour, (allowed) => {
    if (!allowed) hasActivatedOnboardingTour.value = false;
  });
  watch(
    () => authStore.isAuthenticated,
    (authenticated) => {
      if (!authenticated) {
        hasActivatedOnboardingTour.value = false;
        hasActivatedChecklistDrawer.value = false;
        pendingChecklistOpen.value = false;
        hasActivatedCommandPalette.value = false;
      }
    }
  );

  function handleToggleChecklist() {
    const targetPinia = resolveStorePinia(authStore) || pinia;
    const mountedOnboarding = targetPinia?._s?.get("onboarding");
    if (
      mountedOnboarding &&
      typeof mountedOnboarding.toggleDrawer === "function"
    ) {
      hasActivatedChecklistDrawer.value = true;
      mountedOnboarding.toggleDrawer();
      return;
    }
    hasActivatedChecklistDrawer.value = true;
    pendingChecklistOpen.value = true;
  }

  function handleToggleContextualHelp() {
    const targetPinia = resolveStorePinia(authStore) || pinia;
    const mountedKnowledge = targetPinia?._s?.get("knowledge");
    if (
      mountedKnowledge &&
      typeof mountedKnowledge.toggleDrawer === "function"
    ) {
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

  function handleDemoReset(message) {
    statusAnnouncement.value = message;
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
      isCommandPaletteOpen.value = !isCommandPaletteOpen.value;
    }
  }

  watch(
    () => [authStore.isAuthenticated, authStore.identity?.tenantId],
    ([authenticated], [wasAuthenticated] = []) => {
      if (authenticated && typeof authStore.loadEntitlements === "function") {
        authStore.loadEntitlements();
      } else if (
        !authenticated &&
        wasAuthenticated &&
        (route?.meta?.requiresAuth ||
          route?.matched?.some((r) => r.meta?.requiresAuth))
      ) {
        router?.replace?.("/login");
      }
    }
  );
  watch(
    () => [authStore.currentPersona, normalizedRoles.value],
    () => {
      if (handlingPersonaSwitch) return;
      void checkActiveRouteAuth();
    }
  );
  watch(
    () => [
      authStore.isAuthenticated,
      authStore.activePlanBadge,
      route?.fullPath,
    ],
    () => {
      nextTick(syncHeaderHeight);
    }
  );

  onMounted(() => {
    window.addEventListener("keydown", handleGlobalKeydown);
    window.addEventListener("resize", handleViewportResize);
    document.addEventListener(
      "pointerdown",
      recordStickyChromePointerDown,
      true
    );
    document.addEventListener("focusin", handleGlobalFocusIn);
    syncHeaderHeight();
    const headerEl = shellHeaderCompRef.value?.getHeaderElement?.();
    if (typeof ResizeObserver !== "undefined" && headerEl) {
      headerResizeObserver = new ResizeObserver(() => syncHeaderHeight());
      headerResizeObserver.observe(headerEl, { box: "border-box" });
    }
    if (
      authStore.isAuthenticated &&
      typeof authStore.loadEntitlements === "function"
    ) {
      authStore.loadEntitlements();
    }
  });

  onUnmounted(() => {
    window.removeEventListener("keydown", handleGlobalKeydown);
    window.removeEventListener("resize", handleViewportResize);
    document.removeEventListener(
      "pointerdown",
      recordStickyChromePointerDown,
      true
    );
    document.removeEventListener("focusin", handleGlobalFocusIn);
    if (headerResizeObserver) {
      headerResizeObserver.disconnect();
      headerResizeObserver = null;
    }
    clearShellStickyHeaderHeight();
  });

  return {
    isCommandPaletteOpen,
    hasActivatedCommandPalette,
    pendingChecklistOpen,
    hasActivatedChecklistDrawer,
    hasActivatedOnboardingTour,
    hasActivatedSignOutModal,
    statusAnnouncement,
    effectiveHeaderHeight,
    isSignOutConfirmOpen,
    focusSkipTarget,
    onMenuStateChange,
    handlePersonaChange,
    handleLogin,
    handleRegister,
    handleLogout,
    confirmSignOut,
    cancelSignOut,
    handleToggleChecklist,
    handleToggleContextualHelp,
    handleDemoReset,
  };
}
