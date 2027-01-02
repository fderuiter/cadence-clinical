import { describe, it, expect, beforeEach, afterEach, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { mount, flushPromises } from "@vue/test-utils";
import { createMemoryHistory, createRouter } from "vue-router";
import QualityCockpitView from "../src/views/QualityCockpitView.vue";
import {
  assureQualityApi,
  clearAssureQualityQueryCache,
} from "../src/composables/useAssureQualityQueries";
import { assureKriApi } from "../src/composables/assureKriApi";
import { assureDispositionApi } from "../src/composables/assureDispositionApi";
import { useAuthStore } from "../src/stores/auth";

const TENANT_ID = "01950000-0000-7000-8000-000000000001";
const STUDY_ID = "01950000-0000-7000-8000-000000000002";
const CTQ_ID = "01950000-0000-7000-8000-000000000010";
const CAPA_ID = "01950000-0000-7000-8000-000000000020";
const POLICY_ID = "01950000-0000-7000-8000-000000000030";
const EVAL_ID = "01950000-0000-7000-8000-000000000040";
const DISP_ID = "01950000-0000-7000-8000-000000000050";

const FULL_CAPABILITIES: Record<string, boolean> = {
  "assure.ctq.write": true,
  "assure.capa.write": true,
  "assure.lock.readiness": true,
  "assure.lock.enforce": true,
  "assure.inspection.export": true,
  "assure.kri.read": true,
  "assure.kri.write": true,
  "assure.kri.evaluate": true,
  "assure.kri.review": true,
  "assure.disposition.read": true,
  "assure.disposition.write": true,
};

function setupAuth(): void {
  const authStore = useAuthStore();
  authStore.isAuthenticated = true;
  authStore.rawRoles = ["sponsor_admin"];
  authStore.user = {
    username: "qa.lead",
    email: "qa.lead@cadence.clinical",
    firstName: "Elena",
    lastName: "Vance",
    id: "user-qa-1",
    tenantId: TENANT_ID,
  };
}

async function mountQualityView() {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      {
        path: "/assure/quality",
        name: "assure-quality",
        component: QualityCockpitView,
      },
    ],
  });
  await router.push(
    `/assure/quality?studyId=ONC-2026-041&studyKey=${STUDY_ID}`
  );
  await router.isReady();

  return mount(QualityCockpitView, {
    global: {
      plugins: [router],
      stubs: {
        SignatureCaptureModal: true,
        ClinicalModal: {
          props: ["modelValue", "title"],
          template:
            "<div v-if='modelValue' class='stub-modal'><slot /><slot name='footer' /></div>",
        },
        ClinicalDrawer: {
          props: ["modelValue", "title"],
          template:
            "<aside v-if='modelValue' class='stub-drawer'><h2>{{ title }}</h2><slot /></aside>",
        },
      },
    },
  });
}

