import { flushPromises, mount } from "@vue/test-utils";
import { setupServer } from "msw/node";
import { createPinia, setActivePinia } from "pinia";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { nextTick } from "vue";
import { ctmsApi, type SiteGreenlightGate } from "../../src/api/ctmsApi";
import * as signatureVerification from "../../src/api/signatureVerification";
import CtmsGreenlightSection from "../../src/components/clinical/CtmsGreenlightSection.vue";
import { createWebDemoStore } from "../../src/mocks/demoStore.js";
import { createCtmsAndFinancialsHandlers } from "../../src/mocks/handlers/ctmsAndFinancialsHandlers.js";
import { useAuthStore } from "../../src/stores/auth";
import { signInAs } from "../helpers/signIn.js";

function makeGate(
  siteId: string,
  overrides: Partial<SiteGreenlightGate> = {}
): SiteGreenlightGate {
  return {
    id: `gate-${siteId}`,
    study_id: "CAD-101",
    site_id: siteId,
    site_name: `Clinical Center ${siteId}`,
    country_code: "US",
    overall_status: "READY",
    readiness_percentage: 100,
    is_compliant: true,
    facet_regulatory_irb: true,
    facet_cta_budget: true,
    facet_eisf_baseline: true,
    facet_doa_log: true,
    facet_staff_training: true,
    facet_ip_release: true,
    is_overridden: false,
    unfulfilled_reasons: [],
    greenlight_token: null,
    greenlight_certified_by: null,
    greenlight_certified_at: null,
    ...overrides,
  };
}

