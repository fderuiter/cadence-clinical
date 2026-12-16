import { createRouter, type RouteRecordRaw } from "vue-router";
import { hasRequiredRole } from "../canvas/paletteScope";
import {
  getRouteRequiredRoles,
  installRouterGuards,
  isRouteAuthorizedForRoles,
} from "./guards";
import { createAppHistory } from "./history";
import { registerDiscoveredRoutes } from "./redirectHelpers";
import { appScrollBehavior } from "./scrollBehavior";

/**
 * Seeding Gap Documentation Resolved:
 * The "Sponsor Designer" role has been successfully seeded in the Keycloak realm configuration
 * (`cadence-realm.json`) and is centrally mapped in the OIDC normalizer.
 */

export {
  appScrollBehavior,
  createAppHistory,
  getRouteRequiredRoles,
  hasRequiredRole,
  isRouteAuthorizedForRoles,
};

const routeModules = import.meta.glob<readonly RouteRecordRaw[]>(
  "./routes/*.ts",
  { eager: true, import: "routes" }
);

const routes: RouteRecordRaw[] = Object.keys(routeModules)
  .sort()
  .flatMap((key) => [...routeModules[key]]);

registerDiscoveredRoutes(routes);

export const router = createRouter({
  // Use hash history for static subpath demo builds and web history for Keycloak OIDC deployments
  history: createAppHistory(),
  routes,
  scrollBehavior: appScrollBehavior,
});

installRouterGuards(router);
