import { onMounted, onUnmounted, watch, type ComputedRef, type Ref } from "vue";
import type { RouteLocationNormalizedLoaded, Router } from "vue-router";
import {
  workspaceDestinationRegistry,
  type CadenceRootProduct,
  type CadenceStaffProduct,
} from "../router/destinationRegistry";
import { isDemoBuild } from "../utils/demoMode.js";

/**
 * Product-scoped GxP capabilities checked when revalidating whether the caller
 * still holds an active grant for the current product workspace and site/study.
 */
export const PRODUCT_SCOPE_CAPABILITIES: Readonly<
  Record<CadenceStaffProduct, readonly string[]>
> = Object.freeze({
  blueprint: Object.freeze([
    "blueprint.compilations.read",
    "blueprint.amendments.read",
  ]),
  folio: Object.freeze([
    "folio.subjects.read",
    "folio.esource.read",
    "folio.coding.read",
  ]),
  atlas: Object.freeze([
    "atlas.monitoring.read",
    "atlas.documents.read",
    "atlas.startup.read",
    "atlas.delegation.read",
  ]),
  beacon: Object.freeze([
    "beacon.subjects.read",
    "beacon.epro.read",
    "beacon.consent.manage",
  ]),
  assure: Object.freeze([
    "assure.ctq.read",
    "assure.capa.read",
    "assure.disposition.read",
    "assure.kri.read",
    "assure.inspection.export",
  ]),
});

interface AuthorityEvaluateResponse {
  capabilities?: Record<string, boolean>;
}

function buildEvaluatePayload(
  activeContext: {
    readonly studyCode?: string;
    readonly siteId?: string;
  },
  productCapabilities: readonly string[]
) {
  const siteCode =
    activeContext.siteId && activeContext.siteId !== "*"
      ? activeContext.siteId
      : undefined;
  return {
    capabilities: [...productCapabilities],
    study_code: activeContext.studyCode || undefined,
    site_code: siteCode,
  };
}

function applyAuthorityEvaluationResult(
  evaluated: Record<string, boolean> | undefined,
  productCapabilities: readonly string[],
  scopeTarget: { readonly department: string; readonly siteId: string }
): void {
  if (!evaluated || typeof evaluated !== "object") return;
  const hasAnyPermitted = productCapabilities.some(
    (capability) => evaluated[capability] === true
  );
  if (hasAnyPermitted) {
    workspaceDestinationRegistry.clearScopeRevocation(scopeTarget);
  } else {
    workspaceDestinationRegistry.revokeGrant(
      scopeTarget,
      Date.now(),
      "authority-revalidation-denied"
    );
  }
}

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
 * revocations (from explicit HTTP 403 revocation signals, window focus, and
 * OIDC token refreshes) and announces redirects via the shell's
 * `aria-live="polite"` status region (WORK-NFR-701).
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
      if (!authenticated) {
        workspaceDestinationRegistry.clearRevocations();
        return;
      }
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
    const productCapabilities = activeContext
      ? PRODUCT_SCOPE_CAPABILITIES[
          activeContext.department as CadenceStaffProduct
        ]
      : undefined;
    if (!activeContext || !productCapabilities?.length) return;

    revalidationInFlight = true;
    try {
      const { requestGatewayJson } = await import("../api/gatewayTransport");
      const response = await requestGatewayJson<AuthorityEvaluateResponse>(
        "/api/v1/core/authority/evaluate",
        {
          method: "POST",
          body: buildEvaluatePayload(activeContext, productCapabilities),
        }
      );
      applyAuthorityEvaluationResult(
        response?.capabilities,
        productCapabilities,
        {
          department: activeContext.department,
          siteId: activeContext.siteId,
        }
      );
    } catch {
      // Explicit HTTP 403 revocation signals are propagated via revocationBridge;
      // transient transport errors fail safely without permanently evicting the session.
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
        workspaceDestinationRegistry.clearRevocations();
        void revalidateActiveScopeAuthority();
      }
    }
  );
}
