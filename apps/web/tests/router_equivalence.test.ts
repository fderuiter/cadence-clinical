import { createPinia, setActivePinia } from "pinia";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { setKeycloakClient } from "../src/auth/keycloak.js";
import { WORKSPACE_ADMITTED_DESTINATIONS } from "../src/router/workspaceDestinations";
import { router } from "../src/router";
import { useAuthStore } from "../src/stores/auth";

interface RouteExpectation {
  readonly name: string;
  readonly path: string;
  readonly hasRedirect?: boolean;
  readonly hasBeforeEnter?: boolean;
  readonly requiresAuth?: boolean;
  readonly requiresI18n?: boolean;
  readonly product?: string;
  readonly hasRequiresRole?: boolean;
}

const EXPECTED_ROUTE_CATALOG: readonly RouteExpectation[] = [
  // 00-core
  { name: "landing", path: "/", hasRedirect: true },
  { name: "overview", path: "/overview", requiresAuth: true },
  { name: "plans", path: "/plans", requiresAuth: false },
  { name: "trial-onboarding", path: "/onboarding/trial", requiresAuth: true },
  { name: "login", path: "/login", requiresAuth: false },
  { name: "forbidden", path: "/forbidden", requiresAuth: false },
  { name: "unavailable", path: "/unavailable", requiresAuth: false },
  {
    name: "notifications",
    path: "/notifications",
    requiresAuth: true,
    product: "core",
  },
  // 10-blueprint
  {
    name: "study",
    path: "/studies/:studyCode?",
    requiresAuth: true,
    product: "blueprint",
    hasRequiresRole: true,
  },
  {
    name: "blueprint-root",
    path: "/blueprint",
    hasRedirect: true,
    requiresAuth: true,
    product: "blueprint",
  },
  {
    name: "blueprint-mdr",
    path: "/blueprint/mdr",
    requiresAuth: true,
    product: "blueprint",
    hasRequiresRole: true,
  },
  {
    name: "blueprint-digitization",
    path: "/blueprint/digitization",
    requiresAuth: true,
    product: "blueprint",
    hasRequiresRole: true,
  },
  {
    name: "blueprint-amendments",
    path: "/blueprint/amendments",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "blueprint",
    hasRequiresRole: true,
  },
  // 20-folio
  {
    name: "folio-root",
    path: "/folio",
    hasRedirect: true,
    requiresAuth: true,
    product: "folio",
  },
  {
    name: "folio-ecrf",
    path: "/folio/ecrf",
    requiresAuth: true,
    requiresI18n: true,
    product: "folio",
    hasRequiresRole: true,
  },
  {
    name: "folio-observation",
    path: "/folio/observations/:observationRef",
    requiresAuth: true,
    product: "folio",
    hasRequiresRole: true,
  },
  {
    name: "folio-rules",
    path: "/folio/rules",
    requiresAuth: true,
    product: "folio",
    hasRequiresRole: true,
  },
  {
    name: "folio-coding",
    path: "/folio/coding",
    requiresAuth: true,
    product: "folio",
    hasRequiresRole: true,
  },
  {
    name: "folio-data-lock",
    path: "/folio/data-lock",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "folio",
    hasRequiresRole: true,
  },
  // 30-atlas
  {
    name: "atlas-root",
    path: "/atlas",
    hasRedirect: true,
    requiresAuth: true,
    product: "atlas",
  },
  {
    name: "atlas-ctms",
    path: "/atlas/ctms",
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "atlas-ssu",
    path: "/atlas/ssu",
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "atlas-etmf",
    path: "/atlas/etmf",
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "atlas-tickets",
    path: "/atlas/tickets",
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "atlas-training",
    path: "/atlas/training",
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  // 40-beacon-admin
  {
    name: "beacon-root",
    path: "/beacon-admin",
    hasRedirect: true,
    requiresAuth: true,
    product: "beacon",
  },
  {
    name: "beacon-icf-builder",
    path: "/beacon-admin/icf-builder",
    requiresAuth: true,
    requiresI18n: true,
    product: "beacon",
    hasRequiresRole: true,
  },
  {
    name: "beacon-econsent-authoring",
    path: "/beacon-admin/econsent-authoring",
    requiresAuth: true,
    requiresI18n: true,
    product: "beacon",
    hasRequiresRole: true,
  },
  {
    name: "beacon-dct",
    path: "/beacon-admin/dct",
    requiresAuth: true,
    product: "beacon",
    hasRequiresRole: true,
  },
  {
    name: "beacon-lay-summaries",
    path: "/beacon-admin/lay-summaries",
    requiresAuth: true,
    product: "beacon",
    hasRequiresRole: true,
  },
  // 50-assure
  {
    name: "assure-root",
    path: "/assure",
    hasRedirect: true,
    requiresAuth: true,
    product: "assure",
  },
  {
    name: "assure-quality",
    path: "/assure/quality",
    requiresAuth: true,
    product: "assure",
    hasRequiresRole: true,
  },
  {
    name: "assure-knowledge",
    path: "/assure/knowledge",
    requiresAuth: true,
    product: "assure",
    hasRequiresRole: true,
  },
  {
    name: "assure-audit",
    path: "/assure/audit",
    requiresAuth: true,
    product: "assure",
    hasRequiresRole: true,
  },
  {
    name: "assure-auditor",
    path: "/assure/auditor",
    requiresAuth: true,
    product: "assure",
    hasRequiresRole: true,
  },
  {
    name: "assure-exports",
    path: "/assure/exports",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "assure",
    hasRequiresRole: true,
  },
  // 90-legacy
  {
    name: "mdr",
    path: "/mdr",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "blueprint",
    hasRequiresRole: true,
  },
  {
    name: "digitization",
    path: "/digitization",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "blueprint",
    hasRequiresRole: true,
  },
  {
    name: "icf-builder",
    path: "/icf-builder",
    hasBeforeEnter: true,
    requiresAuth: true,
    requiresI18n: true,
    product: "beacon",
    hasRequiresRole: true,
  },
  {
    name: "econsent-authoring",
    path: "/econsent-authoring",
    hasBeforeEnter: true,
    requiresAuth: true,
    requiresI18n: true,
    product: "beacon",
    hasRequiresRole: true,
  },
  {
    name: "amendment-diff",
    path: "/amendment-diff",
    hasBeforeEnter: true,
    requiresAuth: true,
    hasRequiresRole: true,
  },
  {
    name: "observation",
    path: "/observations/:observationRef",
    requiresAuth: true,
    hasRequiresRole: true,
  },
  {
    name: "ecrf",
    path: "/ecrf",
    hasBeforeEnter: true,
    requiresAuth: true,
    requiresI18n: true,
    product: "folio",
    hasRequiresRole: true,
  },
  {
    name: "imaging",
    path: "/imaging",
    requiresAuth: true,
    hasRequiresRole: true,
  },
  {
    name: "devices",
    path: "/devices",
    requiresAuth: true,
    hasRequiresRole: true,
  },
  {
    name: "device-investigation",
    path: "/device-investigation",
    requiresAuth: true,
    hasRequiresRole: true,
  },
  {
    name: "adjudication",
    path: "/adjudication",
    requiresAuth: true,
    hasRequiresRole: true,
  },
  { name: "cec", path: "/cec", requiresAuth: true, hasRequiresRole: true },
  {
    name: "ctms",
    path: "/ctms",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "ssu",
    path: "/ssu",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "audit",
    path: "/audit",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "assure",
    hasRequiresRole: true,
  },
  {
    name: "auditor",
    path: "/auditor",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "assure",
    hasRequiresRole: true,
  },
  {
    name: "rules",
    path: "/rules",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "folio",
    hasRequiresRole: true,
  },
  {
    name: "coding",
    path: "/coding",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "folio",
    hasRequiresRole: true,
  },
  {
    name: "data-lock",
    path: "/data-lock",
    hasBeforeEnter: true,
    requiresAuth: true,
    hasRequiresRole: true,
  },
  {
    name: "lakehouse",
    path: "/lakehouse",
    requiresAuth: true,
    hasRequiresRole: true,
  },
  {
    name: "sensors",
    path: "/sensors",
    requiresAuth: true,
    hasRequiresRole: true,
  },
  { name: "labs", path: "/labs", requiresAuth: true, hasRequiresRole: true },
  {
    name: "dct",
    path: "/dct",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "beacon",
    hasRequiresRole: true,
  },
  {
    name: "safety",
    path: "/safety",
    requiresAuth: true,
    hasRequiresRole: true,
  },
  {
    name: "exports",
    path: "/exports",
    hasBeforeEnter: true,
    requiresAuth: true,
    hasRequiresRole: true,
  },
  {
    name: "etmf",
    path: "/etmf",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "quality",
    path: "/quality",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "assure",
    hasRequiresRole: true,
  },
  {
    name: "tickets",
    path: "/tickets",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "documents",
    path: "/documents",
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "knowledge",
    path: "/knowledge",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "assure",
    hasRequiresRole: true,
  },
  {
    name: "training",
    path: "/training",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "participant-wallet",
    path: "/participant-wallet",
    requiresAuth: true,
    product: "atlas",
    hasRequiresRole: true,
  },
  {
    name: "lay-summaries",
    path: "/lay-summaries",
    hasBeforeEnter: true,
    requiresAuth: true,
    product: "beacon",
    hasRequiresRole: true,
  },
];

describe("Router Autodiscovery Equivalence", () => {
  beforeEach(async () => {
    vi.unstubAllEnvs();
    setActivePinia(createPinia());
    setKeycloakClient(null);
    if (typeof window !== "undefined") {
      window.sessionStorage.clear();
      window.localStorage.clear();
    }
    await router.push("/login");
  });

  afterEach(() => {
    vi.unstubAllEnvs();
  });

  it("discovers all 69 routes in deterministic lexicographical module order with exact metadata and hooks", () => {
    const registeredRoutes = router.options.routes;
    expect(registeredRoutes).toHaveLength(69);
    expect(registeredRoutes.map((r) => r.name)).toEqual(
      EXPECTED_ROUTE_CATALOG.map((r) => r.name)
    );

    const allRecords = router.getRoutes();
    const primaryRoutes = allRecords.filter(
      (r) => typeof r.name === "string" && !r.aliasOf
    );
    const aliasRoutes = allRecords.filter((r) => Boolean(r.aliasOf));
    expect(primaryRoutes).toHaveLength(69);
    expect(aliasRoutes).toHaveLength(1);
    expect(aliasRoutes[0].path).toBe("/blueprint/studies/:studyCode?");

    const byName = new Map(primaryRoutes.map((r) => [String(r.name), r]));
    for (const expected of EXPECTED_ROUTE_CATALOG) {
      const actual = byName.get(expected.name);
      expect(actual, `Missing route ${expected.name}`).toBeDefined();
      expect(actual!.path).toBe(expected.path);
      expect(Boolean(actual!.redirect)).toBe(Boolean(expected.hasRedirect));
      expect(Boolean(actual!.beforeEnter)).toBe(
        Boolean(expected.hasBeforeEnter)
      );
      if (expected.requiresAuth !== undefined) {
        expect(actual!.meta.requiresAuth).toBe(expected.requiresAuth);
      }
      if (expected.requiresI18n !== undefined) {
        expect(actual!.meta.requiresI18n).toBe(expected.requiresI18n);
      }
      if (expected.product !== undefined) {
        expect(actual!.meta.product).toBe(expected.product);
      }
      const roles = actual!.meta.requiresRole as readonly string[] | undefined;
      expect(Boolean(roles && roles.length > 0)).toBe(
        Boolean(expected.hasRequiresRole)
      );
    }

    // Study alias resolution remains intact
    const aliasResolved = router.resolve("/blueprint/studies/CADENCE-101");
    expect(aliasResolved.name).toBe("study");
    expect(aliasResolved.params.studyCode).toBe("CADENCE-101");
  });

  it("aggregates all 47 WORKSPACE_ADMITTED_DESTINATIONS with exact admittedOrder values", () => {
    expect(WORKSPACE_ADMITTED_DESTINATIONS).toHaveLength(47);
    expect(WORKSPACE_ADMITTED_DESTINATIONS.map((d) => d.admittedOrder)).toEqual(
      [
        10, 11, 12, 13, 20, 21, 22, 23, 24, 30, 31, 32, 33, 34, 40, 41, 42, 43,
        50, 51, 52, 53, 54, 60, 61, 101, 102, 103, 104, 105, 106, 107, 108, 109,
        110, 111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122,
      ]
    );
  });

  it("preserves product root redirects and persona guard outcomes", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["CRA"];

    await router.push("/atlas");
    expect(router.currentRoute.value.path).toBe("/atlas/ctms");

    await router.push("/blueprint");
    expect(router.currentRoute.value.name).toBe("study");

    await router.push("/beacon-admin");
    expect(router.currentRoute.value.path).toBe("/beacon-admin/icf-builder");

    await router.push("/assure");
    expect(router.currentRoute.value.path).toBe("/assure/quality");
  });
});
