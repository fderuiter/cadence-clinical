import { describe, it, expect, beforeEach, afterEach, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { mount } from "@vue/test-utils";
import {
  createDestinationRegistry,
  STAFF_PRODUCT_DEFINITIONS,
  resolveProductFromRoute,
  buildProductSwitcherItems,
  workspaceDestinationRegistry,
  type AdmittedDestinationDeclaration,
  type DestinationContextIdentity,
} from "../src/router/destinationRegistry";
import { notifyScopeRevokedIfNeeded } from "../src/api/authorization.js";
import { router } from "../src/router";
import { useAuthStore } from "../src/stores/auth";
import * as productCatalog from "../src/catalog/productCatalog.js";
import { SCREEN_CATALOG } from "../src/router/screenCatalog.js";
import AppShellHeader from "../src/components/shell/AppShellHeader.vue";
import TelehealthDtpView from "../src/views/TelehealthDtpView.vue";
import LaySummaryPortal from "../src/views/LaySummaryPortal.vue";
import QualityCockpitView from "../src/views/QualityCockpitView.vue";

const BASE_CONTEXT: DestinationContextIdentity = {
  department: "clinical-ops",
  siteId: "SITE-101",
  studyCode: "CADENCE-101",
  roles: ["crc", "data_manager"],
};

function makeDecl(
  overrides: Partial<AdmittedDestinationDeclaration>
): AdmittedDestinationDeclaration {
  return {
    id: overrides.id ?? "decl-1",
    destinationKey: overrides.destinationKey ?? "folio-ecrf",
    contributionId: overrides.contributionId ?? "contrib-folio-v1",
    path: overrides.path ?? "/folio/ecrf",
    product: overrides.product ?? "folio",
    routeName: overrides.routeName ?? "folio-ecrf",
    requiredRoles: overrides.requiredRoles ?? ["crc", "data_manager"],
    department: overrides.department ?? "clinical-ops",
    siteId: overrides.siteId ?? "SITE-101",
    admitted: overrides.admitted ?? true,
    admittedOrder: overrides.admittedOrder ?? 1,
    revision: overrides.revision ?? 1,
  };
}

describe("WORK-FEAT-701: Admitted Destination Registry & Navigation Resolution", () => {
  it("Scenario 1: resolves destination via last-valid admitted declaration precedence for the active context", () => {
    const registry = createDestinationRegistry([
      makeDecl({
        id: "decl-v1",
        destinationKey: "folio-ecrf",
        contributionId: "contrib-v1",
        path: "/folio/ecrf",
        admittedOrder: 1,
        revision: 1,
      }),
      makeDecl({
        id: "decl-v2",
        destinationKey: "folio-ecrf",
        contributionId: "contrib-v2",
        path: "/folio/ecrf",
        admittedOrder: 2,
        revision: 2,
      }),
      makeDecl({
        id: "decl-unadmitted",
        destinationKey: "folio-ecrf",
        contributionId: "contrib-v3-unadmitted",
        path: "/folio/ecrf-unadmitted",
        admitted: false,
        admittedOrder: 3,
        revision: 3,
      }),
    ]);

    const result = registry.resolve("folio-ecrf", BASE_CONTEXT);

    expect(result.status).toBe("resolved");
    if (result.status === "resolved") {
      expect(result.declaration.contributionId).toBe("contrib-v2");
      expect(result.declaration.revision).toBe(2);
      expect(result.declaration.path).toBe("/folio/ecrf");
    }
  });

  it("Scenario 2: handles unknown destinations with a bounded unknown-destination outcome without crashing", () => {
    const registry = createDestinationRegistry([
      makeDecl({ destinationKey: "folio-ecrf", path: "/folio/ecrf" }),
    ]);

    const result = registry.resolve("nonexistent-destination", BASE_CONTEXT);

    expect(result.status).toBe("unavailable");
    if (result.status === "unavailable") {
      expect(result.reason).toBe("unknown-destination");
      expect(result.recoveryPath).toBeTruthy();
    }
  });

  it("Scenario 3: discards late async resolution responses when active context switches before settlement", async () => {
    const registry = createDestinationRegistry([
      makeDecl({
        destinationKey: "atlas-ctms",
        path: "/atlas/ctms",
        product: "atlas",
        routeName: "atlas-ctms",
        requiredRoles: ["cra"],
      }),
    ]);

    const originContext: DestinationContextIdentity = {
      department: "clinical-ops",
      siteId: "SITE-101",
      studyCode: "CADENCE-101",
      roles: ["cra"],
    };

    const result = await registry.openDestination(
      "atlas-ctms",
      originContext,
      async () => {
        // Simulate context switch while async fetch is in flight
        registry.setActiveContext({
          department: "oncology",
          siteId: "SITE-202",
          studyCode: "CADENCE-202",
          roles: ["cra"],
        });
        return { loaded: true };
      }
    );

    expect(result.status).toBe("discarded");
    if (result.status === "discarded") {
      expect(result.reason).toBe("context-changed");
    }
  });

  it("Scenario 4: denies unauthorized destinations fail-closed without disclosing target path or metadata", () => {
    const registry = createDestinationRegistry([
      makeDecl({
        destinationKey: "assure-audit",
        path: "/assure/audit",
        product: "assure",
        routeName: "assure-audit",
        requiredRoles: ["auditor", "tmf_auditor"],
      }),
    ]);

    const result = registry.resolve("assure-audit", BASE_CONTEXT);

    expect(result.status).toBe("denied");
    if (result.status === "denied") {
      expect(result.reason).toBe("unauthorized");
      expect("declaration" in result).toBe(false);
    }
  });

  it("Scenario 5: withholds destination rendering and supplies an authorized recovery path when grants are revoked post-navigation", async () => {
    const registry = createDestinationRegistry([
      makeDecl({
        destinationKey: "blueprint-studies",
        path: "/blueprint/studies",
        product: "blueprint",
        routeName: "study",
        requiredRoles: [],
      }),
      makeDecl({
        destinationKey: "assure-audit",
        path: "/assure/audit",
        product: "assure",
        routeName: "assure-audit",
        requiredRoles: ["auditor"],
      }),
    ]);

    const auditorContext: DestinationContextIdentity = {
      department: "clinical-ops",
      siteId: "SITE-101",
      studyCode: "CADENCE-101",
      roles: ["auditor"],
    };

    const result = await registry.openDestination(
      "assure-audit",
      auditorContext,
      async () => {
        registry.revokeGrant({
          department: "clinical-ops",
          siteId: "SITE-101",
        });
        return { sensitiveAuditRows: 42 };
      }
    );

    expect(result.status).toBe("revoked");
    if (result.status === "revoked") {
      expect(result.reason).toBe("grant-revoked");
      expect(result.recoveryPath).toBeTruthy();
      expect("payload" in result).toBe(false);
    }
  });
});

describe("2+8 Canonical Namespaces, Scope-Forwarding Legacy Redirects & Product Accent Binding", () => {
  beforeEach(async () => {
    vi.unstubAllEnvs();
    const pinia = createPinia();
    setActivePinia(pinia);
    await router.push("/login");
  });

  afterEach(() => {
    vi.unstubAllEnvs();
  });

  it("exposes exactly 5 canonical Tier 1/2 staff products with zero Tier 3 and zero retired labels", () => {
    const ids = STAFF_PRODUCT_DEFINITIONS.map((p) => p.id);
    const labels = STAFF_PRODUCT_DEFINITIONS.map((p) => p.label);
    expect(ids).toEqual(["blueprint", "folio", "atlas", "beacon", "assure"]);
    expect(labels).toEqual(["Blueprint", "Folio", "Atlas", "Beacon", "Assure"]);

    const serializedCatalog = JSON.stringify(productCatalog);
    expect(serializedCatalog).not.toMatch(/\b(Capture|Orbit|Engage)\b/);
    expect(SCREEN_CATALOG).toBeTruthy();
  });

  it("routes all 5 canonical namespaces and binds document.documentElement.dataset.cadenceProduct", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["Sponsor Admin"];

    const cases = [
      { path: "/blueprint/mdr", product: "blueprint" },
      { path: "/folio/rules", product: "folio" },
      { path: "/atlas/ctms", product: "atlas" },
      { path: "/beacon-admin/icf-builder", product: "beacon" },
      { path: "/assure/quality", product: "assure" },
    ];

    for (const c of cases) {
      await router.push(c.path);
      expect(router.currentRoute.value.path).toBe(c.path);
      expect(resolveProductFromRoute(router.currentRoute.value)).toBe(
        c.product
      );
      expect(document.documentElement.dataset.cadenceProduct).toBe(c.product);
    }
  });

  it("redirects legacy paths to canonical 2+8 namespaces while preserving studyId, siteId, and subjectId", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["Sponsor Admin"];

    const scopeQuery =
      "?studyId=CADENCE-101&siteId=SITE-101&subjectId=SUBJ-101-001";
    const redirects = [
      ["/mdr", "/blueprint/mdr"],
      ["/digitization", "/blueprint/digitization"],
      ["/rules", "/folio/rules"],
      ["/coding", "/folio/coding"],
      ["/ctms", "/atlas/ctms"],
      ["/ssu", "/atlas/ssu"],
      ["/etmf", "/atlas/etmf"],
      ["/tickets", "/atlas/tickets"],
      ["/training", "/atlas/training"],
      ["/icf-builder", "/beacon-admin/icf-builder"],
      ["/econsent-authoring", "/beacon-admin/econsent-authoring"],
      ["/dct", "/beacon-admin/dct"],
      ["/lay-summaries", "/beacon-admin/lay-summaries"],
      ["/quality", "/assure/quality"],
      ["/knowledge", "/assure/knowledge"],
      ["/audit", "/assure/audit"],
    ];

    for (const [legacy, canonical] of redirects) {
      await router.push(`${legacy}${scopeQuery}`);
      expect(router.currentRoute.value.path).toBe(canonical);
      expect(router.currentRoute.value.query).toMatchObject({
        studyId: "CADENCE-101",
        siteId: "SITE-101",
        subjectId: "SUBJ-101-001",
      });
    }
  });

  it("renders the inline 5-product switcher in AppShellHeader preserving clinical scope", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["Sponsor Admin"];
    await router.push("/blueprint/studies/CADENCE-101");

    const wrapper = mount(AppShellHeader, {
      global: {
        plugins: [router],
      },
      props: {
        workspaceScope: {
          studyCode: "CADENCE-101",
          siteId: "SITE-101",
          subjectCode: "SUBJ-101-001",
          participantRef: "",
        },
        activeStudyCode: "CADENCE-101",
        isCanvasRoute: true,
        isConductCanvasRoute: false,
        onboardingSummary: {
          completedTasksCount: 0,
          totalTasksCount: 5,
          isDrawerOpen: false,
        },
      },
    });

    const navLinks = wrapper.findAll("#primary-navigation .primary-nav-link");
    expect(navLinks.map((el) => el.text().trim())).toEqual([
      "Blueprint",
      "Folio",
      "Atlas",
      "Beacon",
      "Assure",
    ]);
    expect(wrapper.find("#nav-product-blueprint").classes()).toContain(
      "active"
    );

    const switcherItems = buildProductSwitcherItems({
      roles: ["sponsor_admin"],
      scope: {
        studyCode: "CADENCE-101",
        siteId: "SITE-101",
        subjectCode: "SUBJ-101-001",
      },
      activeProduct: "blueprint",
    });
    expect(switcherItems.find((i) => i.product === "folio")?.to).toContain(
      "studyId=CADENCE-101"
    );
    expect(switcherItems.find((i) => i.product === "atlas")?.to).toContain(
      "siteId=SITE-101"
    );
  });

  it("exports newly promoted Tier 1/2 staff views for live mounting", () => {
    expect(TelehealthDtpView).toBeTruthy();
    expect(LaySummaryPortal).toBeTruthy();
    expect(QualityCockpitView).toBeTruthy();
  });

  it("WORK-ADR-703: rejects unverified runtime declarations, non-self origins, and tampered integrity digests", () => {
    expect(() =>
      workspaceDestinationRegistry.register(
        makeDecl({
          id: "runtime-unverified-1",
          destinationKey: "assure-quality",
          path: "/assure/quality",
          product: "assure",
          routeName: "assure-quality",
          requiredRoles: ["sponsor_admin"],
          origin: "self",
          integrity: "sha256-tampered",
        })
      )
    ).toThrow(/sealed production admission policy/i);

    expect(() =>
      workspaceDestinationRegistry.register(
        makeDecl({
          id: "decl-assure-quality",
          destinationKey: "assure-quality",
          path: "/assure/quality",
          product: "assure",
          routeName: "assure-quality",
          requiredRoles: ["sponsor_admin"],
          origin: "https://evil.example.org" as "self",
        })
      )
    ).toThrow(/sealed production admission policy/i);
  });

  it("WORK-NFR-701: ignores ordinary HTTP 403 refusals (FOLIO.SCOPE_DENIED, K.Subscription.Expired), revokes on explicit revocation signals, and restores scope after a passing re-check", async () => {
    workspaceDestinationRegistry.clearRevocations();
    workspaceDestinationRegistry.setActiveContext({
      tenantId: "tenant-1",
      department: "assure",
      siteId: "SITE-101",
      studyCode: "CADENCE-101",
      roles: ["sponsor_admin"],
    });

    const events: Array<{
      department: string;
      siteId: string;
      reason?: string;
    }> = [];
    const unsub = workspaceDestinationRegistry.subscribeRevocations((e) => {
      events.push({
        department: e.department,
        siteId: e.siteId,
        reason: e.reason,
      });
    });

    try {
      // 1. K.Subscription.Expired must NOT revoke destination grants
      const subResult = notifyScopeRevokedIfNeeded(403, {
        code: "K.Subscription.Expired",
        detail: "Trial expired",
      });
      expect(subResult).toBe(false);
      expect(events).toHaveLength(0);

      // 2. Ordinary permission refusal (e.g. FOLIO.SCOPE_DENIED or bare 403) must NOT revoke workspace scope
      const plainDeniedResult = notifyScopeRevokedIfNeeded(403, {
        code: "FOLIO.SCOPE_DENIED",
        detail: "Caller is not permitted for this action",
      });
      expect(plainDeniedResult).toBe(false);
      expect(notifyScopeRevokedIfNeeded(403, { detail: "Forbidden" })).toBe(
        false
      );
      expect(events).toHaveLength(0);
      expect(
        workspaceDestinationRegistry.isScopeRevoked({
          department: "assure",
          siteId: "SITE-101",
        })
      ).toBe(false);

      // 3. Explicit HTTP 403 authority revocation MUST revoke and notify subscribers
      const revResult = notifyScopeRevokedIfNeeded(403, {
        code: "K.Authority.Revoked",
        detail: "Site grant revoked",
      });
      expect(revResult).toBe(true);
      expect(events).toHaveLength(1);
      expect(events[0]).toMatchObject({
        department: "assure",
        siteId: "SITE-101",
        reason: "Site grant revoked",
      });
      expect(
        workspaceDestinationRegistry.isScopeRevoked({
          department: "assure",
          siteId: "SITE-101",
        })
      ).toBe(true);

      // 4. Passing re-check restores the scope so the user can return without a full page reload
      expect(
        workspaceDestinationRegistry.clearScopeRevocation({
          department: "assure",
          siteId: "SITE-101",
        })
      ).toBe(true);
      expect(
        workspaceDestinationRegistry.isScopeRevoked({
          department: "assure",
          siteId: "SITE-101",
        })
      ).toBe(false);
    } finally {
      unsub();
      workspaceDestinationRegistry.clearRevocations();
    }
  });
});
