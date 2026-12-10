import { getActivePinia } from "pinia";
import {
  createRouter,
  createWebHashHistory,
  createWebHistory,
} from "vue-router";
import { TOKEN_MIN_VALIDITY_SECONDS } from "../api/authorization.js";
import {
  hasRequiredRole,
  resolveActiveWorkspaceScope,
} from "../canvas/paletteScope";
import { getRegisteredI18nApp } from "../i18n/runtime.js";
import { useAuthStore } from "../stores/auth";
import { readPassiveOnboardingBypassOverview } from "../stores/onboardingSummary.js";
import { isDemoBuild } from "../utils/demoMode.js";
import {
  FOCUS_RING_CLEARANCE_PX,
  getActiveStickyChromeHeightPx,
} from "../utils/stickyChromeOffset";
import { AVAILABLE_SCREENS, isScreenAvailable } from "./availability";
import {
  AUDIT_ROLES,
  CEC_ADJUDICATION_ROLES,
  CLINICAL_OPERATIONS_ROLES,
  CTMS_ROUTE_ROLES,
  DATA_GOVERNANCE_ROLES,
  DESIGNER_ADMIN_ROLES,
  DEVICE_INVESTIGATION_ROLES,
  ECRF_ROUTE_ROLES,
  ETMF_ROUTE_ROLES,
  EXPORT_ROUTE_ROLES,
  OBSERVATION_ROUTE_ROLES,
  QUALITY_ROLES,
  SSU_ROUTE_ROLES,
  STUDY_CLOSEOUT_READ_ROLES,
  resolveProductFromRoute,
  workspaceDestinationRegistry,
} from "./destinationRegistry";

/**
 * Seeding Gap Documentation Resolved:
 * The "Sponsor Designer" role has been successfully seeded in the Keycloak realm configuration
 * (`cadence-realm.json`) and is centrally mapped in the OIDC normalizer.
 */

export { hasRequiredRole };

export function getRouteRequiredRoles(routeOrTarget) {
  const matched = routeOrTarget?.matched;
  const roles = matched?.length
    ? matched.flatMap((r) => r.meta?.requiresRole || [])
    : [];
  return roles.length ? roles : routeOrTarget?.meta?.requiresRole || [];
}

export function isRouteAuthorizedForRoles(routeOrTarget, userRoles) {
  const req = getRouteRequiredRoles(routeOrTarget);
  return !req.length || hasRequiredRole(userRoles || [], req);
}

// The screen each role lands on when opening "/".
function landingRouteFor(roles) {
  if (roles.includes("sponsor_designer")) return "mdr";
  if (
    roles.includes("site_investigator") ||
    roles.includes("crc") ||
    roles.includes("trial_coordinator")
  ) {
    return isDemoBuild() ? "ecrf" : "study";
  }
  if (roles.includes("cra") || roles.includes("monitor")) return "ctms";
  if (roles.includes("data_manager")) return "rules";
  if (
    roles.includes("safety_officer") ||
    roles.includes("safety_physician") ||
    roles.includes("qppv")
  ) {
    return "safety";
  }
  if (roles.includes("auditor") || roles.includes("tmf_auditor")) {
    return "audit";
  }
  return "mdr";
}

function primaryFallbackScreens() {
  return isDemoBuild()
    ? new Set(["ecrf", "ctms", "ssu"])
    : new Set(["study", "ctms", "ssu"]);
}

const EMPTY_REDIRECT_VIEW = { render: () => null };

