import type { RouteRecordRaw } from "vue-router";
import { resolveProductRootRedirect } from "../redirectHelpers";
import type { DeclSeed } from "../routeTypes";
import {
  CTMS_ROUTE_ROLES,
  ETMF_ROUTE_ROLES,
  SSU_ROUTE_ROLES,
  STAFF_HUB_ROLES,
} from "../workspaceRoles";

export const routes: readonly RouteRecordRaw[] = [
  {
    path: "/atlas",
    name: "atlas-root",
    redirect: resolveProductRootRedirect("atlas", "/atlas/ctms"),
    meta: { requiresAuth: true, product: "atlas" },
  },
  {
    path: "/atlas/ctms",
    name: "atlas-ctms",
    component: () => import("../../views/CtmsView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: CTMS_ROUTE_ROLES,
    },
  },
  {
    path: "/atlas/ssu",
    name: "atlas-ssu",
    component: () => import("../../views/CtmsView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: SSU_ROUTE_ROLES,
    },
  },
  {
    path: "/atlas/etmf",
    name: "atlas-etmf",
    component: () => import("../../views/DocumentManagerView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: ETMF_ROUTE_ROLES,
    },
  },
  {
    path: "/atlas/tickets",
    name: "atlas-tickets",
    component: () => import("../../views/TicketsView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: STAFF_HUB_ROLES,
    },
  },
  {
    path: "/atlas/training",
    name: "atlas-training",
    component: () => import("../../views/StudyTrainingView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: STAFF_HUB_ROLES,
    },
  },
];

export const destinationSeeds: readonly DeclSeed[] = [
  [30, "atlas-ctms", "/atlas/ctms", "atlas", CTMS_ROUTE_ROLES],
  [31, "atlas-ssu", "/atlas/ssu", "atlas", SSU_ROUTE_ROLES],
  [32, "atlas-etmf", "/atlas/etmf", "atlas", ETMF_ROUTE_ROLES],
  [33, "atlas-tickets", "/atlas/tickets", "atlas", STAFF_HUB_ROLES],
  [34, "atlas-training", "/atlas/training", "atlas", STAFF_HUB_ROLES],
];
