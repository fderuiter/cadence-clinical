import type { RouteRecordRaw } from "vue-router";
import type { DeclSeed } from "../routeTypes";
import {
  BEACON_ADMIN_ROLES,
  CLINICAL_OPERATIONS_ROLES,
  DESIGNER_ADMIN_ROLES,
  STAFF_HUB_ROLES,
} from "../workspaceRoles";

export const routes: readonly RouteRecordRaw[] = [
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
    component: () => import("../../views/ICFBuilderView.vue"),
    meta: {
      requiresAuth: true,
      requiresI18n: true,
      product: "beacon",
      requiresRole: BEACON_ADMIN_ROLES,
    },
  },
  {
    path: "/beacon-admin/econsent-authoring",
    name: "beacon-econsent-authoring",
    component: () => import("../../views/ConsentAuthoringView.vue"),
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
    component: () => import("../../views/TelehealthDtpView.vue"),
    meta: {
      requiresAuth: true,
      product: "beacon",
      requiresRole: CLINICAL_OPERATIONS_ROLES,
    },
  },
  {
    path: "/beacon-admin/lay-summaries",
    name: "beacon-lay-summaries",
    component: () => import("../../views/LaySummaryPortal.vue"),
    meta: {
      requiresAuth: true,
      product: "beacon",
      requiresRole: STAFF_HUB_ROLES,
    },
  },
];

export const destinationSeeds: readonly DeclSeed[] = [
  [
    40,
    "beacon-icf-builder",
    "/beacon-admin/icf-builder",
    "beacon",
    BEACON_ADMIN_ROLES,
    true,
  ],
  [
    41,
    "beacon-econsent-authoring",
    "/beacon-admin/econsent-authoring",
    "beacon",
    DESIGNER_ADMIN_ROLES,
    true,
  ],
  [42, "beacon-dct", "/beacon-admin/dct", "beacon", CLINICAL_OPERATIONS_ROLES],
  [
    43,
    "beacon-lay-summaries",
    "/beacon-admin/lay-summaries",
    "beacon",
    STAFF_HUB_ROLES,
  ],
];