function legacyRedirectRoute(
  path,
  name,
  targetPath,
  product,
  requiresRole,
  extraMeta
) {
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

function forwardScopeRedirect(targetPath) {
  return (to) => ({
    path: targetPath,
    query: { ...(to.query || {}) },
  });
}

function redirectToCanvasSection(stage, section) {
  return (to) => {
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
    const nextQuery = { ...q, stage, section };
    const subj = normalizeRouteQueryValue(nextQuery.subjectId);
    if (!nextQuery.participant && subj) nextQuery.participant = subj;
    delete nextQuery.studyCode;
    delete nextQuery.studyId;
    delete nextQuery.siteId;
    delete nextQuery.subjectId;
    if (rawSite) nextQuery.site = rawSite;
    return rawCode
      ? { name: "study", params: { studyCode: rawCode }, query: nextQuery }
      : { name: "study", query: nextQuery };
  };
}

function resolveProductRootRedirect(product, fallbackPath) {
  return (to) => {
    const authStore = useAuthStore();
    const roles = authStore.normalizedRoles || [];
    const landing = workspaceDestinationRegistry.resolveProductLanding(
      product,
      roles
    );
    return {
      path: landing ? landing.path : fallbackPath,
      query: { ...to.query },
    };
  };
}

const routes = [
  {
    path: "/",
    name: "landing",
    redirect: () => {
      const authStore = useAuthStore();
      if (!authStore.isAuthenticated) {
        return "/login";
      }
      if (authStore.needsTrialOnboarding) {
        return { name: "trial-onboarding" };
      }
      if (
        !readPassiveOnboardingBypassOverview(
          getActivePinia(),
          authStore.currentPersona
        )
      ) {
        return { name: "overview" };
      }
      const roles = authStore.normalizedRoles || [];
      const preferred = landingRouteFor(roles);
      if (isScreenAvailable(preferred)) {
        return { name: preferred };
      }
      // The preferred screen has no .NET backend yet: land on the first
      // role-authorized primary workflow screen that does, or open the study
      // workspace so every authenticated persona lands on a live screen.
      const fallbackScreens = primaryFallbackScreens();
      const fallback = routes.find(
        (route) =>
          fallbackScreens.has(route.name) &&
          AVAILABLE_SCREENS.has(route.name) &&
          (!route.meta?.requiresRole?.length ||
            hasRequiredRole(roles, route.meta.requiresRole))
      );
      if (fallback) {
        return { name: fallback.name };
      }
      return isScreenAvailable("study")
        ? { name: "study" }
        : { name: "unavailable" };
    },
  },
  {
    path: "/overview",
    name: "overview",
    component: () => import("../views/OverviewView.vue"),
    meta: { requiresAuth: true },
  },
  {
    path: "/plans",
    name: "plans",
    component: () => import("../views/PlansView.vue"),
    meta: { requiresAuth: false },
  },
  {
    path: "/onboarding/trial",
    name: "trial-onboarding",
    component: () => import("../views/TrialSetupView.vue"),
    meta: { requiresAuth: true },
  },
  {
    path: "/login",
    name: "login",
    component: () => import("../views/LoginView.vue"),
    meta: { requiresAuth: false },
  },
  {
    path: "/forbidden",
    name: "forbidden",
    component: () => import("../views/ForbiddenView.vue"),
    meta: { requiresAuth: false },
  },
  {
    path: "/unavailable",
    name: "unavailable",
    component: () => import("../views/UnavailableView.vue"),
    meta: { requiresAuth: false },
  },
  {
    // The Clinical Canvas (docs/ux/CLINICAL_CANVAS.md): one study, lifecycle navigation, three panes.
    path: "/studies/:studyCode?",
    alias: ["/blueprint/studies/:studyCode?"],
    name: "study",
    component: () => import("../views/StudyCanvasView.vue"),
    meta: { requiresAuth: true, layout: "canvas", product: "blueprint" },
  },
  // Canonical 2+8 Tier 1 & Tier 2 staff product namespaces
  {
    path: "/blueprint",
    name: "blueprint-root",
    redirect: (to) => ({ path: "/blueprint/studies", query: { ...to.query } }),
    meta: { requiresAuth: true, product: "blueprint" },
  },
  {
    path: "/blueprint/mdr",
    name: "blueprint-mdr",
    component: () => import("../views/MdrView.vue"),
    meta: {
      requiresAuth: true,
      product: "blueprint",
      requiresRole: ["sponsor_designer", "data_manager", "sponsor_admin"],
    },
  },
  {
    path: "/blueprint/digitization",
    name: "blueprint-digitization",
    component: () => import("../views/ProtocolDigitizationView.vue"),
    meta: {
      requiresAuth: true,
      product: "blueprint",
      requiresRole: ["sponsor_designer", "data_manager", "sponsor_admin"],
    },
  },
  {
    path: "/blueprint/amendments",
    name: "blueprint-amendments",
    component: () => import("../views/AmendmentDiffView.vue"),
    beforeEnter: redirectToCanvasSection("design", "protocol-versions"),
    meta: {
      requiresAuth: true,
      product: "blueprint",
      requiresRole: CLINICAL_OPERATIONS_ROLES,
    },
  },
  {
    path: "/folio",
    name: "folio-root",
    redirect: resolveProductRootRedirect("folio", "/folio/ecrf"),
    meta: { requiresAuth: true, product: "folio" },
  },
  {
    path: "/folio/ecrf",
    name: "folio-ecrf",
    component: () => import("../views/EcrfView.vue"),
    meta: {
      requiresAuth: true,
      requiresI18n: true,
      product: "folio",
      requiresRole: ECRF_ROUTE_ROLES,
    },
  },
  {
    path: "/folio/observations/:observationRef",
    name: "folio-observation",
    component: () => import("../views/ObservationView.vue"),
    props: true,
    meta: {
      requiresAuth: true,
      product: "folio",
      requiresRole: OBSERVATION_ROUTE_ROLES,
    },
  },
  {
    path: "/folio/rules",
    name: "folio-rules",
    component: () => import("../views/RulesView.vue"),
    meta: {
      requiresAuth: true,
      product: "folio",
      requiresRole: DESIGNER_ADMIN_ROLES,
    },
  },
  {
    path: "/folio/coding",
    name: "folio-coding",
    component: () => import("../views/MedicalCodingView.vue"),
    meta: {
      requiresAuth: true,
      product: "folio",
      requiresRole: DATA_GOVERNANCE_ROLES,
    },
  },
  {
    path: "/folio/data-lock",
    name: "folio-data-lock",
    component: EMPTY_REDIRECT_VIEW,
    beforeEnter: redirectToCanvasSection("data", "locks"),
    meta: {
      requiresAuth: true,
      product: "folio",
      requiresRole: STUDY_CLOSEOUT_READ_ROLES,
    },
  },
  {
    path: "/atlas",
    name: "atlas-root",
    redirect: resolveProductRootRedirect("atlas", "/atlas/ctms"),
    meta: { requiresAuth: true, product: "atlas" },
  },
  {
    path: "/atlas/ctms",
    name: "atlas-ctms",
    component: () => import("../views/CtmsView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: CTMS_ROUTE_ROLES,
    },
  },
  {
    path: "/atlas/ssu",
    name: "atlas-ssu",
    component: () => import("../views/CtmsView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: SSU_ROUTE_ROLES,
    },
  },
  {
    path: "/atlas/etmf",
    name: "atlas-etmf",
    component: () => import("../views/DocumentManagerView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: ETMF_ROUTE_ROLES,
    },
  },
  {
    path: "/atlas/tickets",
    name: "atlas-tickets",
    component: () => import("../views/TicketsView.vue"),
    meta: { requiresAuth: true, product: "atlas" },
  },
  {
    path: "/atlas/training",
    name: "atlas-training",
    component: () => import("../views/StudyTrainingView.vue"),
    meta: { requiresAuth: true, product: "atlas" },
  },
  {
    path: "/beacon-admin",
    name: "beacon-root",
    redirect: (to) => ({
      path: "/beacon-admin/icf-builder",
      query: { ...to.query },
    }),
    meta: { requiresAuth: true, product: "beacon" },
  },
  {
    path: "/beacon-admin/icf-builder",
    name: "beacon-icf-builder",
    component: () => import("../views/ICFBuilderView.vue"),
    meta: { requiresAuth: true, requiresI18n: true, product: "beacon" },
  },
  {
    path: "/beacon-admin/econsent-authoring",
    name: "beacon-econsent-authoring",
    component: () => import("../views/ConsentAuthoringView.vue"),
    meta: {
      requiresAuth: true,
      requiresI18n: true,
      product: "beacon",
      requiresRole: DESIGNER_ADMIN_ROLES,
    },
  },
  {
    path: "/beacon-admin/dct",
    name: "beacon-dct",
    component: () => import("../views/TelehealthDtpView.vue"),
    meta: {
      requiresAuth: true,
      product: "beacon",
      requiresRole: CLINICAL_OPERATIONS_ROLES,
    },
  },
  {
    path: "/beacon-admin/lay-summaries",
    name: "beacon-lay-summaries",
    component: () => import("../views/LaySummaryPortal.vue"),
    meta: { requiresAuth: true, product: "beacon" },
  },
  {
    path: "/assure",
    name: "assure-root",
    redirect: resolveProductRootRedirect("assure", "/assure/quality"),
    meta: { requiresAuth: true, product: "assure" },
  },
  {
    path: "/assure/quality",
    name: "assure-quality",
    component: () => import("../views/QualityCockpitView.vue"),
    meta: {
      requiresAuth: true,
      product: "assure",
      requiresRole: QUALITY_ROLES,
    },
  },
  {
    path: "/assure/knowledge",
    name: "assure-knowledge",
    component: () => import("../views/KnowledgeView.vue"),
    meta: { requiresAuth: true, product: "assure" },
  },
  {
    path: "/assure/audit",
    name: "assure-audit",
    component: () => import("../views/AuditView.vue"),
    meta: {
      requiresAuth: true,
      product: "assure",
      requiresRole: AUDIT_ROLES,
    },
  },
  {
    path: "/assure/auditor",
    name: "assure-auditor",
    component: () => import("../views/AuditorView.vue"),
    meta: {
      requiresAuth: true,
      product: "assure",
      requiresRole: AUDIT_ROLES,
    },
  },
  {
    path: "/assure/exports",
    name: "assure-exports",
    component: EMPTY_REDIRECT_VIEW,
    beforeEnter: redirectToCanvasSection("submit", "exports"),
    meta: {
      requiresAuth: true,
      product: "assure",
      requiresRole: EXPORT_ROUTE_ROLES,
    },
  },
  // Legacy compatibility redirects forwarding study, site, and participant scope into canonical 2+8 destinations
  legacyRedirectRoute(
    "/mdr",
    "mdr",
    "/blueprint/mdr",
    "blueprint",
    DESIGNER_ADMIN_ROLES
  ),
  legacyRedirectRoute(
    "/digitization",
    "digitization",
    "/blueprint/digitization",
    "blueprint",
    DESIGNER_ADMIN_ROLES
  ),
  legacyRedirectRoute(
    "/icf-builder",
    "icf-builder",
    "/beacon-admin/icf-builder",
    "beacon",
    null,
    { requiresI18n: true }
  ),
  legacyRedirectRoute(
    "/econsent-authoring",
    "econsent-authoring",
    "/beacon-admin/econsent-authoring",
    "beacon",
    DESIGNER_ADMIN_ROLES,
    { requiresI18n: true }
  ),
  {
    path: "/amendment-diff",
    name: "amendment-diff",
    component: () => import("../views/AmendmentDiffView.vue"),
    beforeEnter: redirectToCanvasSection("design", "protocol-versions"),
    meta: {
      requiresAuth: true,
      requiresRole: CLINICAL_OPERATIONS_ROLES,
    },
  },
  {
    // One kernel observation, its history, and (for authorised roles) its correction (ADR-2620). Opened from a link to
    // the observation, so it never serves as a landing screen.
    path: "/observations/:observationRef",
    name: "observation",
    component: () => import("../views/ObservationView.vue"),
    props: true,
    meta: {
      requiresAuth: true,
      requiresRole: OBSERVATION_ROUTE_ROLES,
    },
  },
  {
    path: "/ecrf",
    name: "ecrf",
    component: () => import("../views/EcrfView.vue"),
    beforeEnter: async (to) => {
      if (!isDemoBuild()) {
        const { buildCanvasLocationFromEcrfQuery } =
          await import("../canvas/ecrfRedirect");
        return buildCanvasLocationFromEcrfQuery(to.query);
      }
      return { path: "/folio/ecrf", query: { ...to.query }, hash: to.hash };
    },
    meta: {
      requiresAuth: true,
      requiresI18n: true,
      product: "folio",
      requiresRole: ECRF_ROUTE_ROLES,
    },
  },
  {
    path: "/imaging",
    name: "imaging",
    component: () => import("../views/ImagingView.vue"),
    meta: {
      requiresAuth: true,
      requiresRole: [
        "site_investigator",
        "crc",
        "data_manager",
        "sponsor_admin",
        "cra",
        "monitor",
        "sponsor_designer",
      ],
    },
  },
  {
    path: "/devices",
    name: "devices",
    component: () => import("../views/DeviceInvestigationView.vue"),
    meta: {
      requiresAuth: true,
      requiresRole: DEVICE_INVESTIGATION_ROLES,
    },
  },
  {
    path: "/device-investigation",
    name: "device-investigation",
    component: () => import("../views/DeviceInvestigationView.vue"),
    meta: {
      requiresAuth: true,
      requiresRole: DEVICE_INVESTIGATION_ROLES,
    },
  },
  {
    path: "/adjudication",
    name: "adjudication",
    component: () => import("../views/CecAdjudicationView.vue"),
    meta: {
      requiresAuth: true,
      requiresRole: CEC_ADJUDICATION_ROLES,
    },
  },
  {
    path: "/cec",
    name: "cec",
    component: () => import("../views/CecAdjudicationView.vue"),
    meta: {
      requiresAuth: true,
      requiresRole: CEC_ADJUDICATION_ROLES,
    },
  },
  {
    path: "/ctms",
    name: "ctms",
    component: () => import("../views/CtmsView.vue"),
    beforeEnter: forwardScopeRedirect("/atlas/ctms"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: CTMS_ROUTE_ROLES,
    },
  },
  legacyRedirectRoute("/ssu", "ssu", "/atlas/ssu", "atlas", SSU_ROUTE_ROLES),
  legacyRedirectRoute(
    "/audit",
    "audit",
    "/assure/audit",
    "assure",
    AUDIT_ROLES
  ),
  legacyRedirectRoute(
    "/auditor",
    "auditor",
    "/assure/auditor",
    "assure",
    AUDIT_ROLES
  ),
  legacyRedirectRoute(
    "/rules",
    "rules",
    "/folio/rules",
    "folio",
    DESIGNER_ADMIN_ROLES
  ),
  legacyRedirectRoute(
    "/coding",
    "coding",
    "/folio/coding",
    "folio",
    DATA_GOVERNANCE_ROLES
  ),
  {
    path: "/data-lock",
    name: "data-lock",
    component: () => import("../views/DataLockView.vue"),
    beforeEnter: redirectToCanvasSection("data", "locks"),
    meta: {
      requiresAuth: true,
      requiresRole: STUDY_CLOSEOUT_READ_ROLES,
    },
  },
  {
    path: "/lakehouse",
    name: "lakehouse",
    component: () => import("../views/LakehouseView.vue"),
    meta: {
      requiresAuth: true,
      requiresRole: [
        "data_manager",
        "sponsor_designer",
        "sponsor_admin",
        "sponsor_statistician",
        "unblinded_statistician",
        "super_admin",
      ],
    },
  },
  {
    path: "/sensors",
    name: "sensors",
    component: () => import("../views/SensorTelemetryView.vue"),
    meta: {
      requiresAuth: true,
      requiresRole: CLINICAL_OPERATIONS_ROLES,
    },
  },
  {
    path: "/labs",
    name: "labs",
    component: () => import("../views/LabGovernanceView.vue"),
    meta: {
      requiresAuth: true,
      requiresRole: CLINICAL_OPERATIONS_ROLES,
    },
  },
  legacyRedirectRoute(
    "/dct",
    "dct",
    "/beacon-admin/dct",
    "beacon",
    CLINICAL_OPERATIONS_ROLES
  ),
  {
    path: "/safety",
    name: "safety",
    component: () => import("../views/AggregateSafetyView.vue"),
    meta: {
      requiresAuth: true,
      requiresRole: [
        "safety_physician",
        "qppv",
        "qppv_officer",
        "qualified_person_pv",
        "safety_officer",
        "sponsor_pv_officer",
        "sponsor_medical_monitor",
        "medical_monitor",
        "sponsor_admin",
        "data_manager",
        "super_admin",
      ],
    },
  },
  {
    path: "/exports",
    name: "exports",
    component: () => import("../views/ExportWizardView.vue"),
    beforeEnter: redirectToCanvasSection("submit", "exports"),
    meta: {
      requiresAuth: true,
      requiresRole: EXPORT_ROUTE_ROLES,
    },
  },
  legacyRedirectRoute(
    "/etmf",
    "etmf",
    "/atlas/etmf",
    "atlas",
    ETMF_ROUTE_ROLES
  ),
  legacyRedirectRoute(
    "/quality",
    "quality",
    "/assure/quality",
    "assure",
    QUALITY_ROLES
  ),
  {
    path: "/notifications",
    name: "notifications",
    component: () => import("../views/NotificationsView.vue"),
    meta: {
      requiresAuth: true,
      product: "core",
    },
  },
  legacyRedirectRoute("/tickets", "tickets", "/atlas/tickets", "atlas"),
  {
    path: "/documents",
    name: "documents",
    component: () => import("../views/DocumentsHubView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
    },
  },
  legacyRedirectRoute("/knowledge", "knowledge", "/assure/knowledge", "assure"),
  legacyRedirectRoute("/training", "training", "/atlas/training", "atlas"),
  {
    path: "/participant-wallet",
    name: "participant-wallet",
    component: () => import("../views/ParticipantWalletView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
    },
  },
  legacyRedirectRoute(
    "/lay-summaries",
    "lay-summaries",
    "/beacon-admin/lay-summaries",
    "beacon"
  ),
];

export function createAppHistory(
  env = import.meta.env,
  base = env?.BASE_URL || "/cadence-clinical/"
) {
  if (isDemoBuild(env)) {
    if (
      typeof window !== "undefined" &&
      window.location &&
      !window.location.hash
    ) {
      const normalizedBase = (base || "/").replace(/\/$/, "");
      const { pathname, search } = window.location;
      if (normalizedBase && pathname.startsWith(`${normalizedBase}/`)) {
        const subpath = pathname.slice(normalizedBase.length);
        if (subpath && subpath !== "/" && subpath !== "/index.html") {
          window.history.replaceState(
            window.history.state,
            "",
            `${normalizedBase}/#${subpath}${search}`
          );
        }
      }
    }
    return createWebHashHistory(base);
  }
  return createWebHistory(base);
}

const CANVAS_SURFACE_QUERY_KEYS = [
  "stage",
  "section",
  "site",
  "participant",
  "form",
  "spec",
  "visit",
  "observation",
];

function normalizeRouteQueryValue(val) {
  if (Array.isArray(val)) {
    return typeof val[0] === "string" ? val[0].trim() : "";
  }
  return typeof val === "string" ? val.trim() : "";
}

export function appScrollBehavior(to, from, savedPosition) {
  if (savedPosition) {
    return savedPosition;
  }
  if (to?.hash) {
    return {
      el: to.hash,
      top: getActiveStickyChromeHeightPx() + FOCUS_RING_CLEARANCE_PX,
    };
  }
  if (!from || (!from.name && (!from.matched || from.matched.length === 0))) {
    return { top: 0, left: 0 };
  }
  if (to.path === from.path && to.name === "study") {
    const surfaceChanged = CANVAS_SURFACE_QUERY_KEYS.some(
      (key) =>
        normalizeRouteQueryValue(to.query?.[key]) !==
        normalizeRouteQueryValue(from.query?.[key])
    );
    if (!surfaceChanged) {
      return false;
    }
  }
  return { top: 0, left: 0 };
}

export const router = createRouter({
  // Use hash history for static subpath demo builds and web history for Keycloak OIDC deployments
  history: createAppHistory(),
  routes,
  scrollBehavior: appScrollBehavior,
});

// OIDC & RBAC navigation guard. Sessions come only from Keycloak: an
// unauthenticated user, or one whose token can no longer be refreshed, is sent
// to the sign-in page.
router.beforeEach(async (to) => {
  const authStore = useAuthStore();

  const requiresAuth = to.matched.some((record) => record.meta.requiresAuth);

  if (requiresAuth) {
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

    const scope = resolveActiveWorkspaceScope(
      to,
      getActivePinia()?.state.value?.studyCanvas
    );
    const activeContext = {
      tenantId: authStore.identity?.tenantId || "default",
      department: resolveProductFromRoute(to),
      siteId: scope.siteId || "*",
      studyCode: scope.studyCode || "",
      subjectCode: scope.subjectCode || "",
      roles: authStore.normalizedRoles || [],
    };
    workspaceDestinationRegistry.setActiveContext(activeContext);

    const routeName = typeof to.name === "string" ? to.name : "";
    if (
      routeName &&
      workspaceDestinationRegistry.hasDestinationKey(routeName)
    ) {
      const resolution = workspaceDestinationRegistry.resolve(
        routeName,
        activeContext
      );
      if (resolution.status === "denied") {
        console.warn(
          `User does not have required roles for destination: ${routeName}`
        );
        return { path: "/forbidden" };
      }
      if (resolution.status === "unavailable") {
        return {
          name: "unavailable",
          query: {
            screen: routeName,
            recovery: resolution.recoveryPath,
          },
        };
      }
      if (workspaceDestinationRegistry.isScopeRevoked(activeContext)) {
        return {
          path: workspaceDestinationRegistry.findAuthorizedRecoveryPath(
            activeContext.roles
          ),
        };
      }
    } else {
      // Fallback role-based authorization guard for non-registry routes (e.g. Tier 3 preview routes)
      const requiredRoles = getRouteRequiredRoles(to);
      if (requiredRoles.length > 0) {
        const hasRole = hasRequiredRole(
          authStore.normalizedRoles,
          requiredRoles
        );
        if (!hasRole) {
          console.warn(
            `User does not have required roles: ${requiredRoles.join(", ")}`
          );
          return { path: "/forbidden" };
        }
      }
    }
  }

  if (to.matched.length === 0) {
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

  if (to.name && !isScreenAvailable(to.name)) {
    const q = to.query || {};
    const studyId =
      normalizeRouteQueryValue(q.studyId) ||
      normalizeRouteQueryValue(q.study) ||
      normalizeRouteQueryValue(to.params?.studyCode);
    const siteId =
      normalizeRouteQueryValue(q.siteId) || normalizeRouteQueryValue(q.site);
    const rawSubj =
      normalizeRouteQueryValue(q.subjectId) ||
      normalizeRouteQueryValue(q.subject);
    const subjectId = rawSubj && !rawSubj.includes(":") ? rawSubj : "";
    const participant = !subjectId
      ? normalizeRouteQueryValue(q.participant)
      : "";
    const query = { screen: String(to.name) };
    if (studyId) query.studyId = studyId;
    if (siteId) query.siteId = siteId;
    if (subjectId) query.subjectId = subjectId;
    else if (participant) query.participant = participant;
    return { name: "unavailable", query };
  }

  const requiresI18n = to.matched.some((record) => record.meta?.requiresI18n);
  if (requiresI18n) {
    const requestedLocale =
      typeof to.query?.lang === "string" ? to.query.lang.trim() : undefined;
    const { ensureI18nInstalled } = await import("../i18n/index.js");
    await ensureI18nInstalled(getRegisteredI18nApp(), requestedLocale);
  }
});

router.afterEach((to) => {
  if (typeof document !== "undefined") {
    document.documentElement.dataset.cadenceProduct =
      resolveProductFromRoute(to);
  }
});
