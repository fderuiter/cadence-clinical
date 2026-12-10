import { describe, it, expect, beforeEach, afterEach, vi } from "vitest";
import { createApp, defineComponent, h } from "vue";
import { createPinia, setActivePinia } from "pinia";
import { mount, flushPromises } from "@vue/test-utils";
import { router } from "../src/router";
import {
  createDestinationRegistry,
  buildProductSwitcherItems,
  workspaceDestinationRegistry,
  type AdmittedDestinationDeclaration,
} from "../src/router/destinationRegistry";
import { registerI18nApp } from "../src/i18n/runtime.js";
import { useAuthStore } from "../src/stores/auth";
import { buildWorkspacePaletteItems } from "../src/canvas/paletteExecution";
import AppShell from "../src/components/AppShell.vue";
import AppShellHeader from "../src/components/shell/AppShellHeader.vue";

const SEEDED_KEYCLOAK_STAFF_ROLES = [
  "site_investigator",
  "crc",
  "trial_coordinator",
  "sponsor_designer",
  "data_manager",
  "sponsor_admin",
  "cra",
  "monitor",
  "auditor",
  "tmf_auditor",
  "pharmacist",
  "unblinded_statistician",
] as const;

describe("Unified 2+8 Workspace Shell Routing, RBAC Admission, Lazy i18n, and WORK-FEAT-701 Runtime Enforcement", () => {
  beforeEach(async () => {
    vi.unstubAllEnvs();
    vi.stubEnv("VITE_DEMO_MODE", "false");
    workspaceDestinationRegistry.clearRevocations();
    const pinia = createPinia();
    setActivePinia(pinia);
    await router.push("/login");
  });

  afterEach(() => {
    workspaceDestinationRegistry.clearRevocations();
    vi.unstubAllEnvs();
  });

  it("lazily installs vue-i18n in non-demo builds before mounting /folio/ecrf, /beacon-admin/icf-builder, and /beacon-admin/econsent-authoring", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["sponsor_admin"];

    const probeApp = createApp(
      defineComponent({
        render: () => h("div"),
      })
    );
    registerI18nApp(probeApp);

    expect(probeApp.config.globalProperties.$t).toBeUndefined();

    for (const path of [
      "/folio/ecrf",
      "/beacon-admin/icf-builder",
      "/beacon-admin/econsent-authoring",
    ]) {
      await router.push(path);
      expect(router.currentRoute.value.path).toBe(path);
      expect(typeof probeApp.config.globalProperties.$t).toBe("function");
    }
  });

  it("routes every visible AppShellHeader product tab and Cmd+K Products item without /forbidden across all 12 seeded Keycloak staff roles", async () => {
    for (const role of SEEDED_KEYCLOAK_STAFF_ROLES) {
      const authStore = useAuthStore();
      authStore.isAuthenticated = true;
      authStore.rawRoles = [role];

      await router.push("/blueprint/studies/CADENCE-101");

      const headerWrapper = mount(AppShellHeader, {
        global: { plugins: [router] },
        props: {
          workspaceScope: {
            studyCode: "CADENCE-101",
            siteId: "SITE-104",
            subjectCode: "",
            participantRef: "",
          },
          activeStudyCode: "CADENCE-101",
          isCanvasRoute: true,
          isConductCanvasRoute: false,
          onboardingSummary: {
            completedTasksCount: 0,
            totalTasksCount: 0,
            isDrawerOpen: false,
          },
        },
      });

      const tabLinks = headerWrapper.findAll(
        "#primary-navigation .primary-nav-link"
      );
      expect(tabLinks.length, `role ${role} has visible tabs`).toBeGreaterThan(
        0
      );

      for (const link of tabLinks) {
        const href = link.attributes("href") || "";
        expect(href, `role ${role} link ${link.text()}`).toBeTruthy();
        await router.push(href);
        expect(
          router.currentRoute.value.path,
          `role ${role} clicking tab ${link.text()} (${href})`
        ).not.toBe("/forbidden");
        expect(
          router.currentRoute.value.path,
          `role ${role} clicking tab ${link.text()} (${href})`
        ).not.toBe("/unavailable");
      }

      headerWrapper.unmount();

      const paletteProducts = buildWorkspacePaletteItems({
        isAuthenticated: true,
        normalizedRoles: authStore.normalizedRoles,
        activeStudyCode: "CADENCE-101",
        activeSiteId: "SITE-104",
      }).filter((item) => item.group === "Products");

      expect(
        paletteProducts.length,
        `role ${role} has Cmd+K products`
      ).toBeGreaterThan(0);

      for (const productItem of paletteProducts) {
        const targetPath = productItem.target.routePath || "";
        await router.push(targetPath);
        expect(
          router.currentRoute.value.path,
          `role ${role} Cmd+K ${productItem.label} (${targetPath})`
        ).not.toBe("/forbidden");
      }
    }
  });

  it("enforces role-accurate Folio, Atlas, and Assure landing resolution without drift", () => {
    const scope = { studyCode: "CADENCE-101", siteId: "SITE-104" };

    const tcItems = buildProductSwitcherItems({
      roles: ["trial_coordinator"],
      scope,
      activeProduct: "blueprint",
    });
    expect(tcItems.find((i) => i.product === "folio")?.to).toContain(
      "/folio/ecrf"
    );
    expect(tcItems.find((i) => i.product === "atlas")?.to).toContain(
      "/atlas/ssu"
    );

    const pharmacistItems = buildProductSwitcherItems({
      roles: ["pharmacist"],
      scope,
      activeProduct: "blueprint",
    });
    expect(pharmacistItems.find((i) => i.product === "atlas")?.to).toContain(
      "/atlas/ssu"
    );
    expect(pharmacistItems.find((i) => i.product === "assure")?.to).toContain(
      "/assure/knowledge"
    );

    const designerItems = buildProductSwitcherItems({
      roles: ["sponsor_designer"],
      scope,
      activeProduct: "blueprint",
    });
    expect(designerItems.find((i) => i.product === "folio")?.to).toContain(
      "/folio/rules"
    );
    expect(designerItems.find((i) => i.product === "atlas")).toBeUndefined();
    expect(designerItems.find((i) => i.product === "assure")?.to).toContain(
      "/assure/quality"
    );

    const auditorItems = buildProductSwitcherItems({
      roles: ["auditor"],
      scope,
      activeProduct: "blueprint",
    });
    expect(auditorItems.find((i) => i.product === "atlas")?.to).toContain(
      "/atlas/etmf"
    );
    expect(auditorItems.find((i) => i.product === "assure")?.to).toContain(
      "/assure/quality"
    );

    // Custom registry with Assure audit-only (no quality/knowledge) routes AUDIT_ROLES -> /assure/audit and hides Assure for unauthorized roles
    const auditOnlyDecl: AdmittedDestinationDeclaration = {
      id: "custom:assure-audit",
      destinationKey: "assure-audit",
      contributionId: "custom-assure",
      path: "/assure/audit",
      product: "assure",
      routeName: "assure-audit",
      requiredRoles: ["auditor"],
      admitted: true,
      admittedOrder: 1,
      revision: 1,
    };
    const customRegistry = createDestinationRegistry([auditOnlyDecl]);
    expect(
      buildProductSwitcherItems({
        roles: ["auditor"],
        scope,
        activeProduct: "core",
        registry: customRegistry,
      }).find((i) => i.product === "assure")?.to
    ).toContain("/assure/audit");
    expect(
      buildProductSwitcherItems({
        roles: ["pharmacist"],
        scope,
        activeProduct: "core",
        registry: customRegistry,
      }).find((i) => i.product === "assure")
    ).toBeUndefined();
  });

  it("synchronizes active workspace context in AppShell and redirects on post-navigation grant revocation", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["cra"];

    await router.push("/atlas/ctms?studyId=CADENCE-101&siteId=SITE-104");

    const shellWrapper = mount(AppShell, {
      global: { plugins: [router] },
    });
    await flushPromises();

    const activeContext = workspaceDestinationRegistry.getActiveContext();
    expect(activeContext).toMatchObject({
      department: "atlas",
      siteId: "SITE-104",
      studyCode: "CADENCE-101",
    });

    // Revoke grant for active Atlas site scope and trigger route re-evaluation
    workspaceDestinationRegistry.revokeGrant({
      department: "atlas",
      siteId: "SITE-104",
    });

    await router.push(
      "/atlas/ctms?studyId=CADENCE-101&siteId=SITE-104&refresh=1"
    );
    await flushPromises();

    expect(router.currentRoute.value.path).toBe("/blueprint/studies");

    shellWrapper.unmount();
  });
});