describe("CtmsGreenlightSection inline Part 11 step-up and certified-state gating", () => {
  let pinia: ReturnType<typeof createPinia>;

  beforeEach(() => {
    pinia = createPinia();
    setActivePinia(pinia);
    signInAs(useAuthStore(), ["Data Manager"], { username: "sponsor_dm_01" });
    vi.spyOn(signatureVerification, "requestStepUpSignature").mockResolvedValue(
      {
        sig_token: "sig-tok-greenlight-01",
      }
    );
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("renders inline SIGNATURE_PASSWORD_INPUT_ATTRS, scrubs password on submit, and forwards sigToken for single-site certification", async () => {
    let certified = false;
    vi.spyOn(ctmsApi, "evaluateSiteGreenlight").mockImplementation(async () =>
      makeGate(
        "SITE-101",
        certified
          ? {
              overall_status: "APPROVED",
              greenlight_certified_by: "sponsor_dm_01",
              greenlight_certified_at: "2026-11-25T10:00:00Z",
            }
          : {}
      )
    );
    vi.spyOn(ctmsApi, "getCountryGreenlightMatrix").mockImplementation(
      async () => [
        makeGate(
          "SITE-101",
          certified
            ? {
                overall_status: "APPROVED",
                greenlight_certified_by: "sponsor_dm_01",
                greenlight_certified_at: "2026-11-25T10:00:00Z",
              }
            : {}
        ),
      ]
    );
    vi.spyOn(ctmsApi, "certifySiteGreenlight").mockImplementation(async () => {
      certified = true;
      return makeGate("SITE-101", {
        overall_status: "APPROVED",
        greenlight_certified_by: "sponsor_dm_01",
        greenlight_certified_at: "2026-11-25T10:00:00Z",
      });
    });

    const wrapper = mount(CtmsGreenlightSection, {
      global: { plugins: [pinia] },
      props: { studyCode: "CAD-101", siteId: "SITE-101" },
    });
    await flushPromises();
    await nextTick();

    const credInput = wrapper.find("#greenlight-certify-credential");
    expect(credInput.exists()).toBe(true);
    expect(credInput.attributes("type")).toBe("password");
    expect(credInput.attributes("autocomplete")).toBe("current-password");
    expect(credInput.attributes("spellcheck")).toBe("false");
    expect(wrapper.find(".certify-signer-meta").text()).toContain(
      "Signer: sponsor_dm_01"
    );

    await wrapper
      .find("#greenlight-certify-reason")
      .setValue("All six startup facets verified for SITE-101");
    await credInput.setValue("SponsorPass123!"); // pragma: allowlist secret

    await wrapper.find("#btn-certify-site-greenlight").trigger("click");
    await flushPromises();
    await nextTick();

    expect(signatureVerification.requestStepUpSignature).toHaveBeenCalledWith(
      expect.objectContaining({
        action: "/api/v1/ctms/startup/sites/SITE-101/greenlight/certify",
        semanticAction: "ctms.greenlight.certify",
        password: "SponsorPass123!", // pragma: allowlist secret
      })
    );
    expect(ctmsApi.certifySiteGreenlight).toHaveBeenCalledWith(
      "SITE-101",
      "CAD-101",
      "All six startup facets verified for SITE-101",
      "US",
      "sig-tok-greenlight-01"
    );
    // Once overall_status transitions to APPROVED, the attestation form is hidden
    expect(wrapper.find("#greenlight-certify-credential").exists()).toBe(false);
    expect(wrapper.find("#btn-certify-site-greenlight").exists()).toBe(false);
  });

  it("scrubs batch credential on cancel and forwards sigToken for batch certification", async () => {
    vi.spyOn(ctmsApi, "evaluateSiteGreenlight").mockResolvedValue(
      makeGate("SITE-101")
    );
    vi.spyOn(ctmsApi, "getCountryGreenlightMatrix").mockResolvedValue([
      makeGate("SITE-101"),
      makeGate("SITE-102", { overall_status: "APPROVED" }),
      makeGate("SITE-103", { overall_status: "CERTIFIED" }),
    ]);
    vi.spyOn(ctmsApi, "batchCertifyCountrySites").mockResolvedValue({
      success: true,
      study_id: "CAD-101",
      country_code: "US",
      certified_count: 1,
      message: "Batch certification completed.",
      certified_sites: [],
    });

    const wrapper = mount(CtmsGreenlightSection, {
      global: { plugins: [pinia] },
      props: { studyCode: "CAD-101", siteId: "SITE-101" },
    });
    await flushPromises();
    await nextTick();

    const checkboxes = wrapper.findAll('tbody input[type="checkbox"]');
    expect(checkboxes).toHaveLength(3);
    expect((checkboxes[0].element as HTMLInputElement).disabled).toBe(false);
    expect((checkboxes[1].element as HTMLInputElement).disabled).toBe(true);
    expect((checkboxes[2].element as HTMLInputElement).disabled).toBe(true);

    await checkboxes[0].setValue(true);
    await nextTick();

    const batchCred = wrapper.find("#batch-certify-credential");
    expect(batchCred.attributes("type")).toBe("password");
    await batchCred.setValue("TemporarySecret1!"); // pragma: allowlist secret
    await wrapper.find("#btn-cancel-batch-certify").trigger("click");
    await nextTick();
    expect(wrapper.find("#batch-certify-credential").exists()).toBe(false);

    // Re-select SITE-101: credential must have been cleared on cancel
    await checkboxes[0].setValue(true);
    await nextTick();
    expect(
      (wrapper.find("#batch-certify-credential").element as HTMLInputElement)
        .value
    ).toBe("");

    await wrapper
      .find("#batch-certify-reason")
      .setValue("Country batch startup certification");
    await wrapper.find("#batch-certify-credential").setValue("BatchPass123!"); // pragma: allowlist secret
    await wrapper.find("#btn-batch-certify-greenlight").trigger("click");
    await flushPromises();

    expect(signatureVerification.requestStepUpSignature).toHaveBeenCalledWith(
      expect.objectContaining({
        action: "/api/v1/ctms/startup/matrix/batch-certify",
        semanticAction: "ctms.greenlight.batch_certify",
        password: "BatchPass123!", // pragma: allowlist secret
      })
    );
    expect(ctmsApi.batchCertifyCountrySites).toHaveBeenCalledWith(
      {
        study_id: "CAD-101",
        country_code: "US",
        site_ids: ["SITE-101"],
        meaning: "Country batch startup certification",
      },
      "Country batch startup certification",
      "sig-tok-greenlight-01"
    );
  });

  it("hides certification forms and read-only role notice when overall_status is APPROVED or CERTIFIED", async () => {
    signInAs(useAuthStore(), ["CRA"], { username: "cra_viewer" });
    vi.spyOn(ctmsApi, "evaluateSiteGreenlight").mockResolvedValue(
      makeGate("SITE-101", {
        overall_status: "APPROVED",
        greenlight_certified_by: "sponsor_dm_01",
        greenlight_certified_at: "2026-11-25T10:00:00Z",
      })
    );
    vi.spyOn(ctmsApi, "getCountryGreenlightMatrix").mockResolvedValue([
      makeGate("SITE-101", { overall_status: "CERTIFIED" }),
    ]);

    const wrapper = mount(CtmsGreenlightSection, {
      global: { plugins: [pinia] },
      props: { studyCode: "CAD-101", siteId: "SITE-101" },
    });
    await flushPromises();
    await nextTick();

    expect(wrapper.find("#btn-certify-site-greenlight").exists()).toBe(false);
    expect(wrapper.find("#greenlight-readonly-note").exists()).toBe(false);
  });
});

describe("MSW ctmsAndFinancialsHandlers 21 CFR Part 11 X-Sig-Token parity", () => {
  let server: ReturnType<typeof setupServer>;

  beforeEach(() => {
    const store = createWebDemoStore();
    server = setupServer(...createCtmsAndFinancialsHandlers(store));
    server.listen();
  });

  afterEach(() => {
    server.close();
  });

  const signedRequests = [
    {
      label: "POST /api/v1/ctms/startup/matrix/batch-certify",
      url: "http://localhost/api/v1/ctms/startup/matrix/batch-certify",
      method: "POST",
      body: {
        study_id: "DEMO-01",
        country_code: "US",
        site_ids: ["SITE-101"],
      },
    },
    {
      label: "POST /api/v1/ctms/startup/sites/SITE-101/greenlight/certify",
      url: "http://localhost/api/v1/ctms/startup/sites/SITE-101/greenlight/certify?study_id=DEMO-01&country_code=US",
      method: "POST",
      body: {},
    },
    {
      label: "POST /api/v1/ctms/monitoring-visits/mv-101/sign-off",
      url: "http://localhost/api/v1/ctms/monitoring-visits/mv-101/sign-off",
      method: "POST",
      body: { reason_for_change: "Supervisory review complete" },
    },
    {
      label: "POST /api/v1/ctms/letters/compile (finalize: true)",
      url: "http://localhost/api/v1/ctms/letters/compile?templateName=follow_up_letter",
      method: "POST",
      body: {
        studyId: "DEMO-01",
        siteId: "SITE-101",
        visitId: "mv-101",
        finalize: true,
      },
    },
    {
      label: "GET /api/v1/ctms/doa/sites/SITE-101/export-pdf",
      url: "http://localhost/api/v1/ctms/doa/sites/SITE-101/export-pdf",
      method: "GET",
      body: null,
    },
    {
      label: "POST /api/v1/ctms/doa/sign-off",
      url: "http://localhost/api/v1/ctms/doa/sign-off",
      method: "POST",
      body: { site_id: "SITE-101", record_id: "doa-1" },
    },
  ] as const;

  it.each(signedRequests)(
    "enforces HTTP 401 REAUTHENTICATION_REQUIRED without X-Sig-Token and succeeds with X-Sig-Token on $label",
    async ({ url, method, body }) => {
      const unsignedRes = await fetch(url, {
        method,
        headers: body ? { "Content-Type": "application/json" } : {},
        body: body ? JSON.stringify(body) : undefined,
      });
      expect(unsignedRes.status).toBe(401);
      const unsignedPayload = await unsignedRes.json();
      expect(unsignedPayload.error).toBe("REAUTHENTICATION_REQUIRED");

      const signedHeaders: Record<string, string> = {
        "X-Sig-Token": "msw-sig-tok-valid",
      };
      if (body) {
        signedHeaders["Content-Type"] = "application/json";
      }
      const signedRes = await fetch(url, {
        method,
        headers: signedHeaders,
        body: body ? JSON.stringify(body) : undefined,
      });
      expect(signedRes.status).toBe(200);
    }
  );

  it("allows unfinalized draft POST /api/v1/ctms/letters/compile (finalize: false) without X-Sig-Token", async () => {
    const res = await fetch(
      "http://localhost/api/v1/ctms/letters/compile?templateName=follow_up_letter",
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          studyId: "DEMO-01",
          siteId: "SITE-101",
          visitId: "mv-101",
          finalize: false,
        }),
      }
    );
    expect(res.status).toBe(200);
    const payload = await res.json();
    expect(payload.isSigned).toBe(false);
    expect(payload.status).toBe("COMPILED");
  });
});
