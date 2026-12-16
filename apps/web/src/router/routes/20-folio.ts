import type { RouteRecordRaw } from "vue-router";
import {
  EMPTY_REDIRECT_VIEW,
  redirectToCanvasSection,
  resolveProductRootRedirect,
} from "../redirectHelpers";
import type { DeclSeed } from "../routeTypes";
import {
  DATA_GOVERNANCE_ROLES,
  DESIGNER_ADMIN_ROLES,
  ECRF_ROUTE_ROLES,
  OBSERVATION_ROUTE_ROLES,
  STUDY_CLOSEOUT_READ_ROLES,
} from "../workspaceRoles";

export const routes: readonly RouteRecordRaw[] = [
  {
    path: "/folio",
    name: "folio-root",
    redirect: resolveProductRootRedirect("folio", "/folio/ecrf"),
    meta: { requiresAuth: true, product: "folio" },
  },
  {
    path: "/folio/ecrf",
    name: "folio-ecrf",
    component: () => import("../../views/EcrfView.vue"),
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
    component: () => import("../../views/ObservationView.vue"),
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
    component: () => import("../../views/RulesView.vue"),
    meta: {
      requiresAuth: true,
      product: "folio",
      requiresRole: DESIGNER_ADMIN_ROLES,
    },
  },
  {
    path: "/folio/coding",
    name: "folio-coding",
    component: () => import("../../views/MedicalCodingView.vue"),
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
];

export const destinationSeeds: readonly DeclSeed[] = [
  [20, "folio-ecrf", "/folio/ecrf", "folio", ECRF_ROUTE_ROLES, true],
  [21, "folio-rules", "/folio/rules", "folio", DESIGNER_ADMIN_ROLES],
  [22, "folio-coding", "/folio/coding", "folio", DATA_GOVERNANCE_ROLES],
  [
    23,
    "folio-observation",
    "/folio/observations/:observationRef",
    "folio",
    OBSERVATION_ROUTE_ROLES,
  ],
  [
    24,
    "folio-data-lock",
    "/folio/data-lock",
    "folio",
    STUDY_CLOSEOUT_READ_ROLES,
  ],
];
