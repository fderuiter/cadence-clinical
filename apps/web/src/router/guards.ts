import { getActivePinia } from "pinia";
import type {
  RouteLocationNormalized,
  RouteLocationRaw,
  Router,
} from "vue-router";
import { TOKEN_MIN_VALIDITY_SECONDS } from "../api/authorization.js";
import {
  hasRequiredRole,
  resolveActiveWorkspaceScope,
} from "../canvas/paletteScope";
import { getRegisteredI18nApp } from "../i18n/runtime.js";
import { useAuthStore } from "../stores/auth";
import { isScreenAvailable } from "./availability";
import {
  resolveProductFromRoute,
  workspaceDestinationRegistry,
} from "./destinationRegistry";
import { normalizeRouteQueryValue } from "./scrollBehavior";

interface RouteLike {
  path?: string;
  matched?: ReadonlyArray<{ meta?: Record<string, unknown> }>;
  meta?: Record<string, unknown>;
}

function readRequiresRole(
  meta: Record<string, unknown> | undefined
): readonly string[] {
  const raw = meta?.requiresRole;
  return Array.isArray(raw) ? (raw as readonly string[]) : [];
}

export function getRouteRequiredRoles(
  routeOrTarget: RouteLike | null | undefined
): readonly string[] {
  const matched = routeOrTarget?.matched;
  const roles = matched?.length
    ? matched.flatMap((r) => readRequiresRole(r.meta))
    : [];
  return roles.length ? roles : readRequiresRole(routeOrTarget?.meta);
}

export function isRouteAuthorizedForRoles(
  routeOrTarget: RouteLike | null | undefined,
  userRoles: readonly string[] | null | undefined
): boolean {
  const req = getRouteRequiredRoles(routeOrTarget);
  return !req.length || hasRequiredRole(userRoles || [], req);
}

async function ensureAuthenticatedSession(
  authStore: ReturnType<typeof useAuthStore>,
  to: RouteLocationNormalized
): Promise<RouteLocationRaw | null> {
  if (authStore.identityReadiness && authStore.identityReadiness !== "ready") {
    return { path: "/login", query: { redirect: to.fullPath } };
  }
  if (authStore.isAuthenticated) {
    try {
      await authStore.refresh(TOKEN_MIN_VALIDITY_SECONDS);
    } catch (err) {
      console.error("Keycloak session could not be refreshed:", err);
    }
  }
  if (!authStore.isAuthenticated) {
    return { path: "/login", query: { redirect: to.fullPath } };
  }
  if (authStore.needsTrialOnboarding && to.name !== "trial-onboarding") {
    return { name: "trial-onboarding" };
  }
  return null;
}

async function resolveRegistryDestinationRedirect(
  authStore: ReturnType<typeof useAuthStore>,
  to: RouteLocationNormalized,
  routeName: string,
  activeContext: Parameters<typeof workspaceDestinationRegistry.resolve>[1]
): Promise<RouteLocationRaw | false | null> {
  if (workspaceDestinationRegistry.isScopeRevoked(activeContext)) {
    return {
      path: workspaceDestinationRegistry.findAuthorizedRecoveryPath(
        activeContext.roles
      ),
    };
  }
  const loadResult = await workspaceDestinationRegistry.openDestination(
    routeName,
    activeContext,
    async () => {
      if (isScreenAvailable(routeName)) {
        await ensureRouteI18n(to);
      }
      return true;
    },
    {
      verifyGrant: (_decl, ctx) =>
        authStore.isAuthenticated &&
        !workspaceDestinationRegistry.isScopeRevoked(ctx),
    }
  );
  if (loadResult.status === "denied") {
    console.warn(
      `User does not have required roles for destination: ${routeName}`
    );
    return { path: "/forbidden" };
  }
  if (loadResult.status === "unavailable") {
    return {
      name: "unavailable",
      query: { screen: routeName, recovery: loadResult.recoveryPath },
    };
  }
  if (loadResult.status === "revoked") {
    return { path: loadResult.recoveryPath };
  }
  if (loadResult.status === "discarded") {
    return false;
  }
  return null;
}

function buildActiveDestinationContext(
  authStore: ReturnType<typeof useAuthStore>,
  to: RouteLocationNormalized
) {
  const scope = resolveActiveWorkspaceScope(
    to,
    getActivePinia()?.state.value?.studyCanvas
  );
  return {
    tenantId: authStore.identity?.tenantId || "default",
    department: resolveProductFromRoute(to),
    siteId: scope.siteId || "*",
    studyCode: scope.studyCode || "",
    subjectCode: scope.subjectCode || "",
    roles: authStore.normalizedRoles || [],
  };
}

