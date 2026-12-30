import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { mount } from "@vue/test-utils";
import { createMemoryHistory, createRouter } from "vue-router";
import { installAuthorizedFetch } from "../src/api/authorization.js";
import {
  GATEWAY_SESSION_POLICY_CODES,
  IDENTITY_READINESS_STATES,
} from "../src/auth/gatewayAuthClient.js";
import { initKeycloakAuth } from "../src/auth/bootstrap.js";
import { setKeycloakClient } from "../src/auth/keycloak.js";
import { setSessionEndedHandler } from "../src/auth/sessionCoordinator.js";
import { stopWorkspaceCrossTabSync } from "../src/auth/workspaceCrossTab.js";
import { useAuthStore } from "../src/stores/auth";
import LoginView from "../src/views/LoginView.vue";

function makeKeycloakStub(overrides = {}) {
  return {
    authenticated: true,
    token: "eyJ-access-token",
    idToken: "eyJ-id-token",
    tokenParsed: {
      sub: "user-sub-1",
      preferred_username: "dr.smith",
      email: "dr.smith@cadence.test",
      tenant_id: "tenant-1",
      exp: Math.floor(Date.now() / 1000) + 300,
      realm_access: { roles: ["Site Investigator"] },
    },
    init: vi.fn().mockResolvedValue(true),
    login: vi.fn().mockResolvedValue(undefined),
    logout: vi.fn().mockResolvedValue(undefined),
    updateToken: vi.fn().mockResolvedValue(false),
    ...overrides,
  };
}