describe("Assure Quality Tabbed KRI Monitoring & Release Disposition UI", () => {
  beforeEach(() => {
    vi.unstubAllEnvs();
    vi.stubEnv("VITE_DEMO_MODE", "false");
    clearAssureQualityQueryCache();
    setActivePinia(createPinia());
    setupAuth();

    vi.spyOn(assureQualityApi, "evaluateCapabilities").mockResolvedValue(
      FULL_CAPABILITIES
    );
    vi.spyOn(assureQualityApi, "listCtqFactors").mockResolvedValue([]);
    vi.spyOn(assureQualityApi, "listCapas").mockResolvedValue([
      {
        capa_id: CAPA_ID,
        tenant_key: { value: TENANT_ID },
        study_key: { value: STUDY_ID },
        ctq_factor_id: CTQ_ID,
        capa_code: "CAPA-2026-041",
        severity: "Major",
        status: "Open",
        summary: "Site 104 Protocol Deviation Retraining",
        audit_block_hash: "sha256:capa",
        opened_at_utc: "2026-12-09T14:00:00Z",
        closed_at_utc: null,
      },
    ]);
    vi.spyOn(assureKriApi, "listPolicies").mockResolvedValue([
      {
        policy_id: POLICY_ID,
        tenant_key: { value: TENANT_ID },
        study_key: { value: STUDY_ID },
        policy_code: "KRI-PD-01",
        title: "Protocol Deviation Rate",
        measure_type: "Proportion",
        denominator_unit: "Participants",
        grouping_level: "Site",
        comparison_method: "ZScore",
        warning_threshold: 0.05,
        severe_threshold: 0.075,
        minimum_accrual_support: 5,
        weight: 1,
        audit_block_hash: "sha256:pol",
        created_at_utc: "2026-12-01T10:00:00Z",
      },
    ]);
    vi.spyOn(assureKriApi, "listMeasureMappings").mockResolvedValue([]);
    vi.spyOn(assureKriApi, "listSignalEvaluations").mockResolvedValue([
      {
        evaluation_id: EVAL_ID,
        tenant_key: { value: TENANT_ID },
        study_key: { value: STUDY_ID },
        policy_id: POLICY_ID,
        snapshot_label: "Q4-2026",
        study_mean_rate: 0.042,
        composite_risk_score: 1.84,
        warning_group_count: 1,
        severe_group_count: 1,
        insufficient_accrual_group_count: 0,
        delta_from_prior_composite_score: 0.22,
        group_results: [
          {
            group_code: "Site 104 Boston",
            eligible_participant_count: 25,
            numerator: 2.1,
            denominator: 25,
            rate: 0.084,
            comparison_score: 2.4,
            risk_classification: "Severe",
            meets_minimum_accrual: true,
            weighted_contribution: 1.84,
            evidence_cohort_participants: [],
          },
        ],
        audit_block_hash: "sha256:eval",
        evaluated_at_utc: "2026-12-09T14:10:00Z",
      },
    ]);
    vi.spyOn(assureKriApi, "listSignalReviews").mockResolvedValue([]);
    vi.spyOn(assureDispositionApi, "listDispositions").mockResolvedValue([]);
  });

  afterEach(() => {
    vi.restoreAllMocks();
    clearAssureQualityQueryCache();
    vi.unstubAllEnvs();
  });

  it("opens KRI Monitoring tab, opens Signal Review drawer, and records CAPA-linked review", async () => {
    const reviewSpy = vi
      .spyOn(assureKriApi, "recordSignalReview")
      .mockResolvedValue({
        review_id: "01950000-0000-7000-8000-000000000060",
        tenant_key: { value: TENANT_ID },
        study_key: { value: STUDY_ID },
        evaluation_id: EVAL_ID,
        group_code: "Site 104 Boston",
        decision: "Escalate to CAPA",
        rationale: "Site exceeded 7.50% severe threshold.",
        linked_capa_id: CAPA_ID,
        reviewed_by: "Elena Vance",
        audit_block_hash: "sha256:rev",
        reviewed_at_utc: "2026-12-09T15:00:00Z",
      });

    const wrapper = await mountQualityView();
    await flushPromises();

    await wrapper.find('[data-testid="tab-assure-kri"]').trigger("click");
    await vi.dynamicImportSettled();
    await flushPromises();

    expect(wrapper.text()).toContain("KRI-PD-01 Protocol Deviation Rate");
    expect(wrapper.text()).toContain("4.20%");
    expect(wrapper.text()).toContain("1 Severe, 1 Warning");

    const row = wrapper.find("tbody tr");
    await row.trigger("click");
    await vi.dynamicImportSettled();
    await flushPromises();

    expect(wrapper.text()).toContain("Signal Review — KRI-PD-01 (Q4-2026)");
    expect(wrapper.text()).toContain("Site 104 Boston");
    expect(wrapper.text()).toContain("8.40%");

    await wrapper
      .find("#kri-review-rationale")
      .setValue("Site exceeded 7.50% severe threshold.");
    await wrapper
      .find("#kri-review-reason")
      .setValue("Q4-2026 scheduled KRI signal review");
    await wrapper.find("#form-record-kri-review").trigger("submit");
    await flushPromises();

    expect(reviewSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        evaluationId: EVAL_ID,
        groupCode: "Site 104 Boston",
        decision: "Escalate to CAPA",
        linkedCapaId: CAPA_ID,
        reasonForChange: "Q4-2026 scheduled KRI signal review",
      })
    );

    wrapper.unmount();
  });

  it("opens Release Disposition tab, triggers ATTEST_RELEASE_DISPOSITION SignatureCaptureModal, and refreshes governance rail", async () => {
    const signedSummary = {
      disposition_id: DISP_ID,
      tenant_key: { value: TENANT_ID },
      study_key: { value: STUDY_ID },
      use_revision: "REL-2026-Q4.1",
      risk_level: "Medium",
      disposition_status: "Approved",
      release_approved: true,
      open_blocking_capa_count: 1,
      unresolved_severe_kri_count: 1,
      control_evidence_summary: "SDV verified",
      residual_risk_rationale: "Acceptable residual risk",
      hold_or_pending_basis: null,
      approver_display_name: "Elena Vance",
      signature_receipt_id: "sig-rec-1",
      audit_block_hash: "sha256:disp",
      decided_at_utc: "2026-12-09T16:00:00Z",
    };

    const listDispSpy = vi
      .spyOn(assureDispositionApi, "listDispositions")
      .mockResolvedValueOnce([])
      .mockResolvedValue([signedSummary]);
    const recordDispSpy = vi
      .spyOn(assureDispositionApi, "recordDisposition")
      .mockResolvedValue(signedSummary);

    const wrapper = await mountQualityView();
    await flushPromises();

    await wrapper
      .find('[data-testid="tab-assure-disposition"]')
      .trigger("click");
    await vi.dynamicImportSettled();
    await flushPromises();

    await wrapper.find("#btn-record-release-disposition").trigger("click");
    await flushPromises();

    await wrapper.find("#disp-use-revision").setValue("REL-2026-Q4.1");
    await wrapper.find("#disp-rationale").setValue("Acceptable residual risk");
    await wrapper.find("#disp-reason").setValue("Sponsor QA release sign-off");
    await wrapper.find("#form-release-disposition").trigger("submit");
    await flushPromises();

    const sigModal = wrapper.findComponent({ name: "SignatureCaptureModal" });
    expect(sigModal.exists()).toBe(true);
    expect(sigModal.props("actionUrl")).toBe(
      "/api/v1/assure/release-dispositions"
    );
    expect(sigModal.props("semanticAction")).toBe("ATTEST_RELEASE_DISPOSITION");
    expect(sigModal.props("attestation")).toEqual(
      expect.objectContaining({
        recordType: "Release Disposition",
      })
    );

    const onSign = sigModal.props("onSign") as (
      sigToken: string,
      meaningCode: string,
      metadata: { signingReason?: string }
    ) => Promise<unknown>;
    await onSign("server-sig-tok-789", "APPROVAL", {
      signingReason: "Sponsor QA release sign-off",
    });
    await flushPromises();

    expect(recordDispSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        useRevision: "REL-2026-Q4.1",
        sigToken: "server-sig-tok-789",
        reasonForChange: "Sponsor QA release sign-off",
      })
    );
    expect(listDispSpy).toHaveBeenCalledTimes(2);
    expect(wrapper.text()).toContain("REL-2026-Q4.1");
    expect(wrapper.text()).toContain("Elena Vance");

    wrapper.unmount();
  });
});
