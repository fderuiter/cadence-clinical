import { getActivePinia } from "pinia";
import type {
  NavigationGuardWithThis,
  RouteLocation,
  RouteLocationNormalized,
  RouteLocationRaw,
  RouteMeta,
  RouteRecordRaw,
  RouteRecordRedirectOption,
} from "vue-router";
import { resolveActiveWorkspaceScope } from "../canvas/paletteScope";
import { useAuthStore } from "../stores/auth";
import { isDemoBuild } from "../utils/demoMode.js";
import { normalizeRouteQueryValue } from "./scrollBehavior";
import type {
  AdmittedDestinationDeclaration,
  CadenceRootProduct,
  CadenceStaffProduct,
} from "./workspaceRoles";

export const EMPTY_REDIRECT_VIEW = { render: () => null };

type ProductLandingResolver = (
  product: CadenceStaffProduct,
  roles: readonly string[]
) => AdmittedDestinationDeclaration | null;

let productLandingResolver: ProductLandingResolver | null = null;
let discoveredRoutes: readonly RouteRecordRaw[] = [];

export function registerProductLandingResolver(
  resolver: ProductLandingResolver
): void {
  productLandingResolver = resolver;
}

export function registerDiscoveredRoutes(
  routes: readonly RouteRecordRaw[]
): void {
  discoveredRoutes = routes;
}

export function getDiscoveredRoutes(): readonly RouteRecordRaw[] {
  return discoveredRoutes;
}

const SITE_LANDING_SENTINEL = "__site_landing__";

const LANDING_ROUTE_RULES: readonly (readonly [readonly string[], string])[] = [
  [["sponsor_designer"], "mdr"],
  [["site_investigator", "crc", "trial_coordinator"], SITE_LANDING_SENTINEL],
  [["cra", "monitor"], "ctms"],
  [["data_manager"], "rules"],
  [["safety_officer", "safety_physician", "qppv"], "safety"],
  [["auditor", "tmf_auditor"], "audit"],
];

// The screen each role lands on when opening "/".
export function landingRouteFor(activeGrants: readonly string[]): string {
  for (const [matchingGrants, target] of LANDING_ROUTE_RULES) {
    if (matchingGrants.some((grant) => activeGrants.includes(grant))) {
      if (target === SITE_LANDING_SENTINEL) {
        return isDemoBuild() ? "ecrf" : "study";
      }
      return target;
    }
  }
  return "mdr";
}

export function primaryFallbackScreens(): Set<string> {
  return isDemoBuild()
    ? new Set(["ecrf", "ctms", "ssu"])
    : new Set(["study", "ctms", "ssu"]);
}

export function forwardScopeRedirect(
  targetPath: string
): NavigationGuardWithThis<undefined> {
  return (to: RouteLocationNormalized): RouteLocationRaw => ({
    path: targetPath,
    query: { ...(to.query || {}) },
  });
}

export function legacyRedirectRoute(
  path: string,
  name: string,
  targetPath: string,
  product: CadenceRootProduct,
  requiresRole?: readonly string[] | null,
  extraMeta?: RouteMeta
): RouteRecordRaw {
  return {
    path,
    name,
    component: EMPTY_REDIRECT_VIEW,
    beforeEnter: forwardScopeRedirect(targetPath),
    meta: {
      requiresAuth: true,
      product,
      ...(requiresRole ? { requiresRole } : {}),
      ...(extraMeta || {}),
    },
  };
}

export function redirectToCanvasSection(
  stage: string,
  section: string
): NavigationGuardWithThis<undefined> {
  return (to: RouteLocationNormalized): RouteLocationRaw => {
    const scope = resolveActiveWorkspaceScope(
      to,
      getActivePinia()?.state.value?.studyCanvas
    );
    const q = to.query || {};
    const rawCode =
      normalizeRouteQueryValue(q.studyCode) ||
      normalizeRouteQueryValue(q.studyId) ||
      scope.studyCode;
    const rawSite =
      normalizeRouteQueryValue(q.site) ||
      normalizeRouteQueryValue(q.siteId) ||
      scope.siteId;
    const nextQuery: Record<string, unknown> = { ...q, stage, section };
    const subj = normalizeRouteQueryValue(nextQuery.subjectId);
    if (!nextQuery.participant && subj) nextQuery.participant = subj;
    delete nextQuery.studyCode;
    delete nextQuery.studyId;
    delete nextQuery.siteId;
    delete nextQuery.subjectId;
    if (rawSite) nextQuery.site = rawSite;
    return rawCode
      ? {
          name: "study",
          params: { studyCode: rawCode },
          query: nextQuery as RouteLocationNormalized["query"],
        }
      : {
          name: "study",
          query: nextQuery as RouteLocationNormalized["query"],
        };
  };
}

export function resolveProductRootRedirect(
  product: CadenceStaffProduct,
  fallbackPath: string
): RouteRecordRedirectOption {
  return (to: RouteLocation): RouteLocationRaw => {
    const authStore = useAuthStore();
    const roles = authStore.normalizedRoles || [];
    const landing = productLandingResolver
      ? productLandingResolver(product, roles)
      : null;
    return {
      path: landing ? landing.path : fallbackPath,
      query: { ...to.query },
    };
  };
}
