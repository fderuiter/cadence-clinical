import type { RouteRecordRaw } from "vue-router";
import { isDemoBuild } from "../../utils/demoMode.js";
import {
  forwardScopeRedirect,
  legacyRedirectRoute as r,
  redirectToCanvasSection,
} from "../redirectHelpers";
import type { DeclSeed } from "../routeTypes";
import {
  AUDIT_ROLES,
  BEACON_ADMIN_ROLES,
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
  STAFF_HUB_ROLES,
  STUDY_CLOSEOUT_READ_ROLES,
} from "../workspaceRoles";

const IMAGING_ROLES = [
  "site_investigator",
  "crc",
  "data_manager",
  "sponsor_admin",
  "cra",
  "monitor",
  "sponsor_designer",
];

const LAKEHOUSE_ROLES = [
  "data_manager",
  "sponsor_designer",
  "sponsor_admin",
  "sponsor_statistician",
  "unblinded_statistician",
  "super_admin",
];

const SAFETY_ROLES = [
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
];

// Legacy compatibility redirects forwarding study, site, and participant scope into canonical 2+8 destinations
export const routes: readonly RouteRecordRaw[] = [
  r("/mdr", "mdr", "/blueprint/mdr", "blueprint", DESIGNER_ADMIN_ROLES),
  r(
    "/digitization",
    "digitization",
    "/blueprint/digitization",
    "blueprint",
    DESIGNER_ADMIN_ROLES
  ),
  r(
    "/icf-builder",
    "icf-builder",
    "/beacon-admin/icf-builder",
    "beacon",
    BEACON_ADMIN_ROLES,
    {
      requiresI18n: true,
    }
  ),
  r(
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
    component: () => import("../../views/AmendmentDiffView.vue"),
    beforeEnter: redirectToCanvasSection("design", "protocol-versions"),
    meta: { requiresAuth: true, requiresRole: CLINICAL_OPERATIONS_ROLES },
  },
  {
    // One kernel observation, its history, and (for authorised roles) its correction (ADR-2620).
    path: "/observations/:observationRef",
    name: "observation",
    component: () => import("../../views/ObservationView.vue"),
    props: true,
    meta: { requiresAuth: true, requiresRole: OBSERVATION_ROUTE_ROLES },
  },
  {
    path: "/ecrf",
    name: "ecrf",
    component: () => import("../../views/EcrfView.vue"),
    beforeEnter: async (to) => {
      if (!isDemoBuild()) {
        const { buildCanvasLocationFromEcrfQuery } =
          await import("../../canvas/ecrfRedirect");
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
    component: () => import("../../views/ImagingView.vue"),
    meta: { requiresAuth: true, requiresRole: IMAGING_ROLES },
  },
  {
    path: "/devices",
    name: "devices",
    component: () => import("../../views/DeviceInvestigationView.vue"),
    meta: { requiresAuth: true, requiresRole: DEVICE_INVESTIGATION_ROLES },
  },
  {
    path: "/device-investigation",
    name: "device-investigation",
    component: () => import("../../views/DeviceInvestigationView.vue"),
    meta: { requiresAuth: true, requiresRole: DEVICE_INVESTIGATION_ROLES },
  },
  {
    path: "/adjudication",
    name: "adjudication",
    component: () => import("../../views/CecAdjudicationView.vue"),
    meta: { requiresAuth: true, requiresRole: CEC_ADJUDICATION_ROLES },
  },
  {
    path: "/cec",
    name: "cec",
    component: () => import("../../views/CecAdjudicationView.vue"),
    meta: { requiresAuth: true, requiresRole: CEC_ADJUDICATION_ROLES },
  },
  {
    path: "/ctms",
    name: "ctms",
    component: () => import("../../views/CtmsView.vue"),
    beforeEnter: forwardScopeRedirect("/atlas/ctms"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: CTMS_ROUTE_ROLES,
    },
  },
  r("/ssu", "ssu", "/atlas/ssu", "atlas", SSU_ROUTE_ROLES),
  r("/audit", "audit", "/assure/audit", "assure", AUDIT_ROLES),
  r("/auditor", "auditor", "/assure/auditor", "assure", AUDIT_ROLES),
  r("/rules", "rules", "/folio/rules", "folio", DESIGNER_ADMIN_ROLES),
  r("/coding", "coding", "/folio/coding", "folio", DATA_GOVERNANCE_ROLES),
  {
    path: "/data-lock",
    name: "data-lock",
    component: () => import("../../views/DataLockView.vue"),
    beforeEnter: redirectToCanvasSection("data", "locks"),
    meta: { requiresAuth: true, requiresRole: STUDY_CLOSEOUT_READ_ROLES },
  },
  {
    path: "/lakehouse",
    name: "lakehouse",
    component: () => import("../../views/LakehouseView.vue"),
    meta: { requiresAuth: true, requiresRole: LAKEHOUSE_ROLES },
  },
  {
    path: "/sensors",
    name: "sensors",
    component: () => import("../../views/SensorTelemetryView.vue"),
    meta: { requiresAuth: true, requiresRole: CLINICAL_OPERATIONS_ROLES },
  },
  {
    path: "/labs",
    name: "labs",
    component: () => import("../../views/LabGovernanceView.vue"),
    meta: { requiresAuth: true, requiresRole: CLINICAL_OPERATIONS_ROLES },
  },
  r("/dct", "dct", "/beacon-admin/dct", "beacon", CLINICAL_OPERATIONS_ROLES),
  {
    path: "/safety",
    name: "safety",
    component: () => import("../../views/AggregateSafetyView.vue"),
    meta: { requiresAuth: true, requiresRole: SAFETY_ROLES },
  },
  {
    path: "/exports",
    name: "exports",
    component: () => import("../../views/ExportWizardView.vue"),
    beforeEnter: redirectToCanvasSection("submit", "exports"),
    meta: { requiresAuth: true, requiresRole: EXPORT_ROUTE_ROLES },
  },
  r("/etmf", "etmf", "/atlas/etmf", "atlas", ETMF_ROUTE_ROLES),
  r("/quality", "quality", "/assure/quality", "assure", QUALITY_ROLES),
  r("/tickets", "tickets", "/atlas/tickets", "atlas", STAFF_HUB_ROLES),
  {
    path: "/documents",
    name: "documents",
    component: () => import("../../views/DocumentsHubView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: ETMF_ROUTE_ROLES,
    },
  },
  r("/knowledge", "knowledge", "/assure/knowledge", "assure", STAFF_HUB_ROLES),
  r("/training", "training", "/atlas/training", "atlas", STAFF_HUB_ROLES),
  {
    path: "/participant-wallet",
    name: "participant-wallet",
    component: () => import("../../views/ParticipantWalletView.vue"),
    meta: {
      requiresAuth: true,
      product: "atlas",
      requiresRole: CLINICAL_OPERATIONS_ROLES,
    },
  },
  r(
    "/lay-summaries",
    "lay-summaries",
    "/beacon-admin/lay-summaries",
    "beacon",
    STAFF_HUB_ROLES
  ),
];

const D = DESIGNER_ADMIN_ROLES;
const C = CLINICAL_OPERATIONS_ROLES;
const S = STAFF_HUB_ROLES;
const B = BEACON_ADMIN_ROLES;

export const destinationSeeds: readonly DeclSeed[] = [
  [101, "mdr", "/blueprint/mdr", "blueprint", D],
  [102, "digitization", "/blueprint/digitization", "blueprint", D],
  [103, "amendment-diff", "/blueprint/amendments", "blueprint", C],
  [104, "ecrf", "/folio/ecrf", "folio", ECRF_ROUTE_ROLES, true],
  [
    105,
    "observation",
    "/folio/observations/:observationRef",
    "folio",
    OBSERVATION_ROUTE_ROLES,
  ],
  [106, "rules", "/folio/rules", "folio", D],
  [107, "coding", "/folio/coding", "folio", DATA_GOVERNANCE_ROLES],
  [108, "data-lock", "/folio/data-lock", "folio", STUDY_CLOSEOUT_READ_ROLES],
  [109, "ctms", "/atlas/ctms", "atlas", CTMS_ROUTE_ROLES],
  [110, "ssu", "/atlas/ssu", "atlas", SSU_ROUTE_ROLES],
  [111, "etmf", "/atlas/etmf", "atlas", ETMF_ROUTE_ROLES],
  [112, "tickets", "/atlas/tickets", "atlas", S],
  [113, "training", "/atlas/training", "atlas", S],
  [114, "icf-builder", "/beacon-admin/icf-builder", "beacon", B, true],
  [
    115,
    "econsent-authoring",
    "/beacon-admin/econsent-authoring",
    "beacon",
    D,
    true,
  ],
  [116, "dct", "/beacon-admin/dct", "beacon", C],
  [117, "lay-summaries", "/beacon-admin/lay-summaries", "beacon", S],
  [118, "quality", "/assure/quality", "assure", QUALITY_ROLES],
  [119, "knowledge", "/assure/knowledge", "assure", S],
  [120, "audit", "/assure/audit", "assure", AUDIT_ROLES],
  [121, "auditor", "/assure/auditor", "assure", AUDIT_ROLES],
  [122, "exports", "/assure/exports", "assure", EXPORT_ROUTE_ROLES],
];
