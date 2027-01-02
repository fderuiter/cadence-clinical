import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, reactive, ref, computed } from "vue";
import { mount } from "@vue/test-utils";
import type { RouteLocationNormalizedLoaded, Router } from "vue-router";
import { notifyScopeRevokedIfNeeded } from "../src/api/revocationBridge";
import {
  PRODUCT_SCOPE_CAPABILITIES,
  useAppShellRevocationSync,
} from "../src/composables/useAppShellRevocationSync";
import {
  workspaceDestinationRegistry,
  type CadenceRootProduct,
} from "../src/router/destinationRegistry";

const { requestGatewayJsonMock } = vi.hoisted(() => ({
  requestGatewayJsonMock: vi.fn(),
}));

vi.mock("../src/api/gatewayTransport", () => ({
  requestGatewayJson: requestGatewayJsonMock,
}));

vi.mock("../src/utils/demoMode.js", () => ({
  isDemoBuild: () => false,
}));

async function flushMicrotasks(): Promise<void> {
  await Promise.resolve();
  await Promise.resolve();
  await new Promise((resolve) => setTimeout(resolve, 0));
}

describe("useAppShellRevocationSync (WORK-NFR-701)", () => {
  beforeEach(() => {
    requestGatewayJsonMock.mockReset();
    workspaceDestinationRegistry.clearRevocations();
  });

  afterEach(() => {
    workspaceDestinationRegistry.clearRevocations();
  });

  function mountRevocationHarness() {
    const authStore = reactive({
      isAuthenticated: true,
      accessToken: "token-v1",
      identity: { tenantId: "tenant-1" },
    });
    const currentPath = ref("/folio/ecrf");
    const replaceMock = vi.fn((nextPath: string) => {
      currentPath.value = nextPath;
      return Promise.resolve();
    });
    const route = reactive({
      get path() {
        return currentPath.value;
      },
    }) as unknown as RouteLocationNormalizedLoaded;
    const router = {
      replace: replaceMock,
    } as unknown as Router;

    const activeProduct = ref<CadenceRootProduct>("folio");
    const activeStudyCode = ref("CADENCE-101");
    const workspaceScope = ref({ siteId: "SITE-101", subjectCode: "" });
    const normalizedRoles = ref<readonly string[]>(["site_investigator"]);
    const statusAnnouncement = ref("");

    const Host = defineComponent({
      setup() {
        useAppShellRevocationSync({
          authStore,
          route,
          router,
          activeProduct: computed(() => activeProduct.value),
          activeStudyCode: computed(() => activeStudyCode.value),
          workspaceScope: computed(() => workspaceScope.value),
          normalizedRoles: computed(() => normalizedRoles.value),
          statusAnnouncement,
        });
        return () => null;
      },
    });

    const wrapper = mount(Host);
    return {
      wrapper,
      authStore,
      currentPath,
      replaceMock,
      activeProduct,
      activeStudyCode,
      workspaceScope,
      statusAnnouncement,
    };
  }

  it("keeps the user in the workspace on a plain 403 (FOLIO.SCOPE_DENIED) without redirecting", async () => {
    const { wrapper, currentPath, replaceMock } = mountRevocationHarness();
    try {
      const revoked = notifyScopeRevokedIfNeeded(403, {
        code: "FOLIO.SCOPE_DENIED",
        detail: "Action not permitted for role",
      });

      await flushMicrotasks();
      expect(revoked).toBe(false);
      expect(replaceMock).not.toHaveBeenCalled();
      expect(currentPath.value).toBe("/folio/ecrf");
      expect(
        workspaceDestinationRegistry.isScopeRevoked({
          department: "folio",
          siteId: "SITE-101",
        })
      ).toBe(false);
    } finally {
      wrapper.unmount();
    }
  });

  it("evicts on explicit server revocation signal and restores access after a passing focus re-check", async () => {
    const { wrapper, currentPath, replaceMock, statusAnnouncement } =
      mountRevocationHarness();
    try {
      // 1. Server sends explicit revocation signal -> user is moved out of workspace
      const revoked = notifyScopeRevokedIfNeeded(403, {
        code: "K.Authority.Revoked",
        detail: "Site grant revoked by administrator",
      });
      await flushMicrotasks();

      expect(revoked).toBe(true);
      expect(replaceMock).toHaveBeenCalledTimes(1);
      expect(statusAnnouncement.value).toMatch(/access grant changed/i);
      expect(
        workspaceDestinationRegistry.isScopeRevoked({
          department: "folio",
          siteId: "SITE-101",
        })
      ).toBe(true);

      // 2. Subsequent passing focus re-check evaluates product capabilities with studyCode + siteId and restores scope
      requestGatewayJsonMock.mockResolvedValueOnce({
        capabilities: {
          "folio.subjects.read": true,
          "folio.esource.read": false,
          "folio.coding.read": false,
        },
      });
      window.dispatchEvent(new Event("focus"));
      await flushMicrotasks();

      expect(requestGatewayJsonMock).toHaveBeenCalledWith(
        "/api/v1/core/authority/evaluate",
        {
          method: "POST",
          body: {
            capabilities: [...PRODUCT_SCOPE_CAPABILITIES.folio],
            study_code: "CADENCE-101",
            site_code: "SITE-101",
          },
        }
      );
      expect(
        workspaceDestinationRegistry.isScopeRevoked({
          department: "folio",
          siteId: "SITE-101",
        })
      ).toBe(false);
      expect(currentPath.value).toBeTruthy();
    } finally {
      wrapper.unmount();
    }
  });

  it("revokes the active scope when focus re-check returns permitted: false for all product capabilities", async () => {
    const { wrapper, replaceMock } = mountRevocationHarness();
    try {
      requestGatewayJsonMock.mockResolvedValueOnce({
        capabilities: {
          "folio.subjects.read": false,
          "folio.esource.read": false,
          "folio.coding.read": false,
        },
      });

      window.dispatchEvent(new Event("focus"));
      await flushMicrotasks();

      expect(replaceMock).toHaveBeenCalledTimes(1);
      expect(
        workspaceDestinationRegistry.isScopeRevoked({
          department: "folio",
          siteId: "SITE-101",
        })
      ).toBe(true);
    } finally {
      wrapper.unmount();
    }
  });
});
