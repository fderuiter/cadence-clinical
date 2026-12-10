import {
  getCurrentInstance,
  inject,
  onMounted,
  onUnmounted,
  unref,
  watch,
  type Ref,
} from "vue";
import * as VueRouter from "vue-router";
import type { RouteLocationNormalized, Router } from "vue-router";
import { registerDraftSource } from "ui";
import {
  confirmDepartureOnce,
  DIRTY_BRANCH_BOUNDARY_KEY,
  nextDirtyParticipantId,
  provideDirtyBranchBoundary,
  useDirtyBranchBoundary,
  type DirtyBranchBoundary,
  type DirtyBranchParticipant,
  type UnsavedNavigationDialogCopy,
} from "./dirtyBranchRegistry";
import { shouldSuppressUnsavedNavigationGuard } from "./useRouteScopeSync";
import { useAuthStore } from "../stores/auth.js";

export {
  confirmDepartureOnce,
  DIRTY_BRANCH_BOUNDARY_KEY,
  provideDirtyBranchBoundary,
  useDirtyBranchBoundary,
  type DirtyBranchBoundary,
  type DirtyBranchParticipant,
  type UnsavedNavigationDialogCopy,
};

type MaybeFlag = boolean | Ref<boolean> | (() => boolean);

function resolveFlag(flag: MaybeFlag | undefined, fallback = false): boolean {
  if (flag === undefined) return fallback;
  return Boolean(typeof flag === "function" ? flag() : unref(flag));
}

export interface UseUnsavedNavigationGuardOptions {
  /** Human-readable context label for branch-wide dirty aggregation (e.g. "eCRF form", "EHR reconciliation drawer"). */
  contextLabel?: string | (() => string);
  /** Reactive flag or getter indicating unsaved in-memory or draft edits. */
  isDirty: MaybeFlag;
  /** Whether route and browser unload guards are active (defaults to true). */
  guardNavigation?: MaybeFlag;
  /** Whether to register with useSignOutGuard so sign-out prompts before clearing state (defaults to true). */
  guardSignOut?: boolean;
  /** Optional flush callback for persisted drafts before sign-out check (omit for memory-only edits). */
  flushDrafts?: () => void;
  /** Accessible modal dialog copy or resolver for ConfirmationDialogHost. */
  dialogCopy:
    | UnsavedNavigationDialogCopy
    | ((
        to: RouteLocationNormalized,
        from: RouteLocationNormalized
      ) => UnsavedNavigationDialogCopy | null);
  /** Predicate deciding whether leaving to another route should prompt when dirty. */
  shouldPromptOnLeave?: (
    to: RouteLocationNormalized,
    from: RouteLocationNormalized
  ) => boolean;
  /** Predicate deciding whether updating the current route should prompt when dirty. */
  shouldPromptOnUpdate?: (
    to: RouteLocationNormalized,
    from: RouteLocationNormalized
  ) => boolean;
  /** Optional cleanup callback invoked after the user confirms discarding unsaved edits. */
  onConfirmedDiscard?: (
    to?: RouteLocationNormalized,
    from?: RouteLocationNormalized
  ) => void;
}

function attachRouteHooks(params: {
  activeRouter: Router | null;
  shouldBlock: (to: RouteLocationNormalized) => boolean;
  shouldPromptOnLeave?: (
    to: RouteLocationNormalized,
    from: RouteLocationNormalized
  ) => boolean;
  shouldPromptOnUpdate?: (
    to: RouteLocationNormalized,
    from: RouteLocationNormalized
  ) => boolean;
  confirmNavigation: (
    to?: RouteLocationNormalized,
    from?: RouteLocationNormalized
  ) => Promise<boolean>;
}) {
  const {
    activeRouter,
    shouldBlock,
    shouldPromptOnLeave,
    shouldPromptOnUpdate,
    confirmNavigation,
  } = params;
  const evaluate = (
    to: RouteLocationNormalized,
    from: RouteLocationNormalized,
    predicate?: (
      to: RouteLocationNormalized,
      from: RouteLocationNormalized
    ) => boolean
  ) => {
    if (!shouldBlock(to)) return;
    if (predicate && !predicate(to, from)) return;
    return confirmNavigation(to, from).then((ok) => (ok ? undefined : false));
  };

  if (activeRouter && typeof activeRouter.beforeEach === "function") {
    const removeBeforeEach = activeRouter.beforeEach((to, from) => {
      const sameRoute = Boolean(to.name && to.name === from.name);
      return evaluate(
        to,
        from,
        sameRoute ? shouldPromptOnUpdate : shouldPromptOnLeave
      );
    });
    onUnmounted(removeBeforeEach);
    return;
  }
  if (typeof VueRouter.onBeforeRouteLeave === "function") {
    VueRouter.onBeforeRouteLeave((to, from) =>
      evaluate(to, from, shouldPromptOnLeave)
    );
  }
  if (
    "onBeforeRouteUpdate" in VueRouter &&
    typeof VueRouter.onBeforeRouteUpdate === "function"
  ) {
    VueRouter.onBeforeRouteUpdate((to, from) =>
      evaluate(to, from, shouldPromptOnUpdate)
    );
  }
}

