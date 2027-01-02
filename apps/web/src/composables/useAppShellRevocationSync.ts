import { onMounted, onUnmounted, watch, type ComputedRef, type Ref } from "vue";
import type { RouteLocationNormalizedLoaded, Router } from "vue-router";
import {
  workspaceDestinationRegistry,
  type CadenceRootProduct,
} from "../router/destinationRegistry";
import { isDemoBuild } from "../utils/demoMode.js";

export interface AppShellRevocationSyncOptions {
  authStore: {
    isAuthenticated: boolean;
    accessToken?: string | null;
    identity?: { tenantId?: string } | null;
  };
  route: RouteLocationNormalizedLoaded;
  router: Router;
  activeProduct: ComputedRef<CadenceRootProduct>;
  activeStudyCode: ComputedRef<string>;
  workspaceScope: ComputedRef<{ siteId?: string; subjectCode?: string }>;
  normalizedRoles: ComputedRef<readonly string[]>;
  statusAnnouncement: Ref<string>;
}

/**
 * Keeps the active workspace shell synchronized with destination scope
 * revocations (from HTTP 403 interceptors, window focus, and OIDC token
 * refreshes) and announces redirects via the shell's `aria-live="polite"`
 * status region (WORK-NFR-701).
 */
export function useAppShellRevocationSync(
  options: AppShellRevocationSyncOptions
): void {
  const {
    authStore,
    route,
    router,
    activeProduct,
    activeStudyCode,
    workspaceScope,
    normalizedRoles,
    statusAnnouncement,
  } = options;

  function redirectOnActiveScopeRevocation(): void {
    if (!authStore.isAuthenticated) return;
    const recoveryPath =
      workspaceDestinationRegistry.findAuthorizedRecoveryPath(
        normalizedRoles.value
      );
    statusAnnouncement.value =
      "Access grant changed for the active workspace scope; redirecting to an authorized destination.";
    if (route?.path !== recoveryPath) {
      void router?.replace?.(recoveryPath);
    }
  }

  watch(
    () => [
      authStore.isAuthenticated,
      authStore.identity?.tenantId,
      activeProduct.value,
      activeStudyCode.value,
      workspaceScope.value.siteId,
      workspaceScope.value.subjectCode,
      normalizedRoles.value.join(","),
    ],
    ([authenticated]) => {
      if (!authenticated) return;
      const nextContext = {
        tenantId: authStore.identity?.tenantId || "default",
        department: activeProduct.value,
        siteId: workspaceScope.value.siteId || "*",
        studyCode: activeStudyCode.value || "",
        subjectCode: workspaceScope.value.subjectCode || "",
        roles: normalizedRoles.value,
      };
      workspaceDestinationRegistry.setActiveContext(nextContext);
      if (workspaceDestinationRegistry.isScopeRevoked(nextContext)) {
        redirectOnActiveScopeRevocation();
      }
    },
    { immediate: true }
  );

  let unsubscribeRevocations: (() => void) | null = null;
  let revalidationInFlight = false;

  async function revalidateActiveScopeAuthority(): Promise<void> {
    if (
      revalidationInFlight ||
      !authStore.isAuthenticated ||
      isDemoBuild() ||
      activeProduct.value === "core"
    ) {
      return;
    }
    const activeContext = workspaceDestinationRegistry.getActiveContext();
    if (!activeContext) return;
    revalidationInFlight = true;
    try {
      const { requestGatewayJson } = await import("../api/gatewayTransport");
      await requestGatewayJson("/api/v1/core/authority/evaluate", {
        method: "POST",
        body: {
          capabilities: ["core.authority.read"],
          studyCode: activeContext.studyCode || undefined,
          siteId:
            activeContext.siteId && activeContext.siteId !== "*"
              ? activeContext.siteId
              : undefined,
        },
      });
    } catch {
      // HTTP 403 revocations are propagated via revocationBridge.
    } finally {
      revalidationInFlight = false;
    }
  }

  function handleWindowFocus(): void {
    void revalidateActiveScopeAuthority();
  }

  onMounted(() => {
    unsubscribeRevocations = workspaceDestinationRegistry.subscribeRevocations(
      (event) => {
        if (!authStore.isAuthenticated) return;
        const currentSiteId = workspaceScope.value.siteId || "*";
        const deptMatches =
          event.department === "*" || event.department === activeProduct.value;
        const siteMatches =
          event.siteId === "*" || event.siteId === currentSiteId;
        if (deptMatches && siteMatches) {
          redirectOnActiveScopeRevocation();
        }
      }
    );
    if (typeof window !== "undefined") {
      window.addEventListener("focus", handleWindowFocus);
    }
  });

  onUnmounted(() => {
    unsubscribeRevocations?.();
    unsubscribeRevocations = null;
    if (typeof window !== "undefined") {
      window.removeEventListener("focus", handleWindowFocus);
    }
  });

  watch(
    () => authStore.accessToken,
    (nextToken, prevToken) => {
      if (nextToken && prevToken && nextToken !== prevToken) {
        void revalidateActiveScopeAuthority();
      }
    }
  );
}
