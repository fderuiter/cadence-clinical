import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { setupServer } from "msw/node";
import { createPinia, setActivePinia } from "pinia";
import { getApiBaseUrl } from "../src/api/authorization.js";
import { createOpenApiClient, getBaseUrl } from "../src/api/client";
import ProposalReview from "../src/components/ai/ProposalReview.vue";
import {
  ensureServiceWorkerController,
  normalizeBasePath,
  resolveWebServiceWorkerOptions,
  startMswWorker,
} from "../src/mocks/browser.js";
import { createWebDemoStore } from "../src/mocks/demoStore.js";
import { buildWebGatewayHandlers } from "../src/mocks/handlers.js";
import {
  AVAILABLE_SCREENS,
  DEMO_AVAILABLE_SCREENS,
  isScreenAvailable,
} from "../src/router/availability.js";
import { createAppHistory, router } from "../src/router";
import { useAuthStore } from "../src/stores/auth.js";

const DEMO_HEADERS = {
  Authorization: "Bearer demo-token-001",
  "Content-Type": "application/json",
};

describe("Isolated static demo builds & stateful MSW handlers (web)", () => {
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.restoreAllMocks();
  });

  describe("Base-aware MSW worker registration & startup", () => {
    it("resolves mockServiceWorker.js relative to BASE_URL with matching scope", () => {
      expect(normalizeBasePath("/cadence-clinical/")).toBe(
        "/cadence-clinical/"
      );
      expect(normalizeBasePath("cadence-clinical")).toBe("/cadence-clinical/");
      expect(normalizeBasePath("")).toBe("/");

      expect(resolveWebServiceWorkerOptions("/cadence-clinical/")).toEqual({
        url: "/cadence-clinical/mockServiceWorker.js",
        options: { scope: "/cadence-clinical/" },
      });
      expect(resolveWebServiceWorkerOptions("/")).toEqual({
        url: "/mockServiceWorker.js",
        options: { scope: "/" },
      });
      expect(resolveWebServiceWorkerOptions("/cadence-clinical/demo/")).toEqual(
        {
          url: "/cadence-clinical/demo/mockServiceWorker.js",
          options: { scope: "/cadence-clinical/demo/" },
        }
      );
    });

    it("uses hash history in demo builds for subpath deep-link safety and web history in standard builds", () => {
      const demoHistory = createAppHistory(
        { MODE: "demo" },
        "/cadence-clinical/demo/"
      );
      expect(demoHistory.base).toContain("#");
      expect(demoHistory.base).toContain("/cadence-clinical/demo/");

      const prodHistory = createAppHistory(
        { MODE: "production", VITE_DEMO_MODE: "false" },
        "/cadence-clinical/"
      );
      expect(prodHistory.base).not.toContain("#");
    });

    it("awaits worker.start with error unhandled-frame mode in demo builds", async () => {
      let markStarted;
      const startBarrier = new Promise((resolve) => {
        markStarted = resolve;
      });
      const fakeWorker = {
        start: vi.fn(() => startBarrier),
      };

      let settled = false;
      const startup = startMswWorker({
        worker: fakeWorker,
        baseUrl: "/cadence-clinical/",
        env: { MODE: "demo" },
        quiet: true,
      }).then((res) => {
        settled = true;
        return res;
      });

      expect(settled).toBe(false);
      markStarted({ scope: "/cadence-clinical/" });
      const registration = await startup;

      expect(settled).toBe(true);
      expect(registration).toEqual({ scope: "/cadence-clinical/" });
      expect(fakeWorker.start).toHaveBeenCalledWith({
        onUnhandledFrame: "error",
        quiet: true,
        serviceWorker: {
          url: "/cadence-clinical/mockServiceWorker.js",
          options: { scope: "/cadence-clinical/" },
        },
      });
    });

    it("waits for controllerchange when navigator.serviceWorker.ready resolves before controller is set", async () => {
      const originalDescriptor = Object.getOwnPropertyDescriptor(
        globalThis.navigator,
        "serviceWorker"
      );
      const listeners = new Set();
      const fakeServiceWorker = {
        controller: null,
        ready: Promise.resolve({ active: {} }),
        addEventListener: vi.fn((event, cb) => {
          if (event === "controllerchange") {
            listeners.add(cb);
          }
        }),
        removeEventListener: vi.fn((event, cb) => {
          if (event === "controllerchange") {
            listeners.delete(cb);
          }
        }),
      };

      Object.defineProperty(globalThis.navigator, "serviceWorker", {
        configurable: true,
        value: fakeServiceWorker,
      });

      try {
        let settled = false;
        const waitPromise = ensureServiceWorkerController(1000).then(() => {
          settled = true;
        });

        await Promise.resolve();
        await Promise.resolve();
        expect(settled).toBe(false);

        fakeServiceWorker.controller = { scriptURL: "/mockServiceWorker.js" };
        for (const cb of [...listeners]) {
          cb();
        }

        await waitPromise;
        expect(settled).toBe(true);
      } finally {
        if (originalDescriptor) {
          Object.defineProperty(
            globalThis.navigator,
            "serviceWorker",
            originalDescriptor
          );
        } else {
          delete globalThis.navigator.serviceWorker;
        }
      }
    });
  });

  describe("Same-origin API base URL isolation in demo mode", () => {
    it("targets window.location.origin in demo builds and localhost:8000 in standard builds when unconfigured", () => {
      vi.stubEnv("VITE_API_BASE_URL", "");
      vi.stubEnv("VITE_DEMO_MODE", "false");
      expect(getApiBaseUrl()).toBe("http://localhost:8000");
      expect(getBaseUrl()).toBe("http://localhost:8000");

      vi.stubEnv("VITE_DEMO_MODE", "true");
      expect(getApiBaseUrl()).toBe(window.location.origin);
      expect(getBaseUrl()).toBe(window.location.origin);
      expect(getApiBaseUrl()).not.toContain("localhost:8000");
    });
  });

  describe("Fail-closed demo boundary & stateful OpenAPI handlers", () => {
    let store;
    let server;
    const origin = window.location.origin;

    beforeEach(() => {
      store = createWebDemoStore();
      server = setupServer(
        ...buildWebGatewayHandlers({ forceDemo: true, store })
      );
      server.listen({ onUnhandledRequest: "error" });
    });

    afterEach(() => {
      server.close();
    });

    it("fails closed on unmocked API routes (501) and off-origin requests (503)", async () => {
      const unmockedRes = await fetch(
        `${origin}/api/v1/unimplemented/demo-check`,
        {
          headers: DEMO_HEADERS,
        }
      );
      expect(unmockedRes.status).toBe(501);
      const unmockedBody = await unmockedRes.json();
      expect(unmockedBody.error).toBe("DEMO_UNMOCKED_ENDPOINT");

      const offOriginApi = await fetch("http://localhost:8080/realms/cadence");
      expect(offOriginApi.status).toBe(503);
      const offOriginBody = await offOriginApi.json();
      expect(offOriginBody.error).toBe("DEMO_OFF_ORIGIN_BLOCKED");
    });

    it("persists subject enrollment and state transitions across subsequent reads", async () => {
      const initialRes = await fetch(
        `${origin}/api/v1/execution/subjects?study_id=DEMO-01`,
        { headers: DEMO_HEADERS }
      );
      expect(initialRes.status).toBe(200);
      const initialPage = await initialRes.json();
      expect(initialPage.items.length).toBe(2);

      const createRes = await fetch(`${origin}/api/v1/execution/subjects`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "X-Change-Reason": "Enroll synthetic participant",
        },
        body: JSON.stringify({
          study_id: "DEMO-01",
          site_id: "SITE-101",
          subject_id: "SUBJ-1004",
          status: "SCREENED",
        }),
      });
      expect(createRes.status).toBe(201);
      const created = await createRes.json();
      expect(created.subject_id).toBe("SUBJ-1004");

      const patchRes = await fetch(
        `${origin}/api/v1/execution/subjects/${created.id}/state`,
        {
          method: "PATCH",
          headers: {
            ...DEMO_HEADERS,
            "X-Change-Reason": "Confirm eligibility",
          },
          body: JSON.stringify({ status: "ENROLLED" }),
        }
      );
      expect(patchRes.status).toBe(200);

      const lookupCreatedRes = await fetch(
        `${origin}/api/v1/kernel/enrollments/lookup?study_code=DEMO-01&subject_code=SUBJ-1004`,
        { headers: DEMO_HEADERS }
      );
      expect(lookupCreatedRes.status).toBe(200);
      const lookupCreated = await lookupCreatedRes.json();
      expect(lookupCreated).toMatchObject({
        study_code: "DEMO-01",
        site_code: "SITE-101",
        subject_code: "SUBJ-1004",
        enrollment_ref: `enrollment:${created.id}@1`,
      });
      expect(lookupCreated.study_ref).toMatch(/^study:.*@1$/);
      expect(lookupCreated.study_site_ref).toMatch(/^study_site:.*@1$/);

      const lookupWrongSiteRes = await fetch(
        `${origin}/api/v1/kernel/enrollments/lookup?study_code=DEMO-01&subject_code=SUBJ-1004&site_code=SITE-999`,
        { headers: DEMO_HEADERS }
      );
      expect(lookupWrongSiteRes.status).toBe(404);
      expect(lookupWrongSiteRes.headers.get("Content-Type")).toContain(
        "application/problem+json"
      );

      const updatedRes = await fetch(
        `${origin}/api/v1/execution/subjects?study_id=DEMO-01`,
        { headers: DEMO_HEADERS }
      );
      const updatedPage = await updatedRes.json();
      expect(updatedPage.items.length).toBe(3);
      const persisted = updatedPage.items.find(
        (subj) => subj.id === created.id
      );
      expect(persisted?.status).toBe("ENROLLED");
    });

    it("persists eCRF form value saves, signatures, and query workflow transitions", async () => {
      const openRes = await fetch(`${origin}/api/v1/execution/forms`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "X-Change-Reason": "Open baseline vitals form",
        },
        body: JSON.stringify({
          enrollment_id: "00000000-0000-0000-0000-000000001001",
          visit_code: "VISIT-BASELINE",
          form_code: "FORM-VITALS",
        }),
      });
      expect(openRes.status).toBe(201);
      const opened = await openRes.json();

      const stateBeforeRes = await fetch(
        `${origin}/api/v1/execution/forms/${opened.form_id}`,
        { headers: DEMO_HEADERS }
      );
      const stateBefore = await stateBeforeRes.json();
      const sbpBefore = stateBefore.items.find(
        (it) => it.item_id === "item-sysbp"
      );
      expect(sbpBefore.value.value).toBe("128");

      const saveRes = await fetch(
        `${origin}/api/v1/execution/forms/${opened.form_id}/values`,
        {
          method: "PUT",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-save-1",
            "X-Change-Reason": "Source worksheet update",
          },
          body: JSON.stringify({
            values: [
              {
                item_id: "item-sysbp",
                expected_revision: sbpBefore.revision,
                value: {
                  type: "quantity",
                  value: "122",
                  unit: "mm[Hg]",
                  comparator: null,
                },
              },
            ],
          }),
        }
      );
      expect(saveRes.status).toBe(200);

      const raiseQueryRes = await fetch(
        `${origin}/api/v1/execution/forms/${opened.form_id}/queries`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "X-Change-Reason": "Verify cuff position",
          },
          body: JSON.stringify({
            observation_id: sbpBefore.observation_id,
            revision: 2,
            text: "Please confirm seated 5-minute rest before reading.",
          }),
        }
      );
      expect(raiseQueryRes.status).toBe(201);
      const raised = await raiseQueryRes.json();
      expect(raised.status).toBe("open");

      const answerRes = await fetch(
        `${origin}/api/v1/execution/forms/${opened.form_id}/queries/${raised.query_id}/answer`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "X-Change-Reason": "Site coordinator response",
          },
          body: JSON.stringify({
            text: "Confirmed seated rest per protocol section 6.2.",
          }),
        }
      );
      expect(answerRes.status).toBe(200);
      const answered = await answerRes.json();
      expect(answered.status).toBe("answered");

      const signRes = await fetch(
        `${origin}/api/v1/execution/forms/${opened.form_id}/signatures`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "X-Change-Reason": "Investigator review complete",
          },
          body: JSON.stringify({ meaning: "approved" }),
        }
      );
      expect(signRes.status).toBe(201);

      const rereadRes = await fetch(
        `${origin}/api/v1/execution/forms/${opened.form_id}`,
        { headers: DEMO_HEADERS }
      );
      const reread = await rereadRes.json();
      const sbpAfter = reread.items.find((it) => it.item_id === "item-sysbp");
      expect(sbpAfter.value.value).toBe("122");
      expect(sbpAfter.revision).toBe(2);
      expect(reread.signatures.length).toBe(1);

      const listRes = await fetch(
        `${origin}/api/v1/execution/forms?enrollment_id=00000000-0000-0000-0000-000000001001`, // deid-ignore
        { headers: DEMO_HEADERS }
      );
      expect(listRes.status).toBe(200);
      const summaries = await listRes.json();
      const baselineSummary = summaries.find(
        (s) => s.form_id === opened.form_id
      );
      expect(baselineSummary).toMatchObject({
        complete: true,
        missing_required_count: 0,
        open_query_count: 1,
        answered_query_count: 1,
        signed: true,
        signature_superseded: false,
        signature_count: 1,
      });

      const unscheduledRes = await fetch(`${origin}/api/v1/execution/forms`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "X-Change-Reason": "Open unscheduled adverse event form",
        },
        body: JSON.stringify({
          enrollment_id: "00000000-0000-0000-0000-000000001001", // deid-ignore
          collection_spec_id: "form-adverse-event",
          planned_activity_id: null,
          collected_at: "2026-08-05T14:00:00Z", // deid-ignore
        }),
      });
      expect(unscheduledRes.status).toBe(201);
      const unscheduled = await unscheduledRes.json();
      expect(unscheduled.planned_activity_id).toBeNull();
      expect(unscheduled.collection_title).toBe("Adverse Event (CDASH AE)");
    });

    it("persists kernel observation corrections and enforces expected_version conflict checks", async () => {
      const obsRef = "observation:00000000-0000-0000-0000-000000000001";
      const getRes = await fetch(
        `${origin}/api/v1/kernel/observations/${encodeURIComponent(obsRef)}`,
        { headers: DEMO_HEADERS }
      );
      expect(getRes.status).toBe(200);
      const initialObs = await getRes.json();
      expect(initialObs.version).toBe(1);

      const correctRes = await fetch(
        `${origin}/api/v1/kernel/observations/${encodeURIComponent(obsRef)}/corrections`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-obs-correct-1",
            "X-Change-Reason": "Transcription correction against source",
          },
          body: JSON.stringify({
            expected_version: 1,
            value: {
              type: "quantity",
              value: "124",
              unit: "mm[Hg]",
              comparator: null,
            },
          }),
        }
      );
      expect(correctRes.status).toBe(200);

      const staleRes = await fetch(
        `${origin}/api/v1/kernel/observations/${encodeURIComponent(obsRef)}/corrections`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-obs-stale",
            "X-Change-Reason": "Stale version check",
          },
          body: JSON.stringify({
            expected_version: 1,
            value: {
              type: "quantity",
              value: "120",
              unit: "mm[Hg]",
              comparator: null,
            },
          }),
        }
      );
      expect(staleRes.status).toBe(409);

      const rereadRes = await fetch(
        `${origin}/api/v1/kernel/observations/${encodeURIComponent(obsRef)}`,
        { headers: DEMO_HEADERS }
      );
      const updatedObs = await rereadRes.json();
      expect(updatedObs.version).toBe(2);
      expect(updatedObs.value.value).toBe("124");
      expect(updatedObs.revisions.length).toBe(2);
      expect(updatedObs.revisions[1].number).toBe(2);
    });

    it("persists site activation, SSU certification, and contextual help resolution", async () => {
      const certifyRes = await fetch(
        `${origin}/api/v1/ctms/startup/sites/SITE-102/greenlight/certify?study_id=DEMO-01&country_code=US`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "X-Change-Reason": "SSU readiness sign-off",
          },
        }
      );
      expect(certifyRes.status).toBe(200);

      const matrixRes = await fetch(
        `${origin}/api/v1/ctms/startup/matrix?country_code=US`,
        { headers: DEMO_HEADERS }
      );
      expect(matrixRes.status).toBe(200);
      const matrix = await matrixRes.json();
      const site102 = matrix.find((s) => s.site_id === "SITE-102");
      expect(site102?.overall_status).toBe("APPROVED");
      expect(site102?.greenlight_token).toContain("SITE-102");

      const preComplianceRes = await fetch(
        `${origin}/api/v1/execution/sites/SITE-102/compliance-status?study_id=DEMO-01`,
        { headers: DEMO_HEADERS }
      );
      expect(preComplianceRes.status).toBe(200);
      const preCompliance = await preComplianceRes.json();
      expect(preCompliance.is_activated).toBe(false);

      const activateRes = await fetch(
        `${origin}/api/v1/execution/sites/SITE-102/activate`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "X-Change-Reason": "Greenlight package verified",
          },
          body: JSON.stringify({ study_id: "DEMO-01" }),
        }
      );
      expect(activateRes.status).toBe(200);

      const postComplianceRes = await fetch(
        `${origin}/api/v1/execution/sites/SITE-102/compliance-status?study_id=DEMO-01`,
        { headers: DEMO_HEADERS }
      );
      expect(postComplianceRes.status).toBe(200);
      const postCompliance = await postComplianceRes.json();
      expect(postCompliance.is_activated).toBe(true);
      expect(postCompliance.activated_by).toBeTruthy();
      expect(postCompliance.activated_at).toBeTruthy();

      const schemesRes = await fetch(
        `${origin}/api/v1/execution/randomization/schemes?study_id=DEMO-01`,
        { headers: DEMO_HEADERS }
      );
      expect(schemesRes.status).toBe(200);
      const schemes = await schemesRes.json();
      expect(schemes.length).toBeGreaterThanOrEqual(1);

      const kitsRes = await fetch(
        `${origin}/api/v1/execution/rtsm/kits/inventory/DEMO-01/SITE-101`,
        { headers: DEMO_HEADERS }
      );
      expect(kitsRes.status).toBe(200);
      const kits = await kitsRes.json();
      expect(Array.isArray(kits)).toBe(true);

      const helpRes = await fetch(
        `${origin}/api/v1/knowledge/contextual-help?route=/ecrf&persona=super_admin`,
        { headers: DEMO_HEADERS }
      );
      expect(helpRes.status).toBe(200);
      const help = await helpRes.json();
      expect(help.primary_article).toBeTruthy();
    });

    it("supports kernel SDV verifications, retractions, and study-wide query worklist filters", async () => {
      const obsRef = "observation:00000000-0000-0000-0000-000000000001";
      const enrollmentRef = "enrollment:00000000-0000-0000-0000-000000001001";

      const verifyRes = await fetch(
        `${origin}/api/v1/kernel/observations/${encodeURIComponent(obsRef)}/verifications`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-sdv-1",
            "X-Change-Reason": "Verified against EHR source",
          },
          body: JSON.stringify({
            enrollment_ref: enrollmentRef,
            revision: 1,
          }),
        }
      );
      expect(verifyRes.status).toBe(201);
      const verified = await verifyRes.json();
      expect(verified.kind).toBe("Verified");
      expect(verified.ref).toMatch(/^assertion:/);

      const retractRes = await fetch(
        `${origin}/api/v1/kernel/assertions/${encodeURIComponent(verified.ref)}/retraction`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-retract-1",
            "X-Change-Reason": "Withdrawn after chart update",
          },
          body: JSON.stringify({
            enrollment_ref: enrollmentRef,
          }),
        }
      );
      expect(retractRes.status).toBe(200);
      const retracted = await retractRes.json();
      expect(retracted.retracts).toBe(verified.ref);

      const studyQueriesRes = await fetch(
        `${origin}/api/v1/execution/forms/queries?study_id=00000000-0000-0000-0000-000000000001&status=open&site=SITE-101`,
        { headers: DEMO_HEADERS }
      );
      expect(studyQueriesRes.status).toBe(200);
      const studyQueries = await studyQueriesRes.json();
      expect(studyQueries.length).toBeGreaterThanOrEqual(1);
      expect(studyQueries[0].site_code).toBe("SITE-101");
      expect(studyQueries[0].subject_code).toBe("SUBJ-1001");
    });

    it("lists participant forms for Clinical Canvas and resolves study_site enrollment children and zoom lineage", async () => {
      const studyRef = "study:00000000-0000-0000-0000-000000000001";
      const studyChildrenRes = await fetch(
        `${origin}/api/v1/kernel/nodes/${encodeURIComponent(studyRef)}/children`,
        { headers: DEMO_HEADERS }
      );
      expect(studyChildrenRes.status).toBe(200);
      const studyChildren = await studyChildrenRes.json();
      const site101 = studyChildren.find(
        (c) => c.node.kind === "study_site" && c.node.code === "SITE-101"
      );
      expect(site101).toBeTruthy();

      const siteChildrenRes = await fetch(
        `${origin}/api/v1/kernel/nodes/${encodeURIComponent(site101.node.ref)}/children`,
        { headers: DEMO_HEADERS }
      );
      expect(siteChildrenRes.status).toBe(200);
      const siteChildren = await siteChildrenRes.json();
      const subj1001 = siteChildren.find(
        (c) => c.node.kind === "enrollment" && c.node.code === "SUBJ-1001"
      );
      expect(subj1001?.node.ref).toBe(
        "enrollment:00000000-0000-0000-0000-000000001001"
      );

      const zoomPathRes = await fetch(
        `${origin}/api/v1/kernel/nodes/${encodeURIComponent(subj1001.node.ref)}/path`,
        { headers: DEMO_HEADERS }
      );
      expect(zoomPathRes.status).toBe(200);
      const zoomSteps = await zoomPathRes.json();
      expect(zoomSteps.find((s) => s.level === "study_site")?.label).toBe(
        "SITE-101"
      );
      expect(zoomSteps.find((s) => s.level === "enrollment")?.label).toBe(
        "SUBJ-1001"
      );

      const missingEnrollmentRes = await fetch(
        `${origin}/api/v1/execution/forms`,
        { headers: DEMO_HEADERS }
      );
      expect(missingEnrollmentRes.status).toBe(400);

      const enrollmentId = "00000000-0000-0000-0000-000000001001";
      const listRes = await fetch(
        `${origin}/api/v1/execution/forms?enrollment_id=${enrollmentId}`,
        { headers: DEMO_HEADERS }
      );
      expect(listRes.status).toBe(200);
      const initialForms = await listRes.json();
      expect(initialForms.length).toBe(1);
      expect(initialForms[0].collection_spec_id).toBe("form-vital-signs");
      expect(initialForms[0].collection_title).toBe("Vital Signs (CDASH VS)");
      expect(initialForms[0].item_count).toBe(4);
      expect(initialForms[0].recorded_count).toBe(4);
      expect(initialForms[0].complete).toBe(true);

      const openChemRes = await fetch(`${origin}/api/v1/execution/forms`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "X-Change-Reason": "Open chemistry panel in canvas",
        },
        body: JSON.stringify({
          enrollment_id: enrollmentId,
          collection_spec_id: "form-chem-panel",
          planned_activity_id: "visit-week4",
        }),
      });
      expect(openChemRes.status).toBe(201);

      const updatedListRes = await fetch(
        `${origin}/api/v1/execution/forms?enrollment_id=${enrollmentId}`,
        { headers: DEMO_HEADERS }
      );
      const updatedForms = await updatedListRes.json();
      expect(updatedForms.length).toBe(2);
      const chemSummary = updatedForms.find(
        (f) => f.collection_spec_id === "form-chem-panel"
      );
      expect(chemSummary?.collection_title).toBe(
        "Clinical Chemistry Panel (CDASH LB)"
      );
      expect(chemSummary?.complete).toBe(false);
    });

    it("serves stateful kernel entitlements and in-place tier upgrades without hitting 501 boundary", async () => {
      const initialRes = await fetch(`${origin}/api/v1/kernel/entitlements`, {
        headers: DEMO_HEADERS,
      });
      expect(initialRes.status).toBe(200);
      const initialEntitlements = await initialRes.json();
      expect(initialEntitlements.tier).toBe("Complete");

      const upgradeRes = await fetch(
        `${origin}/api/v1/kernel/entitlements/tier`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "demo-tier-select-1",
            "X-Change-Reason": "Evaluate Select tier in demo",
          },
          body: JSON.stringify({ tier: "Select" }),
        }
      );
      expect(upgradeRes.status).toBe(200);
      const upgraded = await upgradeRes.json();
      expect(upgraded.tier).toBe("Select");
      expect(upgraded.product_families).toEqual([
        "Blueprint",
        "Capture",
        "Orbit",
        "Engage",
        "Allocate",
      ]);

      const subsequentRes = await fetch(
        `${origin}/api/v1/kernel/entitlements`,
        { headers: DEMO_HEADERS }
      );
      const subsequent = await subsequentRes.json();
      expect(subsequent.tier).toBe("Select");

      setActivePinia(createPinia());
      vi.stubEnv("VITE_DEMO_MODE", "true");
      const authStore = useAuthStore();
      authStore.startDemoSession();
      const loaded = await authStore.loadEntitlements({ force: true });
      expect(loaded?.tier).toBe("Select");
      expect(authStore.entitlements?.tier).toBe("Select");
    });
  });

  describe("Demo route availability & router guard behavior", () => {
    it("unlocks DEMO_AVAILABLE_SCREENS only in demo builds while preserving AVAILABLE_SCREENS in standard builds", () => {
      expect(AVAILABLE_SCREENS.has("mdr")).toBe(false);
      expect(DEMO_AVAILABLE_SCREENS.has("mdr")).toBe(true);

      expect(isScreenAvailable("mdr", { MODE: "production" })).toBe(false);
      expect(isScreenAvailable("rules", { MODE: "test" })).toBe(false);
      expect(isScreenAvailable("mdr", { MODE: "demo" })).toBe(true);
      expect(isScreenAvailable("rules", { VITE_DEMO_MODE: "true" })).toBe(true);
      expect(isScreenAvailable("nonexistent-route", { MODE: "demo" })).toBe(
        false
      );
    });

    it("navigates to /mdr in demo mode without redirecting to /unavailable", async () => {
      setActivePinia(createPinia());
      const authStore = useAuthStore();

      vi.stubEnv("VITE_DEMO_MODE", "true");
      authStore.startDemoSession();

      await router.push("/mdr");
      await router.isReady();

      expect(router.currentRoute.value.name).toBe("mdr");
    });

    it("rewrites default createOpenApiClient requests when VITE_API_BASE_URL updates after client construction", async () => {
      vi.stubEnv("VITE_API_BASE_URL", "");
      const client = createOpenApiClient();

      const seenRequests = [];
      vi.spyOn(globalThis, "fetch").mockImplementation(async (input) => {
        const req = input instanceof Request ? input : new Request(input);
        seenRequests.push({
          url: req.url,
          method: req.method,
          body:
            req.method === "GET" || req.method === "HEAD"
              ? null
              : await req.text(),
        });
        return new Response(JSON.stringify({ ok: true }), {
          status: 200,
          headers: { "Content-Type": "application/json" },
        });
      });

      vi.stubEnv("VITE_API_BASE_URL", "http://127.0.0.1:45678");
      await client.POST("/api/v1/kernel/observations/correct", {
        body: { value: "125" },
      });

      expect(seenRequests).toHaveLength(1);
      expect(seenRequests[0].url).toBe(
        "http://127.0.0.1:45678/api/v1/kernel/observations/correct"
      );
      expect(seenRequests[0].method).toBe("POST");
      expect(JSON.parse(seenRequests[0].body)).toEqual({ value: "125" });
    });
  });

  describe("Governed AI proposal review & deterministic rejection (ADR-2635)", () => {
    let store;
    let server;

    beforeEach(() => {
      vi.stubEnv("VITE_DEMO_MODE", "true");
      store = createWebDemoStore();
      server = setupServer(
        ...buildWebGatewayHandlers({ forceDemo: true, store })
      );
      server.listen({ onUnhandledRequest: "error" });
    });

    afterEach(() => {
      server.close();
    });

    it("seeds Open AutomationAgent proposal on CADENCE-101, resolves plan/proposal nodes, and records deterministic Rejected decision in ProposalReview.vue", async () => {
      const pinia = createPinia();
      setActivePinia(pinia);
      const authStore = useAuthStore();
      authStore.startDemoSession();
      authStore.switchPersona("sponsor_designer");

      const origin = window.location.origin;
      const openListRes = await fetch(
        `${origin}/api/v1/kernel/studies/CADENCE-101/proposals?status=Open&limit=5`,
        { headers: DEMO_HEADERS }
      );
      expect(openListRes.status).toBe(200);
      const openProposals = await openListRes.json();
      expect(openProposals).toHaveLength(1);
      const seeded = openProposals[0];
      expect(seeded.status).toBe("Open");
      expect(seeded.proposed_by_kind).toBe("AutomationAgent");
      expect(seeded.model_id).toBe("cadence-protocol-guardian-1.2");

      const planNodeRes = await fetch(
        `${origin}/api/v1/kernel/nodes/${encodeURIComponent(seeded.plan.ref)}`,
        { headers: DEMO_HEADERS }
      );
      expect(planNodeRes.status).toBe(200);
      const planNode = await planNodeRes.json();
      expect(planNode.kind).toBe("plan");
      expect(planNode.title).toContain("Protocol Amendment 2");

      const propNodeRes = await fetch(
        `${origin}/api/v1/kernel/nodes/${encodeURIComponent(seeded.ref)}`,
        { headers: DEMO_HEADERS }
      );
      expect(propNodeRes.status).toBe(200);
      const propNode = await propNodeRes.json();
      expect(propNode.kind).toBe("proposal");
      expect(propNode.status).toBe("Open");

      await router.push("/studies/CADENCE-101");
      await router.isReady();

      const wrapper = mount(ProposalReview, {
        props: {
          studyCode: "CADENCE-101",
          proposalRef: seeded.ref,
          reviewer: "qa_director",
        },
        global: { plugins: [pinia, router] },
      });
      await vi.waitFor(() => {
        expect(wrapper.find("#proposal-review-ai").exists()).toBe(true);
      });

      expect(wrapper.find("#proposal-review-state").text()).toBe("Open");
      expect(wrapper.find("#proposal-approve-blockers").text()).toContain(
        "source"
      );

      // Open both sources (plan + protocol_version)
      await wrapper.find("#proposal-source-open-0").trigger("click");
      await flushPromises();
      await wrapper.find("#proposal-source-open-1").trigger("click");
      await vi.waitFor(() => {
        expect(wrapper.find("#proposal-review-open-rule").text()).toContain(
          "2 of 2 opened"
        );
      });

      // Reject proposal with reason
      await wrapper
        .find("#proposal-reject-reason")
        .setValue(
          "Week 4 PK trough window cannot widen beyond +/-2 days per clinical pharmacology plan."
        );
      await wrapper.find("#proposal-reject-form").trigger("submit");
      await vi.waitFor(() => {
        expect(wrapper.find("#proposal-review-state").text()).toBe("Rejected");
      });

      expect(wrapper.find("#proposal-review-decision-text").text()).toContain(
        "Rejected by"
      );
      expect(wrapper.find("#proposal-review-decision-text").text()).toContain(
        "Week 4 PK trough window"
      );

      wrapper.unmount();
    });

    it("enforces HTTP 422 on reserved null flavors and <10-char X-Change-Reason while preserving content_hash and MissingValue.Detail across MSW endpoints", async () => {
      const pinia = createPinia();
      setActivePinia(pinia);
      const authStore = useAuthStore();
      authStore.startDemoSession();
      authStore.switchPersona("crc");

      const origin = window.location.origin;
      const formId = "00000000-0000-0000-0000-000000002001"; // deid-ignore
      const obsRef = "observation:00000000-0000-0000-0000-000000003001"; // deid-ignore

      const initialFormRes = await fetch(
        `${origin}/api/v1/execution/forms/${formId}`,
        { headers: DEMO_HEADERS }
      );
      expect(initialFormRes.status).toBe(200);
      const initialForm = await initialFormRes.json();
      const initialHash = initialForm.content_hash;
      const firstItem = initialForm.items[0];

      // 1. PUT /api/v1/execution/forms/:formId/values rejects <10-char X-Change-Reason and Masked/NotAsked atomically without mutating content_hash
      const shortFormReasonRes = await fetch(
        `${origin}/api/v1/execution/forms/${formId}/values`,
        {
          method: "PUT",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-short-form-1",
            "X-Change-Reason": "  short  ",
          },
          body: JSON.stringify({
            values: [
              {
                item_id: firstItem.item_id,
                value: {
                  type: "missing",
                  reason: "NotDone",
                  detail: "Patient declined cuff",
                },
                expected_revision: firstItem.revision,
              },
            ],
          }),
        }
      );
      expect(shortFormReasonRes.status).toBe(422);
      expect((await shortFormReasonRes.json()).code).toBe(
        "K.Command.ReasonForChangeRequired"
      );

      for (const reserved of ["Masked", "NotAsked"]) {
        const reservedFormRes = await fetch(
          `${origin}/api/v1/execution/forms/${formId}/values`,
          {
            method: "PUT",
            headers: {
              ...DEMO_HEADERS,
              "Idempotency-Key": `idem-reserved-form-${reserved}`,
              "X-Change-Reason": "Attempted reserved null flavor submission",
            },
            body: JSON.stringify({
              values: [
                {
                  item_id: firstItem.item_id,
                  value: {
                    type: "missing",
                    reason: "NotDone",
                    detail: "Valid item in mixed batch",
                  },
                  expected_revision: firstItem.revision,
                },
                {
                  item_id: "PULSE",
                  value: { type: "missing", reason: reserved },
                },
              ],
            }),
          }
        );
        expect(reservedFormRes.status).toBe(422);
        expect((await reservedFormRes.json()).code).toBe(
          "K.Collection.ValuesInvalid"
        );
      }

      const unchangedFormRes = await fetch(
        `${origin}/api/v1/execution/forms/${formId}`,
        { headers: DEMO_HEADERS }
      );
      expect((await unchangedFormRes.json()).content_hash).toBe(initialHash);

      // Valid reasoned MissingValue with detail persists through reload
      const validFormSaveRes = await fetch(
        `${origin}/api/v1/execution/forms/${formId}/values`,
        {
          method: "PUT",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-valid-form-missing-detail",
            "X-Change-Reason": "Recorded missing reason per triage flowsheet",
          },
          body: JSON.stringify({
            values: [
              {
                item_id: firstItem.item_id,
                value: {
                  type: "missing",
                  reason: "NotDone",
                  detail: "Participant declined repeat measurement",
                },
                expected_revision: firstItem.revision,
              },
            ],
          }),
        }
      );
      expect(validFormSaveRes.status).toBe(200);
      const reloadedForm = await (
        await fetch(`${origin}/api/v1/execution/forms/${formId}`, {
          headers: DEMO_HEADERS,
        })
      ).json();
      expect(
        reloadedForm.items.find((it) => it.item_id === firstItem.item_id).value
      ).toEqual({
        type: "missing",
        reason: "NotDone",
        detail: "Participant declined repeat measurement",
      });

      // 2. POST /api/v1/kernel/observations rejects Masked/NotAsked and <10-char X-Change-Reason, and records valid MissingValue.Detail
      for (const reserved of ["Masked", "NotAsked"]) {
        const recReserved = await fetch(
          `${origin}/api/v1/kernel/observations`,
          {
            method: "POST",
            headers: {
              ...DEMO_HEADERS,
              "Idempotency-Key": `idem-obs-rec-${reserved}`,
              "X-Change-Reason": "Initial clinical observation capture",
            },
            body: JSON.stringify({
              enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
              concept: "TEMP",
              value: { type: "missing", reason: reserved },
            }),
          }
        );
        expect(recReserved.status).toBe(422);
        expect((await recReserved.json()).code).toBe(
          "K.Observation.ValueInvalid"
        );
      }

      const recShort = await fetch(`${origin}/api/v1/kernel/observations`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "Idempotency-Key": "idem-obs-rec-short",
          "X-Change-Reason": "  short  ",
        },
        body: JSON.stringify({
          enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
          concept: "TEMP",
          value: {
            type: "missing",
            reason: "NotDone",
            detail: "Probe unavailable",
          },
        }),
      });
      expect(recShort.status).toBe(422);

      const recMissingReason = await fetch(
        `${origin}/api/v1/kernel/observations`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-obs-rec-missing-reason",
          },
          body: JSON.stringify({
            enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
            concept: "TEMP",
            value: {
              type: "missing",
              reason: "NotDone",
              detail: "Probe unavailable",
            },
          }),
        }
      );
      expect(recMissingReason.status).toBe(422);
      expect((await recMissingReason.json()).code).toBe(
        "K.Command.ReasonForChangeRequired"
      );

      // Pre-seeded eCRF observation IDs cannot be overwritten via POST /api/v1/kernel/observations
      const seededObsBefore = await (
        await fetch(
          `${origin}/api/v1/kernel/observations/observation:${encodeURIComponent(firstItem.observation_id)}`,
          { headers: DEMO_HEADERS }
        )
      ).json();
      const dupSeededRes = await fetch(`${origin}/api/v1/kernel/observations`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "Idempotency-Key": "idem-obs-rec-dup-seeded",
          "X-Change-Reason": "Attempted overwrite of seeded form observation",
        },
        body: JSON.stringify({
          observation_id: firstItem.observation_id,
          enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
          concept: firstItem.concept || "SYSBP",
          value: {
            type: "quantity",
            value: "999",
            unit: "mm[Hg]",
            comparator: null,
          },
        }),
      });
      expect(dupSeededRes.status).toBe(409);
      expect((await dupSeededRes.json()).code).toBe(
        "K.Aggregate.AlreadyExists"
      );
      const seededObsAfter = await (
        await fetch(
          `${origin}/api/v1/kernel/observations/observation:${encodeURIComponent(firstItem.observation_id)}`,
          { headers: DEMO_HEADERS }
        )
      ).json();
      expect(seededObsAfter).toEqual(seededObsBefore);

      const recValid = await fetch(`${origin}/api/v1/kernel/observations`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "Idempotency-Key": "idem-obs-rec-valid",
          "X-Change-Reason": "Documented unavailable tympanic thermometer",
        },
        body: JSON.stringify({
          observation_id: "00000000-0000-0000-0000-000000006499", // deid-ignore
          enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
          concept: "TEMP",
          value: {
            type: "missing",
            reason: "NotDone",
            detail: "Probe unavailable",
          },
        }),
      });
      expect(recValid.status).toBe(201);
      expect(recValid.headers.get("Location")).toBe(
        "/api/v1/kernel/observations/observation:00000000-0000-0000-0000-000000006499" // deid-ignore
      );
      const recCreated = await recValid.json();
      expect(recCreated.ref).toBe(
        "observation:00000000-0000-0000-0000-000000006499" // deid-ignore
      );
      expect(recCreated.value).toEqual({
        type: "missing",
        reason: "NotDone",
        detail: "Probe unavailable",
      });

      // Correct and verify the created observation so it has multi-revision lineage, SDV assertions, and audit history
      const recCorrectedRes = await fetch(
        `${origin}/api/v1/kernel/observations/${encodeURIComponent(recCreated.ref)}/corrections`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-obs-rec-corr-1",
            "X-Change-Reason": "Updated detail from signed nursing note",
          },
          body: JSON.stringify({
            expected_version: 1,
            value: {
              type: "missing",
              reason: "NotDone",
              detail: "Tympanic probe out for biomedical calibration",
            },
          }),
        }
      );
      expect(recCorrectedRes.status).toBe(200);

      const recVerifiedRes = await fetch(
        `${origin}/api/v1/kernel/observations/${encodeURIComponent(recCreated.ref)}/verifications`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-obs-rec-sdv-1",
            "X-Change-Reason": "Verified nursing calibration log against EHR",
          },
          body: JSON.stringify({
            enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
            revision: 2,
          }),
        }
      );
      expect(recVerifiedRes.status).toBe(201);

      const beforeDupSnapshot = await (
        await fetch(
          `${origin}/api/v1/kernel/observations/${encodeURIComponent(recCreated.ref)}`,
          { headers: DEMO_HEADERS }
        )
      ).json();
      expect(beforeDupSnapshot.version).toBe(2);
      expect(beforeDupSnapshot.revisions).toHaveLength(2);
      expect(beforeDupSnapshot.assertions).toHaveLength(1);
      expect(beforeDupSnapshot.audit.length).toBeGreaterThanOrEqual(3);

      // Replaying the exact same Idempotency-Key + payload returns the original 201 outcome (K-TX-3) without resetting revision 2, assertions, or audit history
      const replayRes = await fetch(`${origin}/api/v1/kernel/observations`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "Idempotency-Key": "idem-obs-rec-valid",
          "X-Change-Reason": "Documented unavailable tympanic thermometer",
        },
        body: JSON.stringify({
          observation_id: "00000000-0000-0000-0000-000000006499", // deid-ignore
          enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
          concept: "TEMP",
          value: {
            type: "missing",
            reason: "NotDone",
            detail: "Probe unavailable",
          },
        }),
      });
      expect(replayRes.status).toBe(201);
      expect(await replayRes.json()).toEqual(recCreated);

      // Reusing the same Idempotency-Key with a different payload fails with 409 K.Command.IdempotencyConflict
      const idempotencyConflictRes = await fetch(
        `${origin}/api/v1/kernel/observations`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-obs-rec-valid",
            "X-Change-Reason": "Documented unavailable tympanic thermometer",
          },
          body: JSON.stringify({
            observation_id: "00000000-0000-0000-0000-000000006499", // deid-ignore
            enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
            concept: "TEMP",
            value: {
              type: "quantity",
              value: "37.2",
              unit: "Cel",
              comparator: null,
            },
          }),
        }
      );
      expect(idempotencyConflictRes.status).toBe(409);
      expect(await idempotencyConflictRes.json()).toMatchObject({
        status: 409,
        code: "K.Command.IdempotencyConflict",
        title: "K.Command.IdempotencyConflict",
        detail:
          "The idempotency key was already used with a different payload.",
      });

      // Duplicate observation_id with new Idempotency-Keys (bare UUID, uppercase UUID, versioned NodeRef, and prefixed observation: NodeRef) must fail with 409 K.Aggregate.AlreadyExists without overwriting value or history
      for (const [idx, dupId] of [
        "00000000-0000-0000-0000-000000006499", // deid-ignore
        "00000000-0000-0000-0000-000000006499".toUpperCase(), // deid-ignore
        "observation:00000000-0000-0000-0000-000000006499", // deid-ignore
        "observation:00000000-0000-0000-0000-000000006499@1", // deid-ignore
      ].entries()) {
        const dupRes = await fetch(`${origin}/api/v1/kernel/observations`, {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": `idem-obs-rec-dup-${idx}`,
            "X-Change-Reason": "Attempted duplicate observation creation",
          },
          body: JSON.stringify({
            observation_id: dupId,
            enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
            concept: "TEMP",
            value: {
              type: "quantity",
              value: "37.2",
              unit: "Cel",
              comparator: null,
            },
          }),
        });
        expect(dupRes.status).toBe(409);
        expect(dupRes.headers.get("Content-Type")).toContain(
          "application/problem+json"
        );
        expect(await dupRes.json()).toMatchObject({
          status: 409,
          code: "K.Aggregate.AlreadyExists",
          title: "K.Aggregate.AlreadyExists",
          detail: "An aggregate with the same identity already exists.",
        });
      }

      const afterDupSnapshot = await (
        await fetch(
          `${origin}/api/v1/kernel/observations/${encodeURIComponent(recCreated.ref)}`,
          { headers: DEMO_HEADERS }
        )
      ).json();
      expect(afterDupSnapshot).toEqual(beforeDupSnapshot);

      // Omitting observation_id allocates a fresh canonical observation:<uuid> and replays the same ID on idempotent retry
      const recAutoId = await fetch(`${origin}/api/v1/kernel/observations`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "Idempotency-Key": "idem-obs-rec-auto-id",
          "X-Change-Reason": "Recorded repeat oral temperature reading",
        },
        body: JSON.stringify({
          enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
          concept: "TEMP",
          value: {
            type: "quantity",
            value: "36.8",
            unit: "Cel",
            comparator: null,
          },
        }),
      });
      expect(recAutoId.status).toBe(201);
      const recAutoCreated = await recAutoId.json();
      expect(recAutoCreated.ref).toMatch(
        /^observation:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/
      );

      const recAutoReplay = await fetch(
        `${origin}/api/v1/kernel/observations`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "Idempotency-Key": "idem-obs-rec-auto-id",
            "X-Change-Reason": "Recorded repeat oral temperature reading",
          },
          body: JSON.stringify({
            enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
            concept: "TEMP",
            value: {
              type: "quantity",
              value: "36.8",
              unit: "Cel",
              comparator: null,
            },
          }),
        }
      );
      expect(recAutoReplay.status).toBe(201);
      expect(await recAutoReplay.json()).toEqual(recAutoCreated);

      // Unrecorded observation_id slots allocated by opening a new form also reject duplicate standalone creation
      const openedFormRes = await fetch(`${origin}/api/v1/execution/forms`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "Idempotency-Key": "idem-open-followup-form",
          "X-Change-Reason": "Opened unscheduled follow-up vitals form",
        },
        body: JSON.stringify({
          enrollment_id: initialForm.enrollment_id,
          collection_spec_id: "form-vital-signs",
          planned_activity_id: "visit-week-4",
        }),
      });
      expect(openedFormRes.status).toBe(201);
      const openedFormSummary = await openedFormRes.json();
      const openedFormDetail = await (
        await fetch(
          `${origin}/api/v1/execution/forms/${openedFormSummary.form_id}`,
          { headers: DEMO_HEADERS }
        )
      ).json();
      const unrecordedSlotId = openedFormDetail.items[0].observation_id;
      const dupSlotRes = await fetch(`${origin}/api/v1/kernel/observations`, {
        method: "POST",
        headers: {
          ...DEMO_HEADERS,
          "Idempotency-Key": "idem-obs-rec-dup-slot",
          "X-Change-Reason": "Attempted hijack of form-allocated observation",
        },
        body: JSON.stringify({
          observation_id: unrecordedSlotId,
          enrollment_ref: `enrollment:${initialForm.enrollment_id}`,
          concept: "SYSBP",
          value: {
            type: "quantity",
            value: "140",
            unit: "mm[Hg]",
            comparator: null,
          },
        }),
      });
      expect(dupSlotRes.status).toBe(409);
      expect((await dupSlotRes.json()).code).toBe("K.Aggregate.AlreadyExists");

      // 3. POST /api/v1/kernel/observations/:ref/corrections rejects Masked/NotAsked and <10-char X-Change-Reason
      for (const reserved of ["Masked", "NotAsked"]) {
        const corrReserved = await fetch(
          `${origin}/api/v1/kernel/observations/${encodeURIComponent(obsRef)}/corrections`,
          {
            method: "POST",
            headers: {
              ...DEMO_HEADERS,
              "Idempotency-Key": `idem-obs-corr-${reserved}`,
              "X-Change-Reason": "Attempted reserved correction reason",
            },
            body: JSON.stringify({
              expected_version: 1,
              value: { type: "missing", reason: reserved },
            }),
          }
        );
        expect(corrReserved.status).toBe(422);
        expect((await corrReserved.json()).code).toBe(
          "K.Observation.ValueInvalid"
        );
      }
    });

    it("enforces X-Sig-Token and X-Change-Reason on POST /api/v1/tickets/:ticketId/sign, persists demo signatures, and rejects duplicate signing with 409", async () => {
      vi.stubEnv("VITE_DEMO_MODE", "true");
      const pinia = createPinia();
      setActivePinia(pinia);
      const authStore = useAuthStore();
      authStore.startDemoSession();
      authStore.switchPersona("data_manager");

      const origin = window.location.origin;

      // 1. Missing X-Sig-Token -> 401
      const missingSigRes = await fetch(
        `${origin}/api/v1/tickets/tk-8801/sign`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "X-Change-Reason": "Closure sign-off without token",
          },
          body: JSON.stringify({
            signature_meaning:
              "I approve the clinical assessment and corrective medical action.",
            signature_action: "SIGN_CLOSURE",
          }),
        }
      );
      expect(missingSigRes.status).toBe(401);

      // 2. Missing X-Change-Reason -> 400
      const missingReasonRes = await fetch(
        `${origin}/api/v1/tickets/tk-8801/sign`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "X-Sig-Token": "demo_sig_tok_test_001",
          },
          body: JSON.stringify({
            signature_meaning:
              "I approve the clinical assessment and corrective medical action.",
            signature_action: "SIGN_CLOSURE",
          }),
        }
      );
      expect(missingReasonRes.status).toBe(400);

      // 3. Unknown ticket -> 404
      const unknownTicketRes = await fetch(
        `${origin}/api/v1/tickets/tk-nonexistent-999/sign`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "X-Sig-Token": "demo_sig_tok_test_001",
            "X-Change-Reason": "Sign unknown ticket",
          },
          body: JSON.stringify({
            signature_meaning:
              "I approve the clinical assessment and corrective medical action.",
            signature_action: "SIGN_CLOSURE",
          }),
        }
      );
      expect(unknownTicketRes.status).toBe(404);

      // 4. End-to-end demo TicketsView + TicketSignModal flow through MSW signature-verification -> signTicket
      const { default: TicketsView } =
        await import("../src/views/TicketsView.vue");
      const wrapper = mount(TicketsView, {
        global: {
          plugins: [pinia],
          mocks: {
            $route: {
              query: { ref: "SIM-2026-0041" },
            },
          },
        },
      });
      await vi.waitFor(() => {
        expect(wrapper.vm.isDrawerOpen).toBe(true);
      });

      const openSignBtn = wrapper.find("#btn-open-part11-sign");
      expect(openSignBtn.exists()).toBe(true);
      await openSignBtn.trigger("click");
      await flushPromises();

      await wrapper
        .find("#signature-reason")
        .setValue("Authoritative 21 CFR Part 11 demo closure verification");
      await wrapper.find("#signature-password").setValue("DemoPass!2026");
      await wrapper
        .find(".ticket-sign-modal .btn-sign-action")
        .trigger("click");
      await vi.waitFor(() => {
        expect(wrapper.find(".ticket-sign-modal").exists()).toBe(false);
      });

      expect(wrapper.find("#btn-open-part11-sign").exists()).toBe(false);
      expect(wrapper.text()).toContain("Locked under 21 CFR Part 11");
      expect(wrapper.vm.selectedTicket.signature_token).toMatch(
        /^demo_sig_tok_/
      );

      // Persisted in MSW store across subsequent GET /api/v1/tickets/:ticketId
      const persistedRes = await fetch(`${origin}/api/v1/tickets/tk-8801`, {
        headers: DEMO_HEADERS,
      });
      expect(persistedRes.status).toBe(200);
      const persistedTicket = await persistedRes.json();
      expect(persistedTicket.signature_token).toBe(
        wrapper.vm.selectedTicket.signature_token
      );
      expect(persistedTicket.signature_meaning).toBe(
        "I approve the clinical assessment and corrective medical action."
      );

      // 5. Duplicate signature rejected with HTTP 409
      const duplicateSignRes = await fetch(
        `${origin}/api/v1/tickets/tk-8801/sign`,
        {
          method: "POST",
          headers: {
            ...DEMO_HEADERS,
            "X-Sig-Token": "demo_sig_tok_duplicate_002",
            "X-Change-Reason": "Attempt duplicate closure signature",
          },
          body: JSON.stringify({
            signature_meaning:
              "I approve the clinical assessment and corrective medical action.",
            signature_action: "SIGN_CLOSURE",
          }),
        }
      );
      expect(duplicateSignRes.status).toBe(409);

      wrapper.unmount();
    });
  });
});