/**
 * Reusable dirty-state navigation guard across standalone views, slide-over drawers, and Clinical Canvas workspaces (ADR-2671, WORK-FEAT-709).
 */
export function useUnsavedNavigationGuard(
  options: UseUnsavedNavigationGuardOptions
) {
  const instance = getCurrentInstance();
  const activeRouter = (instance?.appContext.config.globalProperties.$router ??
    null) as Router | null;
  const parentBoundary = instance
    ? inject(DIRTY_BRANCH_BOUNDARY_KEY, null)
    : null;
  let seenAuthenticated = false;
  try {
    const authStore = useAuthStore();
    seenAuthenticated = Boolean(authStore.isAuthenticated);
    watch(
      () => authStore.isAuthenticated,
      (authed) => {
        if (authed) {
          seenAuthenticated = true;
        }
      },
      { flush: "sync" }
    );
  } catch {
    seenAuthenticated = false;
  }

  function isGuardActive(): boolean {
    return resolveFlag(options.guardNavigation, true);
  }

  function resolveContextLabel(): string {
    if (typeof options.contextLabel === "function") {
      return options.contextLabel();
    }
    if (typeof options.contextLabel === "string" && options.contextLabel) {
      return options.contextLabel;
    }
    if (typeof options.dialogCopy !== "function" && options.dialogCopy?.title) {
      return options.dialogCopy.title;
    }
    return "Clinical form";
  }

  function resolveCopy(
    to?: RouteLocationNormalized,
    from?: RouteLocationNormalized
  ): UnsavedNavigationDialogCopy | null {
    if (typeof options.dialogCopy === "function") {
      return options.dialogCopy(
        to ?? ({ query: {}, params: {} } as RouteLocationNormalized),
        from ?? ({ query: {}, params: {} } as RouteLocationNormalized)
      );
    }
    return options.dialogCopy;
  }

  function shouldSuppressUnsavedGuard(to?: RouteLocationNormalized): boolean {
    try {
      const authStore = useAuthStore();
      if (authStore.isAuthenticated) {
        seenAuthenticated = true;
      }
      return shouldSuppressUnsavedNavigationGuard(
        {
          isAuthenticated: authStore.isAuthenticated || !seenAuthenticated,
          sessionExpired: authStore.sessionExpired,
          isLoggingOut: authStore.isLoggingOut,
        },
        to
      );
    } catch {
      return shouldSuppressUnsavedNavigationGuard(
        { isAuthenticated: true },
        to
      );
    }
  }

  function shouldBlockDeparture(to?: RouteLocationNormalized): boolean {
    return (
      isGuardActive() &&
      resolveFlag(options.isDirty) &&
      !shouldSuppressUnsavedGuard(to)
    );
  }

  async function confirmNavigation(
    to?: RouteLocationNormalized,
    from?: RouteLocationNormalized
  ): Promise<boolean> {
    const copy = resolveCopy(to, from);
    if (!copy) return true;
    const confirmed = await confirmDepartureOnce({
      title: copy.title,
      message: copy.message,
      confirmLabel: copy.confirmLabel ?? "Leave Without Saving",
      cancelLabel: copy.cancelLabel ?? "Stay",
    });
    if (confirmed) {
      options.onConfirmedDiscard?.(to, from);
      return true;
    }
    return false;
  }

  async function confirmDrawerClose(): Promise<boolean> {
    if (!shouldBlockDeparture()) return true;
    return confirmNavigation();
  }

  function handleBeforeUnload(event: BeforeUnloadEvent) {
    if (shouldBlockDeparture()) {
      event.preventDefault();
      event.returnValue = "";
      return "";
    }
  }

  const unregisterBranchParticipant = parentBoundary
    ? parentBoundary.register({
        id: nextDirtyParticipantId("dirty-participant"),
        label: resolveContextLabel,
        isDirty: () => resolveFlag(options.isDirty),
        isActive: isGuardActive,
        getDialogCopy: (to, from) => resolveCopy(to, from),
        onConfirmedDiscard: (to, from) => {
          options.onConfirmedDiscard?.(to, from);
        },
      })
    : null;

  if (instance) {
    attachRouteHooks({
      activeRouter,
      shouldBlock: shouldBlockDeparture,
      shouldPromptOnLeave: options.shouldPromptOnLeave,
      shouldPromptOnUpdate: options.shouldPromptOnUpdate,
      confirmNavigation,
    });
  }

  const unregisterSignOut =
    options.guardSignOut === false
      ? null
      : registerDraftSource({
          flush: options.flushDrafts,
          hasDrafts: () => resolveFlag(options.isDirty),
        });

  if (instance) {
    onMounted(() => {
      if (typeof window !== "undefined") {
        window.addEventListener("beforeunload", handleBeforeUnload);
      }
    });
    onUnmounted(() => {
      if (typeof window !== "undefined") {
        window.removeEventListener("beforeunload", handleBeforeUnload);
      }
      unregisterBranchParticipant?.();
      unregisterSignOut?.();
    });
  }

  return {
    confirmDrawerClose,
    confirmNavigation,
    handleBeforeUnload,
    shouldSuppressUnsavedGuard,
    unregisterSignOut,
  };
}