async function authorizeAuthenticatedDestination(
  authStore: ReturnType<typeof useAuthStore>,
  to: RouteLocationNormalized
): Promise<{
  redirect: RouteLocationRaw | false | null;
  handledByRegistry: boolean;
}> {
  const activeContext = buildActiveDestinationContext(authStore, to);

  const routeName = typeof to.name === "string" ? to.name : "";
  if (routeName && workspaceDestinationRegistry.hasDestinationKey(routeName)) {
    const redirect = await resolveRegistryDestinationRedirect(
      authStore,
      to,
      routeName,
      activeContext
    );
    return { redirect, handledByRegistry: true };
  }

  workspaceDestinationRegistry.setActiveContext(activeContext);

  // Fallback role-based authorization guard for non-registry routes (e.g. Tier 3 preview routes)
  const requiredRoles = getRouteRequiredRoles(to);
  if (
    requiredRoles.length > 0 &&
    !hasRequiredRole(authStore.normalizedRoles, requiredRoles)
  ) {
    console.warn(
      `User does not have required roles: ${requiredRoles.join(", ")}`
    );
    return { redirect: { path: "/forbidden" }, handledByRegistry: false };
  }
  return { redirect: null, handledByRegistry: false };
}

function buildUnknownDestinationRedirect(
  authStore: ReturnType<typeof useAuthStore>
): RouteLocationRaw {
  const unknownResolution = workspaceDestinationRegistry.resolve("unknown", {
    tenantId: authStore.identity?.tenantId || "default",
    department: "*",
    siteId: "*",
    roles: authStore.normalizedRoles || [],
  });
  const recoveryPath =
    unknownResolution.status === "unavailable"
      ? unknownResolution.recoveryPath
      : "/overview";
  return {
    name: "unavailable",
    query: { screen: "unknown", recovery: recoveryPath },
  };
}

function firstNormalizedQueryValue(...candidates: unknown[]): string {
  for (const candidate of candidates) {
    const normalized = normalizeRouteQueryValue(candidate);
    if (normalized) return normalized;
  }
  return "";
}

function buildUnavailableScreenRedirect(
  to: RouteLocationNormalized
): RouteLocationRaw {
  const q = to.query || {};
  const studyId = firstNormalizedQueryValue(
    q.studyId,
    q.study,
    to.params?.studyCode
  );
  const siteId = firstNormalizedQueryValue(q.siteId, q.site);
  const rawSubj = firstNormalizedQueryValue(q.subjectId, q.subject);
  const subjectId = rawSubj && !rawSubj.includes(":") ? rawSubj : "";
  const participant = subjectId ? "" : normalizeRouteQueryValue(q.participant);
  const query: Record<string, string> = { screen: String(to.name) };
  if (studyId) query.studyId = studyId;
  if (siteId) query.siteId = siteId;
  if (subjectId) query.subjectId = subjectId;
  else if (participant) query.participant = participant;
  return { name: "unavailable", query };
}

async function ensureRouteI18n(to: RouteLocationNormalized): Promise<void> {
  const requiresI18n = to.matched.some((record) => record.meta?.requiresI18n);
  if (!requiresI18n) return;
  const requestedLocale =
    typeof to.query?.lang === "string" ? to.query.lang.trim() : undefined;
  const { ensureI18nInstalled } = await import("../i18n/index.js");
  await ensureI18nInstalled(getRegisteredI18nApp(), requestedLocale);
}

export function installRouterGuards(router: Router): void {
  // OIDC & RBAC navigation guard. Sessions come only from Keycloak: an
  // unauthenticated user, or one whose token can no longer be refreshed, is sent
  // to the sign-in page.
  router.beforeEach(async (to) => {
    const authStore = useAuthStore();
    const requiresAuth = to.matched.some((record) => record.meta.requiresAuth);
    let handledByRegistry = false;

    if (requiresAuth) {
      const authRedirect = await ensureAuthenticatedSession(authStore, to);
      if (authRedirect) return authRedirect;

      const authzOutcome = await authorizeAuthenticatedDestination(
        authStore,
        to
      );
      if (authzOutcome.redirect !== null) return authzOutcome.redirect;
      handledByRegistry = authzOutcome.handledByRegistry;
    }

    if (to.matched.length === 0) {
      return buildUnknownDestinationRedirect(authStore);
    }

    if (to.name && !isScreenAvailable(String(to.name))) {
      return buildUnavailableScreenRedirect(to);
    }

    if (!handledByRegistry) {
      await ensureRouteI18n(to);
    }
  });

  router.afterEach((to) => {
    if (typeof document !== "undefined") {
      document.documentElement.dataset.cadenceProduct =
        resolveProductFromRoute(to);
    }
  });
}
