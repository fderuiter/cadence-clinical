import { describe, it, expect, beforeEach, afterEach, vi } from "vitest";
import { mount, flushPromises } from "@vue/test-utils";
import AssureKriPolicyModal from "../src/components/quality/AssureKriPolicyModal.vue";
import AssureKriMappingModal from "../src/components/quality/AssureKriMappingModal.vue";
import AssureKriEvaluateModal from "../src/components/quality/AssureKriEvaluateModal.vue";
import AssureKriSignalReviewDrawer from "../src/components/quality/AssureKriSignalReviewDrawer.vue";
import AssureReleaseDispositionPanel from "../src/components/quality/AssureReleaseDispositionPanel.vue";
import { clearAssureQualityQueryCache } from "../src/composables/useAssureQualityQueries";
import { assureKriApi } from "../src/composables/assureKriApi";
import { assureDispositionApi } from "../src/composables/assureDispositionApi";

const TENANT_ID = "01950000-0000-7000-8000-000000000001";
const STUDY_ID = "01950000-0000-7000-8000-000000000002";
const POLICY_ID = "01950000-0000-7000-8000-000000000030";
const EVAL_ID = "01950000-0000-7000-8000-000000000040";

const MODAL_STUBS = {
  ClinicalModal: {
    props: ["modelValue", "title"],
    template: "<div v-if='modelValue'><slot /><slot name='footer' /></div>",
  },
  ClinicalDrawer: {
    props: ["modelValue", "title"],
    template: "<aside v-if='modelValue'><slot /></aside>",
  },
  SignatureCaptureModal: true,
};

const SAMPLE_POLICY = {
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
};

const SAMPLE_EVAL = {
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
      numerator: 2,
      denominator: 25,
      rate: 0.08,
      comparison_score: 2.4,
      risk_classification: "Severe",
      meets_minimum_accrual: true,
      weighted_contribution: 1.84,
      evidence_cohort_participants: [],
    },
  ],
  audit_block_hash: "sha256:eval",
  evaluated_at_utc: "2026-12-09T14:10:00Z",
};