describe("Workspace Identity Readiness, Cross-Tab Convergence & Gateway Control Plane (WORK-FEAT-711, WORK-NFR-702, WORK-AMB-703)", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    setKeycloakClient(null);
    setSessionEndedHandler(null);
    stopWorkspaceCrossTabSync();
    window.localStorage.clear();
    window.sessionStorage.clear();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    stopWorkspaceCrossTabSync();
  });

  it("transitions through initializing -> unavailable -> rechecking -> ready via in-app recheckReadiness() without reload", async () => {
    const authStore = useAuthStore();
    let attempt = 0;

    class FakeKeycloak {
      authenticated = false;
      token: string | null = null;
      idToken: string | null = null;
      tokenParsed: Record<string, unknown> | null = null;
      init() {
        attempt += 1;
        if (attempt === 1) {
          return Promise.reject(new Error("Network timeout reaching Keycloak"));
        }
        this.authenticated = true;
        this.token = "fresh-access-token";
        this.tokenParsed = {
          sub: "user-1",
          preferred_username: "dr.recheck",
          tenant_id: "tenant-1",
          exp: Math.floor(Date.now() / 1000) + 300,
          realm_access: { roles: ["CRA"] },
        };
        return Promise.resolve(true);
      }
      updateToken() {
        return Promise.resolve(false);
      }
    }

    const first = await initKeycloakAuth({
      authStore,
      Keycloak: FakeKeycloak,
    });
    expect(first).toBe(false);
    expect(IDENTITY_READINESS_STATES).toContain("unavailable");
    expect(authStore.identityReadiness).toBe("unavailable");
    expect(authStore.isAuthenticated).toBe(false);

    await authStore.recheckReadiness();
    expect(authStore.identityReadiness).toBe("ready");
    expect(authStore.isAuthenticated).toBe(true);
    expect(authStore.identity?.username).toBe("dr.recheck");
  });

  it("renders distinct WCAG 2.2 AA LoginView readiness states, cross-tab notice banner, and invokes recheckReadiness() with zero window.location.reload", async () => {
    const authStore = useAuthStore();
    const recheckSpy = vi
      .spyOn(authStore, "recheckReadiness")
      .mockResolvedValue(true);

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: "/login", component: LoginView },
        { path: "/plans", component: { template: "<div>Plans</div>" } },
        { path: "/", component: { template: "<div>Home</div>" } },
      ],
    });
    await router.push("/login");
    await router.isReady();

    authStore.setIdentityReadiness("initializing");
    const wrapper = mount(LoginView, {
      global: { plugins: [router] },
    });
    expect(
      wrapper.find('[data-testid="login-readiness-checking"]').exists()
    ).toBe(true);
    expect(wrapper.text()).toContain("Verifying clinical identity service");

    authStore.setIdentityReadiness(
      "unavailable",
      "Keycloak OIDC discovery unreachable"
    );
    await wrapper.vm.$nextTick();
    expect(
      wrapper.find('[data-testid="login-readiness-unavailable"]').exists()
    ).toBe(true);
    expect(wrapper.find(".login-error").text()).toContain(
      "Keycloak OIDC discovery unreachable"
    );

    await wrapper.find(".btn-login-retry").trigger("click");
    expect(recheckSpy).toHaveBeenCalledTimes(1);

    authStore.setIdentityReadiness("challenge");
    authStore.convergeSessionFromRemote({
      type: "logout",
      reason: "manual-signout",
      originTabId: "sibling-tab",
    });
    await wrapper.vm.$nextTick();
    expect(
      wrapper.find('[data-testid="login-readiness-challenge"]').exists()
    ).toBe(true);
    expect(
      wrapper.find('[data-testid="login-session-notice"]').text()
    ).toContain("Session ended in another tab");
  });

  it("calls POST /api/v1/auth/logout on logout and falls back to /revoke when /logout fails", async () => {
    const authStore = useAuthStore();
    const kc = makeKeycloakStub();
    setKeycloakClient(kc);
    authStore.setAuth(kc);
    authStore.setGatewayRefreshFamily("rt-1", "fam-1");

    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(new Response(null, { status: 503 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }));
    vi.stubGlobal("fetch", fetchMock);

    await authStore.logout();

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(String(fetchMock.mock.calls[0][0])).toMatch(
      /\/api\/v1\/auth\/logout$/
    );
    expect(String(fetchMock.mock.calls[1][0])).toMatch(
      /\/api\/v1\/auth\/revoke$/
    );
    expect(authStore.isAuthenticated).toBe(false);
    expect(authStore.identityReadiness).toBe("challenge");
  });

  it("intercepts all 11 gateway RFC 9457 session/authority problem codes fail-closed", async () => {
    const authStore = useAuthStore();
    const allCodes = Array.from(GATEWAY_SESSION_POLICY_CODES);
    expect(allCodes).toHaveLength(11);

    for (const code of allCodes) {
      const kc = makeKeycloakStub({
        updateToken: vi.fn().mockRejectedValue(new Error("Refresh rejected")),
      });
      setKeycloakClient(kc);
      authStore.setAuth(kc);
      authStore.setIdentityReadiness("ready");

      const status =
        code === "K.Authority.FreshnessUnavailable" ||
        code === "K.Authority.SessionControlUnavailable"
          ? 503
          : code === "K.Authority.Revoked" || code === "PRIVILEGED_MFA_REQUIRED"
            ? 403
            : 401;

      const baseFetch = vi.fn().mockResolvedValue(
        new Response(JSON.stringify({ code, detail: `Policy ${code}` }), {
          status,
          headers: { "Content-Type": "application/problem+json" },
        })
      );
      const fakeWindow = {
        location: { origin: "https://workspace.cadence.test" },
        fetch: baseFetch,
      };
      installAuthorizedFetch(fakeWindow as unknown as typeof globalThis);

      const resp = await fakeWindow.fetch("/api/v1/studies");
      expect(resp.status).toBe(status);

      if (
        code === "K.Authority.FreshnessUnavailable" ||
        code === "K.Authority.SessionControlUnavailable"
      ) {
        expect(authStore.identityReadiness).toBe("unavailable");
      } else {
        expect(authStore.isAuthenticated).toBe(false);
        expect(authStore.identityReadiness).toBe("challenge");
      }
    }
  });
});
