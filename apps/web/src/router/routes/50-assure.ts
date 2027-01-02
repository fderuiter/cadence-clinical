import type { RouteRecordRaw } from "vue-router";
import {
  EMPTY_REDIRECT_VIEW,
  redirectToCanvasSection,
  resolveProductRootRedirect,
} from "../redirectHelpers";
import type { DeclSeed } from "../routeTypes";
import {
  AUDIT_ROLES,
  EXPORT_ROUTE_ROLES,
  QUALITY_ROLES,
  STAFF_HUB_ROLES,
} from "../workspaceRoles";

export const routes: readonly RouteRecordRaw[] = [
  {
    path: "/assure",
    name: "assure-root",
    redirect: resolveProductRootRedirect("assure", "/assure/quality"),
    meta: { requiresAuth: true, product: "assure" },
  },
  {
    path: "/assure/quality",
    name: "assure-quality",
    component: () => import("../../views/QualityCockpitView.vue"),
    meta: {
      requiresAuth: true,
      product: "assure",
      requiresRole: QUALITY_ROLES,
    },
  },
  {
    path: "/assure/knowledge",
    name: "assure-knowledge",
    component: () => import("../../views/KnowledgeView.vue"),
    meta: {
      requiresAuth: true,
      product: "assure",
      requiresRole: STAFF_HUB_ROLES,
    },
  },
  {
    path: "/assure/audit",
    name: "assure-audit",
    component: () => import("../../views/AuditView.vue"),
    meta: {
      requiresAuth: true,
      product: "assure",
      requiresRole: AUDIT_ROLES,
    },
  },
  {
    path: "/assure/auditor",
    name: "assure-auditor",
    component: () => import("../../views/AuditorView.vue"),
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
];

export const destinationSeeds: readonly DeclSeed[] = [
  [50, "assure-quality", "/assure/quality", "assure", QUALITY_ROLES],
  [51, "assure-audit", "/assure/audit", "assure", AUDIT_ROLES],
  [52, "assure-auditor", "/assure/auditor", "assure", AUDIT_ROLES],
  [53, "assure-knowledge", "/assure/knowledge", "assure", STAFF_HUB_ROLES],
  [54, "assure-exports", "/assure/exports", "assure", EXPORT_ROUTE_ROLES],
];
