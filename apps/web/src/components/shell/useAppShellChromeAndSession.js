import {
  computed,
  nextTick,
  onMounted,
  onUnmounted,
  reactive,
  ref,
  shallowRef,
  watch,
} from "vue";
import {
  alignElementBelowStickyChrome,
  clearShellStickyHeaderHeight,
  ensureFocusedElementClearsStickyChrome,
  recordStickyChromePointerDown,
  syncRootStickyChromeOffset,
  updateShellStickyHeaderHeight,
} from "../../utils/stickyChromeOffset";

const loadedAuthChromeModule = shallowRef(null);
let authChromePromise = null;

function ensureAuthenticatedChromeLoaded() {
  if (loadedAuthChromeModule.value) {
    return Promise.resolve(loadedAuthChromeModule.value);
  }
  if (!authChromePromise) {
    authChromePromise = import("./authenticatedWorkspaceChrome.js").then(
      (mod) => {
        loadedAuthChromeModule.value = mod;
        return mod;
      }
    );
  }
  return authChromePromise;
}

if (import.meta.env?.MODE === "test") {
  const preload = ensureAuthenticatedChromeLoaded();
  const pending = (globalThis.__CADENCE_LAZY_OVERLAY_PROMISES__ ??= new Set());
  pending.add(preload);
  preload.finally(() => {
    pending.delete(preload);
  });
}

export function useAppShellChromeAndSession({
  authStore,
  route,
  router,
  publicHeaderRef,
  authChromeRef,
}) {
  const headerHeight = ref(48);
  const effectiveHeaderHeight = ref(48);
  let headerResizeObserver = null;

  const overlayState = reactive({
    activeTab: "study",
    showOnboardingTour: false,
    hasActivatedOnboardingTour: false,
    hasActivatedChecklistDrawer: false,
    pendingChecklistOpen: false,
    isCommandPaletteOpen: false,
    hasActivatedCommandPalette: false,
    hasActivatedSignOutModal: false,
    isSignOutConfirmOpen: false,
    confirmSignOut: () => {},
    cancelSignOut: () => {},
  });

  watch(
    () => Boolean(authStore.isAuthenticated),
    (authenticated) => {
      if (authenticated) {
        void ensureAuthenticatedChromeLoaded();
      }
    },
    { immediate: true }
  );

  const showAuthenticatedChrome = computed(() =>
    Boolean(authStore.isAuthenticated && loadedAuthChromeModule.value)
  );

  function focusSkipTarget(targetId) {
    const target =
      document.getElementById(targetId) ||
      document.getElementById("main-content");
    if (!target) return;
    if (!target.hasAttribute("tabindex")) {
      target.setAttribute("tabindex", "-1");
    }
    alignElementBelowStickyChrome(target);
    try {
      target.focus({ preventScroll: true });
    } catch {
      target.focus();
    }
    ensureFocusedElementClearsStickyChrome(target, { programmatic: true });
  }

  function getActiveHeaderElement() {
    return authChromeRef.value?.getHeaderElement?.() || publicHeaderRef.value;
  }

  function syncHeaderHeight() {
    const el = getActiveHeaderElement();
    if (el && typeof el.getBoundingClientRect === "function") {
      const measured = Math.round(el.getBoundingClientRect().height);
      if (measured > 0) {
        headerHeight.value = measured;
      }
    }
    const synced = updateShellStickyHeaderHeight(headerHeight.value);
    effectiveHeaderHeight.value = synced.shellHeight;
  }

  function bindHeaderResizeObserver() {
    if (headerResizeObserver) {
      headerResizeObserver.disconnect();
      headerResizeObserver = null;
    }
    syncHeaderHeight();
    const headerEl = getActiveHeaderElement();
    if (typeof ResizeObserver !== "undefined" && headerEl) {
      headerResizeObserver = new ResizeObserver(() => syncHeaderHeight());
      headerResizeObserver.observe(headerEl, { box: "border-box" });
    }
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
    () => [
      authStore.isAuthenticated,
      authStore.activePlanBadge,
      route?.fullPath,
    ],
    () => {
      nextTick(syncHeaderHeight);
    }
  );

  watch(showAuthenticatedChrome, () => {
    nextTick(bindHeaderResizeObserver);
  });

  onMounted(() => {
    window.addEventListener("resize", handleViewportResize);
    document.addEventListener(
      "pointerdown",
      recordStickyChromePointerDown,
      true
    );
    document.addEventListener("focusin", handleGlobalFocusIn);
    bindHeaderResizeObserver();
    if (
      authStore.isAuthenticated &&
      typeof authStore.loadEntitlements === "function"
    ) {
      authStore.loadEntitlements();
    }
  });

  onUnmounted(() => {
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
    loadedAuthChromeModule,
    showAuthenticatedChrome,
    overlayState,
    effectiveHeaderHeight,
    focusSkipTarget,
    onMenuStateChange,
    handleLogin,
    handleRegister,
  };
}
