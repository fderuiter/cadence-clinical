import "fake-indexeddb/auto";
import { createApp, nextTick } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { setupMockServer } from "ui/testing";
import { getApiBaseUrl } from "../src/api/client.js";
import DemoBanner from "../src/components/DemoBanner.vue";
import { login, logout } from "../src/features/auth.js";
import {
  installPortalMockRouter,
  normalizePortalBasePath,
  startMockGateway,
} from "../src/mocks/browser.js";
import { createPortalDemoStore } from "../src/mocks/demoHandlers.js";
import { buildPortalGatewayHandlers } from "../src/mocks/handlers.js";
import { createPortalHistory } from "../src/router/index.js";
import { state } from "../src/stores/state.js";

const PORTAL_HEADERS = {
  Authorization: "Bearer demo-portal-token",
  "Content-Type": "application/json",
};

describe("Subject Portal Demo Isolation & Stateful MSW Handlers", () => {
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.restoreAllMocks();
  });

  it("activates local demo participant in login() without contacting Keycloak in demo builds", async () => {
    vi.stubEnv("VITE_DEMO_MODE", "true");
    const fetchSpy = vi.spyOn(globalThis, "fetch");

    logout();
    expect(state.session.userId).toBeNull();

    await login();

    expect(state.session.userId).toBe("SUBJ-101-001");
    expect(state.session.studyId).toBe("CADENCE-101");
    expect(state.session.siteId).toBe("SITE-101");
    expect(state.session.isOfflineMode).toBe(true);
    expect(state.session.isDemoMode).toBe(true);
    expect(state.session.token).toBeNull();

    const keycloakCalls = fetchSpy.mock.calls.filter(([url]) =>
      String(url).includes("8080")
    );
    expect(keycloakCalls).toEqual([]);
  });

  it("resolves same-origin API base URL in demo builds and localhost:8000 in standard builds", () => {
    vi.stubEnv("VITE_API_BASE_URL", "");
    vi.stubEnv("VITE_DEMO_MODE", "false");
    expect(getApiBaseUrl()).toBe("http://localhost:8000");

    vi.stubEnv("VITE_DEMO_MODE", "true");
    expect(getApiBaseUrl()).toBe(window.location.origin);
    expect(getApiBaseUrl()).not.toContain("localhost:8000");
  });

  it("normalizes portal base paths and installs in-process mock fetch router in demo builds without Service Worker multiplexing", async () => {
    expect(normalizePortalBasePath("/subject-portal/")).toBe(
      "/subject-portal/"
    );
    expect(normalizePortalBasePath("subject-portal")).toBe("/subject-portal/");
    expect(normalizePortalBasePath("/cadence-clinical/subject-portal")).toBe(
      "/cadence-clinical/subject-portal/"
    );

    const baseFetch = vi.fn(async () => new Response("live", { status: 200 }));
    const fakeTarget = {
      fetch: baseFetch,
      location: new URL("http://localhost:5174/subject-portal/"),
    };

    const skipped = await startMockGateway({
      env: { MODE: "production", VITE_DEMO_MODE: "false" },
      target: fakeTarget,
      quiet: true,
    });
    expect(skipped).toBeNull();
    expect(fakeTarget.fetch).toBe(baseFetch);

    const store = createPortalDemoStore();
    const controller = await startMockGateway({
      env: { MODE: "demo" },
      target: fakeTarget,
      handlers: buildPortalGatewayHandlers({ forceDemo: true, store }),
      quiet: true,
    });
    expect(controller).not.toBeNull();

    const healthRes = await fakeTarget.fetch("http://localhost:5174/health");
    expect(healthRes.status).toBe(200);

    controller.uninstall();
    expect(fakeTarget.fetch).toBe(baseFetch);

    const directRouter = installPortalMockRouter({
      target: fakeTarget,
      handlers: buildPortalGatewayHandlers({ forceDemo: true, store }),
    });
    const assignmentRes = await fakeTarget.fetch(
      "http://localhost:5174/api/v1/interop/assignments/subject/SUBJ-101-001",
      { headers: PORTAL_HEADERS }
    );
    expect(assignmentRes.status).toBe(200);
    directRouter.uninstall();
    expect(fakeTarget.fetch).toBe(baseFetch);
  });

  it("uses hash history in demo builds for subpath deep-link safety and web history in standard builds", () => {
    const demoHistory = createPortalHistory(
      { MODE: "demo" },
      { memory: false, base: "/cadence-clinical/subject-portal/" }
    );
    expect(demoHistory.base).toContain("#");
    expect(demoHistory.base).toContain("/cadence-clinical/subject-portal/");

    const prodHistory = createPortalHistory(
      { MODE: "production", VITE_DEMO_MODE: "false" },
      { memory: false, base: "/subject-portal/" }
    );
    expect(prodHistory.base).not.toContain("#");
  });

  it("renders DemoBanner cross-links to Documentation Portal and Staff Demo in demo mode and hides in standard mode", async () => {
    const pinia = createPinia();
    setActivePinia(pinia);

    vi.stubEnv("VITE_DEMO_MODE", "true");
    state.session.isDemoMode = true;
    const demoContainer = document.createElement("div");
    const demoApp = createApp(DemoBanner).use(pinia);
    demoApp.mount(demoContainer);
    await nextTick();

    expect(demoContainer.querySelector("#demo-mode-banner")).not.toBeNull();
    expect(
      demoContainer
        .querySelector("#participant-demo-link-docs")
        ?.getAttribute("href")
    ).toBe("/cadence-clinical/");
    expect(
      demoContainer
        .querySelector("#participant-demo-link-staff")
        ?.getAttribute("href")
    ).toBe("/cadence-clinical/demo/");
    demoApp.unmount();

    vi.stubEnv("VITE_DEMO_MODE", "false");
    state.session.isDemoMode = false;
    const prodContainer = document.createElement("div");
    const prodApp = createApp(DemoBanner).use(pinia);
    prodApp.mount(prodContainer);
    await nextTick();
    expect(prodContainer.querySelector("#demo-mode-banner")).toBeNull();
    prodApp.unmount();
  });

  describe("Fail-closed portal boundary & stateful session persistence", () => {
    let store;
    let server;
    const origin = window.location.origin;

    beforeEach(() => {
      store = createPortalDemoStore();
      server = setupMockServer(
        ...buildPortalGatewayHandlers({ forceDemo: true, store })
      );
      server.listen({ onUnhandledRequest: "error" });
    });

    afterEach(() => {
      server.close();
    });

    it("fails closed on unmocked portal API routes (501) and off-origin requests (503)", async () => {
      const unmockedRes = await fetch(
        `${origin}/api/v1/interop/unknown-demo-route`,
        { headers: PORTAL_HEADERS }
      );
      expect(unmockedRes.status).toBe(501);
      const unmockedBody = await unmockedRes.json();
      expect(unmockedBody.error).toBe("DEMO_UNMOCKED_ENDPOINT");

      const offOriginRes = await fetch("http://localhost:8080/realms/cadence");
      expect(offOriginRes.status).toBe(503);
      const offOriginBody = await offOriginRes.json();
      expect(offOriginBody.error).toBe("DEMO_OFF_ORIGIN_BLOCKED");
    });

    it("persists notification acknowledgements, ePRO submissions, and re-consent completion", async () => {
      const ackRes = await fetch(
        `${origin}/api/v1/interop/notifications/notif_01/acknowledge`,
        {
          method: "POST",
          headers: {
            ...PORTAL_HEADERS,
            "X-Change-Reason": "Participant read reminder",
          },
          body: JSON.stringify({}),
        }
      );
      expect(ackRes.status).toBe(200);

      const notifsRes = await fetch(
        `${origin}/api/v1/interop/subjects/SUBJ-101-001/notifications`,
        { headers: PORTAL_HEADERS }
      );
      expect(notifsRes.status).toBe(200);
      const notifs = await notifsRes.json();
      expect(notifs.find((n) => n.id === "notif_01")?.is_read).toBe(true);

      const submitRes = await fetch(`${origin}/api/v1/interop/epro/submit`, {
        method: "POST",
        headers: {
          ...PORTAL_HEADERS,
          "X-Change-Reason": "Daily diary submission",
        },
        body: JSON.stringify({
          assignment_id: "assign_01",
          subject_id: "SUBJ-101-001",
          responses: { vssbp: 120, vsdpb: 78, vshr: 68, pain_scale: 2 },
        }),
      });
      expect(submitRes.status).toBe(200);

      const assignRes = await fetch(
        `${origin}/api/v1/interop/assignments/subject/SUBJ-101-001`,
        { headers: PORTAL_HEADERS }
      );
      expect(assignRes.status).toBe(200);
      const assignments = await assignRes.json();
      expect(assignments.find((a) => a.id === "assign_01")?.status).toBe(
        "COMPLETED"
      );

      const pendingBefore = await (
        await fetch(
          `${origin}/api/v1/econsent/reconsent/pending/CADENCE-101?subject_pseudonym=SUBJ-101-001`,
          { headers: PORTAL_HEADERS }
        )
      ).json();
      expect(pendingBefore.length).toBe(1);
      expect(pendingBefore[0].study_id).toBe("CADENCE-101");

      const completeRes = await fetch(
        `${origin}/api/v1/econsent/reconsent/complete/${pendingBefore[0].id}`,
        {
          method: "POST",
          headers: {
            ...PORTAL_HEADERS,
            "X-Change-Reason": "Protocol Amendment Re-Consent Acknowledgment",
          },
          body: JSON.stringify({
            subject_pseudonym: "SUBJ-101-001",
          }),
        }
      );
      expect(completeRes.status).toBe(200);

      const pendingAfter = await (
        await fetch(
          `${origin}/api/v1/econsent/reconsent/pending/CADENCE-101?subject_pseudonym=SUBJ-101-001`,
          { headers: PORTAL_HEADERS }
        )
      ).json();
      expect(pendingAfter).toEqual([]);
    });
  });
});
