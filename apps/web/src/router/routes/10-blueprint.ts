import type { RouteRecordRaw } from "vue-router";
import { redirectToCanvasSection } from "../redirectHelpers";
import type { DeclSeed } from "../routeTypes";
import {
  CLINICAL_OPERATIONS_ROLES,
  DESIGNER_ADMIN_ROLES,
  STAFF_HUB_ROLES,
} from "../workspaceRoles";

export const routes: readonly RouteRecordRaw[] = [
  {
    // The Clinical Canvas (docs/ux/CLINICAL_CANVAS.md): one study, lifecycle navigation, three panes.
    path: "/studies/:studyCode?",
    alias: ["/blueprint/studies/:studyCode?"],
    name: "study",
    component: () => import("../../views/StudyCanvasView.vue"),
    meta: {
      requiresAuth: true,
      layout: "canvas",
      product: "blueprint",
      requiresRole: STAFF_HUB_ROLES,
    },
  },
  {
    path: "/blueprint",
    name: "blueprint-root",
    redirect: (to) => ({ path: "/blueprint/studies", query: { ...to.query } }),
    meta: { requiresAuth: true, product: "blueprint" },
  },
  {
    path: "/blueprint/mdr",
    name: "blueprint-mdr",
    component: () => import("../../views/MdrView.vue"),
    meta: {
      requiresAuth: true,
      product: "blueprint",
      requiresRole: ["sponsor_designer", "data_manager", "sponsor_admin"],
    },
  },
  {
    path: "/blueprint/digitization",
    name: "blueprint-digitization",
    component: () => import("../../views/ProtocolDigitizationView.vue"),
    meta: {
      requiresAuth: true,
      product: "blueprint",
      requiresRole: ["sponsor_designer", "data_manager", "sponsor_admin"],
    },
  },
  {
    path: "/blueprint/amendments",
    name: "blueprint-amendments",
    component: () => import("../../views/AmendmentDiffView.vue"),
    beforeEnter: redirectToCanvasSection("design", "protocol-versions"),
    meta: {
      requiresAuth: true,
      product: "blueprint",
      requiresRole: CLINICAL_OPERATIONS_ROLES,
    },
  },
];

export const destinationSeeds: readonly DeclSeed[] = [
  [10, "study", "/blueprint/studies", "blueprint", STAFF_HUB_ROLES],
  [11, "blueprint-mdr", "/blueprint/mdr", "blueprint", DESIGNER_ADMIN_ROLES],
  [
    12,
    "blueprint-digitization",
    "/blueprint/digitization",
    "blueprint",
    DESIGNER_ADMIN_ROLES,
  ],
  [
    13,
    "blueprint-amendments",
    "/blueprint/amendments",
    "blueprint",
    CLINICAL_OPERATIONS_ROLES,
  ],
];
