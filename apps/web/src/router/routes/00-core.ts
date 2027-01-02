import { getActivePinia } from "pinia";
import type { RouteRecordRaw } from "vue-router";
import { hasRequiredRole } from "../../canvas/paletteScope";
import { useAuthStore } from "../../stores/auth";
import { readPassiveOnboardingBypassOverview } from "../../stores/onboardingSummary.js";
import { AVAILABLE_SCREENS, isScreenAvailable } from "../availability";
import {
  getDiscoveredRoutes,
  landingRouteFor,
  primaryFallbackScreens,
} from "../redirectHelpers";
import type { DeclSeed } from "../routeTypes";

function resolveLandingRedirect() {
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
  const fallback = getDiscoveredRoutes().find((route) => {
    const routeName = typeof route.name === "string" ? route.name : "";
    const requiredRoles = route.meta?.requiresRole as
      readonly string[] | undefined;
    return (
      fallbackScreens.has(routeName) &&
      AVAILABLE_SCREENS.has(routeName) &&
      (!requiredRoles?.length || hasRequiredRole(roles, requiredRoles))
    );
  });
  if (fallback?.name) {
    return { name: fallback.name };
  }
  return isScreenAvailable("study")
    ? { name: "study" }
    : { name: "unavailable" };
}

export const routes: readonly RouteRecordRaw[] = [
  {
    path: "/",
    name: "landing",
    redirect: resolveLandingRedirect,
  },
  {
    path: "/overview",
    name: "overview",
    component: () => import("../../views/OverviewView.vue"),
    meta: { requiresAuth: true },
  },
  {
    path: "/plans",
    name: "plans",
    component: () => import("../../views/PlansView.vue"),
    meta: { requiresAuth: false },
  },
  {
    path: "/onboarding/trial",
    name: "trial-onboarding",
    component: () => import("../../views/TrialSetupView.vue"),
    meta: { requiresAuth: true },
  },
  {
    path: "/login",
    name: "login",
    component: () => import("../../views/LoginView.vue"),
    meta: { requiresAuth: false },
  },
  {
    path: "/forbidden",
    name: "forbidden",
    component: () => import("../../views/ForbiddenView.vue"),
    meta: { requiresAuth: false },
  },
  {
    path: "/unavailable",
    name: "unavailable",
    component: () => import("../../views/UnavailableView.vue"),
    meta: { requiresAuth: false },
  },
  {
    path: "/notifications",
    name: "notifications",
    component: () => import("../../views/NotificationsView.vue"),
    meta: {
      requiresAuth: true,
      product: "core",
    },
  },
];

export const destinationSeeds: readonly DeclSeed[] = [
  [60, "notifications", "/notifications", "core", [], false, true],
  [61, "overview", "/overview", "core", [], false, true],
];