describe("Assure KRI & Release Disposition Idempotency-Key Stability", () => {
  beforeEach(() => {
    clearAssureQualityQueryCache();
    vi.spyOn(assureKriApi, "listSignalReviews").mockResolvedValue([]);
    vi.spyOn(assureKriApi, "listSignalEvaluations").mockResolvedValue([]);
    vi.spyOn(assureDispositionApi, "listDispositions").mockResolvedValue([]);
  });

  afterEach(() => {
    vi.restoreAllMocks();
    clearAssureQualityQueryCache();
  });

  it("reuses the same idempotencyKey across retry submits of an open KRI Evaluate modal and rotates on reopen", async () => {
    const wrapper = mount(AssureKriEvaluateModal, {
      props: { modelValue: true, policies: [SAMPLE_POLICY], submitting: false },
      global: { stubs: MODAL_STUBS },
    });

    await wrapper.find("#kri-eval-snapshot").setValue("Q4-2026");
    await wrapper.find("#kri-eval-reason").setValue("Initial run");
    await wrapper.find("#form-evaluate-kri-signals").trigger("submit");
    await wrapper.find("#form-evaluate-kri-signals").trigger("submit");

    const emitted = wrapper.emitted("submit") as Array<
      [{ idempotencyKey: string }]
    >;
    expect(emitted).toHaveLength(2);
    expect(emitted[0][0].idempotencyKey).toMatch(/^assure-kri-evaluate-/);
    expect(emitted[1][0].idempotencyKey).toBe(emitted[0][0].idempotencyKey);

    await wrapper.setProps({ modelValue: false });
    await wrapper.setProps({ modelValue: true });
    await wrapper.find("#kri-eval-snapshot").setValue("Q1-2027");
    await wrapper.find("#kri-eval-reason").setValue("New evaluation");
    await wrapper.find("#form-evaluate-kri-signals").trigger("submit");

    expect(emitted).toHaveLength(3);
    expect(emitted[2][0].idempotencyKey).not.toBe(emitted[0][0].idempotencyKey);
    wrapper.unmount();
  });

  it("reuses the same idempotencyKey across retries in Policy and Mapping modals and rotates on new open", async () => {
    const policyModal = mount(AssureKriPolicyModal, {
      props: { modelValue: true, submitting: false },
      global: { stubs: MODAL_STUBS },
    });
    await policyModal.find("#kri-policy-code").setValue("KRI-01");
    await policyModal.find("#kri-policy-title").setValue("Deviation Rate");
    await policyModal.find("#kri-policy-reason").setValue("Register policy");
    await policyModal.find("#form-create-kri-policy").trigger("submit");
    await policyModal.find("#form-create-kri-policy").trigger("submit");

    const policyEvents = policyModal.emitted("submit") as Array<
      [{ idempotencyKey: string }]
    >;
    expect(policyEvents[0][0].idempotencyKey).toBe(
      policyEvents[1][0].idempotencyKey
    );
    await policyModal.setProps({ modelValue: false });
    await policyModal.setProps({ modelValue: true });
    await policyModal.find("#form-create-kri-policy").trigger("submit");
    expect(policyEvents[2][0].idempotencyKey).not.toBe(
      policyEvents[0][0].idempotencyKey
    );
    policyModal.unmount();

    const mappingModal = mount(AssureKriMappingModal, {
      props: { modelValue: true, policies: [SAMPLE_POLICY], submitting: false },
      global: { stubs: MODAL_STUBS },
    });
    await mappingModal.find("#kri-mapping-code").setValue("MAP-01");
    await mappingModal.find("#kri-mapping-reason").setValue("Register mapping");
    await mappingModal.find("#form-create-kri-mapping").trigger("submit");
    await mappingModal.find("#form-create-kri-mapping").trigger("submit");

    const mapEvents = mappingModal.emitted("submit") as Array<
      [{ idempotencyKey: string }]
    >;
    expect(mapEvents[0][0].idempotencyKey).toBe(mapEvents[1][0].idempotencyKey);
    await mappingModal.setProps({ modelValue: false });
    await mappingModal.setProps({ modelValue: true });
    await mappingModal.find("#form-create-kri-mapping").trigger("submit");
    expect(mapEvents[2][0].idempotencyKey).not.toBe(
      mapEvents[0][0].idempotencyKey
    );
    mappingModal.unmount();
  });

  it("reuses idempotencyKey on failed KRI signal review retry and generates a new key after success", async () => {
    const reviewSpy = vi
      .spyOn(assureKriApi, "recordSignalReview")
      .mockRejectedValueOnce(new Error("Gateway timeout"))
      .mockResolvedValue({
        review_id: "01950000-0000-7000-8000-000000000060",
        tenant_key: { value: TENANT_ID },
        study_key: { value: STUDY_ID },
        evaluation_id: EVAL_ID,
        group_code: "Site 104 Boston",
        decision: "Escalate to CAPA",
        rationale: "Site exceeded threshold",
        linked_capa_id: null,
        reviewed_by: "Elena Vance",
        audit_block_hash: "sha256:rev",
        reviewed_at_utc: "2026-12-09T15:00:00Z",
      });

    const wrapper = mount(AssureKriSignalReviewDrawer, {
      props: {
        modelValue: true,
        evaluation: SAMPLE_EVAL,
        policyCode: "KRI-PD-01",
        studyKey: STUDY_ID,
        tenantKey: TENANT_ID,
        openCapas: [],
        canReviewKri: true,
      },
      global: { stubs: MODAL_STUBS },
    });
    await flushPromises();

    await wrapper.find("#kri-review-rationale").setValue("Site exceeded limit");
    await wrapper.find("#kri-review-reason").setValue("Scheduled review");
    await wrapper.find("#form-record-kri-review").trigger("submit");
    await flushPromises();

    // Retry after transient failure must reuse the same key
    await wrapper.find("#form-record-kri-review").trigger("submit");
    await flushPromises();

    expect(reviewSpy).toHaveBeenCalledTimes(2);
    const firstKey = reviewSpy.mock.calls[0][0].idempotencyKey;
    const retryKey = reviewSpy.mock.calls[1][0].idempotencyKey;
    expect(firstKey).toMatch(/^assure-kri-review-/);
    expect(retryKey).toBe(firstKey);

    // Next distinct submission after success must use a new key
    await wrapper.find("#kri-review-rationale").setValue("Follow-up review");
    await wrapper.find("#kri-review-reason").setValue("Second review");
    await wrapper.find("#form-record-kri-review").trigger("submit");
    await flushPromises();

    expect(reviewSpy).toHaveBeenCalledTimes(3);
    expect(reviewSpy.mock.calls[2][0].idempotencyKey).not.toBe(firstKey);
    wrapper.unmount();
  });

  it("reuses idempotencyKey across failed Release Disposition retry and rotates on a new modal", async () => {
    const recordSpy = vi
      .spyOn(assureDispositionApi, "recordDisposition")
      .mockRejectedValueOnce(new Error("Gateway timeout"))
      .mockResolvedValue({
        disposition_id: "01950000-0000-7000-8000-000000000050",
        tenant_key: { value: TENANT_ID },
        study_key: { value: STUDY_ID },
        use_revision: "REL-2026-Q4.1",
        risk_level: "Medium",
        disposition_status: "Approved",
        release_approved: true,
        open_blocking_capa_count: 0,
        unresolved_severe_kri_count: 0,
        control_evidence_summary: null,
        residual_risk_rationale: "Accepted",
        hold_or_pending_basis: null,
        approver_display_name: "Elena Vance",
        signature_receipt_id: "sig-1",
        audit_block_hash: "sha256:disp",
        decided_at_utc: "2026-12-09T16:00:00Z",
      });

    const wrapper = mount(AssureReleaseDispositionPanel, {
      props: {
        studyKey: STUDY_ID,
        tenantKey: TENANT_ID,
        timezoneLabel: "UTC",
        capas: [],
        canReadDisposition: true,
        canWriteDisposition: true,
        canReadKri: true,
        buildDispositionAttestation: () => ({
          recordTitle: "Release Disposition",
          recordType: "Release Disposition",
          recordVersion: "REL-2026-Q4.1",
          recordScope: "ONC-2026-041",
          verifiedRole: "Sponsor Admin",
          meaningOptions: [{ code: "APPROVAL", label: "Approve" }],
          authenticatedSigner: {
            fullName: "Elena Vance",
            username: "qa.lead",
          },
        }),
      },
      global: { stubs: MODAL_STUBS },
    });
    await flushPromises();

    const submitDraft = async (rev: string) => {
      await wrapper.find("#btn-record-release-disposition").trigger("click");
      await flushPromises();
      await wrapper.find("#disp-use-revision").setValue(rev);
      await wrapper.find("#disp-rationale").setValue("Accepted");
      await wrapper.find("#disp-reason").setValue("QA sign-off");
      await wrapper.find("#form-release-disposition").trigger("submit");
      await flushPromises();
      return wrapper
        .findComponent({ name: "SignatureCaptureModal" })
        .props("onSign") as (
        tok: string,
        code: string,
        meta: Record<string, string>
      ) => Promise<unknown>;
    };

    const onSignFirst = await submitDraft("REL-2026-Q4.1");
    await expect(onSignFirst("tok-1", "APPROVAL", {})).rejects.toThrow(
      "Gateway timeout"
    );
    await onSignFirst("tok-2", "APPROVAL", {});
    await flushPromises();

    const firstKey = recordSpy.mock.calls[0][0].idempotencyKey;
    expect(firstKey).toMatch(/^assure-release-disposition-/);
    expect(recordSpy.mock.calls[1][0].idempotencyKey).toBe(firstKey);

    const onSignSecond = await submitDraft("REL-2027-Q1.0");
    await onSignSecond("tok-3", "APPROVAL", {});
    await flushPromises();

    expect(recordSpy.mock.calls[2][0].idempotencyKey).not.toBe(firstKey);
    wrapper.unmount();
  });
});
