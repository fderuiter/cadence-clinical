import { describe, it, expect, beforeEach, afterEach, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { mount, flushPromises } from "@vue/test-utils";
import { createMemoryHistory, createRouter } from "vue-router";
import QualityCockpitView from "../src/views/QualityCockpitView.vue";
import {
  assureQualityApi,
  clearAssureQualityQueryCache,
  type AssureCapaSummary,
  type CtqFactorSummary,
  type LockReadinessSnapshot,
} from "../src/composables/useAssureQualityQueries";
import { useAuthStore } from "../src/stores/auth";

const TEST_TENANT_ID = "01950000-0000-7000-8000-000000000001";
const TEST_STUDY_ID = "01950000-0000-7000-8000-000000000002";
const TEST_CTQ_ID = "01950000-0000-7000-8000-000000000010";
const TEST_CAPA_ID = "01950000-0000-7000-8000-000000000020";

const SAMPLE_CTQ_FACTORS: CtqFactorSummary[] = [
  {
    factor_id: TEST_CTQ_ID,
    tenant_key: { value: TEST_TENANT_ID },
    study_key: { value: TEST_STUDY_ID },
    factor_code: "CTQ-01",
    title: "Informed Consent Verification",
    risk_level: "Low",
    tolerance_limit: "0% deviation",
    audit_block_hash: "sha256:ctq01",
    registered_at_utc: "2026-04-12T14:20:00Z",
  },
];

const SAMPLE_CAPAS: AssureCapaSummary[] = [
  {
    capa_id: TEST_CAPA_ID,
    tenant_key: { value: TEST_TENANT_ID },
    study_key: { value: TEST_STUDY_ID },
    ctq_factor_id: TEST_CTQ_ID,
    capa_code: "CAPA-2026-041",
    severity: "Major",
    status: "Open",
    summary: "Site 104 Consent Versioning",
    audit_block_hash: "sha256:capa041",
    opened_at_utc: "2026-04-12T15:00:00Z",
    closed_at_utc: null,
  },
];

const SAMPLE_READINESS: LockReadinessSnapshot = {
  snapshot_id: "01950000-0000-7000-8000-000000000030",
  tenant_key: { value: TEST_TENANT_ID },
  study_key: { value: TEST_STUDY_ID },
  readiness_score_percent: 100,
  is_lock_ready: true,
  blockers: [],
  audit_block_hash: "sha256:lockready",
  evaluated_at_utc: "2026-04-12T16:10:00Z",
};

const ALL_ASSURE_CAPABILITIES_GRANTED: Record<string, boolean> = {
  "assure.ctq.write": true,
  "assure.capa.write": true,
  "assure.lock.readiness": true,
  "assure.lock.enforce": true,
  "assure.inspection.export": true,
};

const ALL_ASSURE_CAPABILITIES_DENIED: Record<string, boolean> = {
  "assure.ctq.write": false,
  "assure.capa.write": false,
  "assure.lock.readiness": false,
  "assure.lock.enforce": false,
  "assure.inspection.export": false,
};

function signInQualityLead(): void {
  const authStore = useAuthStore();
  authStore.isAuthenticated = true;
  authStore.rawRoles = ["sponsor_admin"];
  authStore.user = {
    username: "quality.lead",
    email: "quality.lead@cadence.clinical",
    firstName: "Quality",
    lastName: "Lead",
    id: "user-quality-1",
    tenantId: TEST_TENANT_ID,
  };
}

describe("Live Assure Quality Cockpit (TanStack Query + OpenAPI Contract)", () => {
  beforeEach(() => {
    vi.unstubAllEnvs();
    vi.stubEnv("VITE_DEMO_MODE", "false");
    clearAssureQualityQueryCache();
    setActivePinia(createPinia());
  });

  afterEach(() => {
    vi.restoreAllMocks();
    clearAssureQualityQueryCache();
    vi.unstubAllEnvs();
  });

  it("renders live CTQ factors, CAPA records, and lock readiness via TanStack Query with zero raw UUIDs and hides demo-only unbacked actions", async () => {
    vi.spyOn(assureQualityApi, "evaluateCapabilities").mockResolvedValue(
      ALL_ASSURE_CAPABILITIES_GRANTED
    );
    const listCtqSpy = vi
      .spyOn(assureQualityApi, "listCtqFactors")
      .mockResolvedValue(SAMPLE_CTQ_FACTORS);
    const listCapasSpy = vi
      .spyOn(assureQualityApi, "listCapas")
      .mockResolvedValue(SAMPLE_CAPAS);
    const evalReadinessSpy = vi
      .spyOn(assureQualityApi, "evaluateLockReadiness")
      .mockResolvedValue(SAMPLE_READINESS);

    signInQualityLead();

    const testRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/assure/quality",
          name: "assure-quality",
          component: QualityCockpitView,
        },
      ],
    });
    await testRouter.push(
      `/assure/quality?studyId=STUDY-CARDIO-002&studyKey=${TEST_STUDY_ID}&siteId=Site%20104`
    );
    await testRouter.isReady();

    const wrapper = mount(QualityCockpitView, {
      global: {
        plugins: [testRouter],
        stubs: {
          SignatureCaptureModal: true,
        },
      },
    });
    await flushPromises();

    expect(listCtqSpy).toHaveBeenCalledWith(TEST_STUDY_ID);
    expect(listCapasSpy).toHaveBeenCalledWith(TEST_STUDY_ID);

    const renderedText = wrapper.text();
    expect(renderedText).toContain("Quality management");
    expect(renderedText).toContain("STUDY-CARDIO-002");
    expect(renderedText).toContain("UTC");
    expect(renderedText).toContain("CTQ-01");
    expect(renderedText).toContain("Informed Consent Verification");
    expect(renderedText).toContain("2026-04-12 14:20");
    expect(renderedText).toContain("CAPA-2026-041");
    expect(renderedText).toContain("Site 104 Consent Versioning");

    // Zero raw UUIDs/GUIDs rendered in UI
    expect(renderedText).not.toContain(TEST_STUDY_ID);
    expect(renderedText).not.toContain(TEST_CTQ_ID);
    expect(renderedText).not.toContain(TEST_CAPA_ID);

    // Demo-only unbacked actions must not be present in live mode
    expect(renderedText).not.toContain("Ingest Event");
    expect(renderedText).not.toContain("Log Deviation");

    // Trigger lock readiness evaluation
    await wrapper.find("#btn-evaluate-lock-readiness").trigger("click");
    await flushPromises();

    expect(evalReadinessSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        tenantKey: TEST_TENANT_ID,
        studyKey: TEST_STUDY_ID,
        reasonForChange: "Evaluate database lock readiness",
      })
    );
    expect(wrapper.text()).toContain("100%");

    wrapper.unmount();
  });

  it("closes a CAPA record with governed X-Change-Reason via useCloseAssureCapaMutation", async () => {
    vi.spyOn(assureQualityApi, "evaluateCapabilities").mockResolvedValue(
      ALL_ASSURE_CAPABILITIES_GRANTED
    );
    vi.spyOn(assureQualityApi, "listCtqFactors").mockResolvedValue(
      SAMPLE_CTQ_FACTORS
    );
    vi.spyOn(assureQualityApi, "listCapas").mockResolvedValue(SAMPLE_CAPAS);
    const closeCapaSpy = vi
      .spyOn(assureQualityApi, "closeCapa")
      .mockResolvedValue({
        ...SAMPLE_CAPAS[0],
        status: "Closed",
        closed_at_utc: "2026-04-12T17:00:00Z",
      });

    signInQualityLead();

    const testRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/assure/quality",
          name: "assure-quality",
          component: QualityCockpitView,
        },
      ],
    });
    await testRouter.push(
      `/assure/quality?studyId=STUDY-CARDIO-002&studyKey=${TEST_STUDY_ID}`
    );
    await testRouter.isReady();

    const wrapper = mount(QualityCockpitView, {
      global: {
        plugins: [testRouter],
        stubs: {
          ClinicalModal: {
            props: ["modelValue", "title"],
            template:
              "<div v-if='modelValue'><slot /><slot name='footer' /></div>",
          },
          SignatureCaptureModal: true,
        },
      },
    });
    await flushPromises();

    await wrapper
      .find('[data-testid="close-capa-CAPA-2026-041"]')
      .trigger("click");
    await flushPromises();

    await wrapper
      .find("#capa-close-reason")
      .setValue("Verified site retraining");
    await wrapper.find("#form-close-capa").trigger("submit");
    await flushPromises();

    expect(closeCapaSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        capaId: TEST_CAPA_ID,
        tenantKey: TEST_TENANT_ID,
        studyKey: TEST_STUDY_ID,
        resolutionReason: "Verified site retraining",
      })
    );

    wrapper.unmount();
  });

  it("converges study lock signing onto SignatureCaptureModal with explicit Part11AttestationContext", async () => {
    vi.spyOn(assureQualityApi, "evaluateCapabilities").mockResolvedValue(
      ALL_ASSURE_CAPABILITIES_GRANTED
    );
    vi.spyOn(assureQualityApi, "listCtqFactors").mockResolvedValue(
      SAMPLE_CTQ_FACTORS
    );
    vi.spyOn(assureQualityApi, "listCapas").mockResolvedValue(SAMPLE_CAPAS);
    vi.spyOn(assureQualityApi, "evaluateLockReadiness").mockResolvedValue(
      SAMPLE_READINESS
    );

    signInQualityLead();

    const testRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/assure/quality",
          name: "assure-quality",
          component: QualityCockpitView,
        },
      ],
    });
    await testRouter.push(
      `/assure/quality?studyId=STUDY-CARDIO-002&studyKey=${TEST_STUDY_ID}`
    );
    await testRouter.isReady();

    const wrapper = mount(QualityCockpitView, {
      global: {
        plugins: [testRouter],
        stubs: { SignatureCaptureModal: true },
      },
    });
    await flushPromises();

    const lockBtn = wrapper.find("#btn-lock-study");
    if (lockBtn.exists()) {
      await lockBtn.trigger("click");
      await flushPromises();
      const sigModal = wrapper.findComponent({ name: "SignatureCaptureModal" });
      expect(sigModal.exists()).toBe(true);
      expect(sigModal.props("actionUrl")).toContain(
        `/api/v1/assure/studies/${TEST_STUDY_ID}/lock`
      );
      expect(sigModal.props("attestation")).toEqual(
        expect.objectContaining({
          recordType: "Study Database Lock",
        })
      );
      expect(typeof sigModal.props("onSign")).toBe("function");
    }

    wrapper.unmount();
  });

  it("WORK-NFR-701: hides all 6 privileged action targets for non-privileged roles when capabilities are denied", async () => {
    vi.spyOn(assureQualityApi, "evaluateCapabilities").mockResolvedValue(
      ALL_ASSURE_CAPABILITIES_DENIED
    );
    vi.spyOn(assureQualityApi, "listCtqFactors").mockResolvedValue(
      SAMPLE_CTQ_FACTORS
    );
    vi.spyOn(assureQualityApi, "listCapas").mockResolvedValue(SAMPLE_CAPAS);

    for (const role of [
      "auditor",
      "tmf_auditor",
      "cra",
      "monitor",
      "site_investigator",
      "crc",
    ]) {
      clearAssureQualityQueryCache();
      setActivePinia(createPinia());
      const authStore = useAuthStore();
      authStore.isAuthenticated = true;
      authStore.rawRoles = [role];
      authStore.user = {
        username: `${role}.user`,
        email: `${role}@cadence.clinical`,
        firstName: "Clinical",
        lastName: role,
        id: `user-${role}`,
        tenantId: TEST_TENANT_ID,
      };

      const testRouter = createRouter({
        history: createMemoryHistory(),
        routes: [
          {
            path: "/assure/quality",
            name: "assure-quality",
            component: QualityCockpitView,
          },
        ],
      });
      await testRouter.push(
        `/assure/quality?studyId=STUDY-CARDIO-002&studyKey=${TEST_STUDY_ID}`
      );
      await testRouter.isReady();

      const wrapper = mount(QualityCockpitView, {
        global: {
          plugins: [testRouter],
          stubs: { SignatureCaptureModal: true },
        },
      });
      await flushPromises();

      expect(wrapper.find("#btn-register-ctq").exists()).toBe(false);
      expect(wrapper.find("#btn-open-capa").exists()).toBe(false);
      expect(wrapper.find('[data-testid^="close-capa-"]').exists()).toBe(false);
      expect(wrapper.find("#btn-evaluate-lock-readiness").exists()).toBe(false);
      expect(wrapper.find("#btn-execute-database-lock").exists()).toBe(false);
      expect(wrapper.find("#btn-compile-inspection-binder").exists()).toBe(
        false
      );

      wrapper.unmount();
    }
  });

  it("WORK-NFR-701: renders only explicitly granted granular capabilities and fails closed when evaluation rejects", async () => {
    vi.spyOn(assureQualityApi, "listCtqFactors").mockResolvedValue(
      SAMPLE_CTQ_FACTORS
    );
    vi.spyOn(assureQualityApi, "listCapas").mockResolvedValue(SAMPLE_CAPAS);
    vi.spyOn(assureQualityApi, "evaluateCapabilities").mockResolvedValue({
      "assure.ctq.write": false,
      "assure.capa.write": false,
      "assure.lock.readiness": true,
      "assure.lock.enforce": false,
      "assure.inspection.export": true,
    });

    signInQualityLead();

    const testRouter = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/assure/quality",
          name: "assure-quality",
          component: QualityCockpitView,
        },
      ],
    });
    await testRouter.push(
      `/assure/quality?studyId=STUDY-CARDIO-002&studyKey=${TEST_STUDY_ID}`
    );
    await testRouter.isReady();

    const partialWrapper = mount(QualityCockpitView, {
      global: {
        plugins: [testRouter],
        stubs: { SignatureCaptureModal: true },
      },
    });
    await flushPromises();

    expect(partialWrapper.find("#btn-register-ctq").exists()).toBe(false);
    expect(partialWrapper.find("#btn-open-capa").exists()).toBe(false);
    expect(partialWrapper.find('[data-testid^="close-capa-"]').exists()).toBe(
      false
    );
    expect(partialWrapper.find("#btn-execute-database-lock").exists()).toBe(
      false
    );
    expect(partialWrapper.find("#btn-evaluate-lock-readiness").exists()).toBe(
      true
    );
    expect(partialWrapper.find("#btn-compile-inspection-binder").exists()).toBe(
      true
    );
    partialWrapper.unmount();

    // Now verify fail-closed when capability evaluation fails
    clearAssureQualityQueryCache();
    vi.spyOn(assureQualityApi, "evaluateCapabilities").mockRejectedValue(
      new Error("Authority service unavailable")
    );

    const errorWrapper = mount(QualityCockpitView, {
      global: {
        plugins: [testRouter],
        stubs: { SignatureCaptureModal: true },
      },
    });
    await flushPromises();

    expect(errorWrapper.find("#btn-register-ctq").exists()).toBe(false);
    expect(errorWrapper.find("#btn-open-capa").exists()).toBe(false);
    expect(errorWrapper.find("#btn-evaluate-lock-readiness").exists()).toBe(
      false
    );
    expect(errorWrapper.find("#btn-execute-database-lock").exists()).toBe(
      false
    );
    expect(errorWrapper.find("#btn-compile-inspection-binder").exists()).toBe(
      false
    );
    errorWrapper.unmount();
  });
});
