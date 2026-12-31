import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ctmsApi } from "../../src/api/ctmsApi";
import { ctmsFinancialsApi } from "../../src/api/ctmsFinancialsApi";
import { kernelStudiesApi } from "../../src/api/kernel/studies";
import {
  ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION,
  atlasApi,
  buildAtlasMonitoringReportSignatureAction,
  clearAtlasQueryCache,
} from "../../src/composables/useAtlasQueries";
import { useAuthStore } from "../../src/stores/auth";
import CtmsView from "../../src/views/CtmsView.vue";
import { signInAs } from "../helpers/signIn.js";
import {
  SIGNER_CODE,
  SIGNER_PASSWORD,
  mockStepUpRequiringCode,
  submitSignatureModal,
} from "../helpers/signatureModal";

const STUDY_UUID = "22222222-2222-4222-8222-222222222222";
const SITE_UUID = "33333333-3333-4333-8333-333333333333";

vi.mock("vue-router", () => ({
  useRouter: () => ({ push: vi.fn() }),
  useRoute: () => ({
    path: "/ctms",
    query: { studyId: "CAD-101", siteId: "SITE-101", tab: "monitoring" },
  }),
}));

describe("CtmsMonitoringSection in live CTMS workspace: structured findings, compiled letters, and CRA/Monitor split", () => {
  let pinia: ReturnType<typeof createPinia>;
  let stepUp: ReturnType<typeof mockStepUpRequiringCode>;

  const scheduledVisit = {
    visit_id: "visit-sched-2",
    study_key: STUDY_UUID,
    site_key: SITE_UUID,
    monitor_actor_id: "cra_alice",
    visit_type: "IMV",
    scheduled_date_utc: "2026-10-12T00:00:00Z",
    completed_at_utc: null,
    status: "Scheduled",
    findings: [],
  };

  const completedVisit = {
    visit_id: "visit-comp-1",
    study_key: STUDY_UUID,
    site_key: SITE_UUID,
    monitor_actor_id: "cra_alice",
    visit_type: "SIV",
    scheduled_date_utc: "2026-09-10T00:00:00Z",
    completed_at_utc: "2026-09-11T00:00:00Z",
    status: "Reported",
    findings: ["Temperature log signature missing on Day 3"],
  };

  beforeEach(() => {
    pinia = createPinia();
    setActivePinia(pinia);
    vi.spyOn(ctmsFinancialsApi, "listWorkload");
    vi.spyOn(kernelStudiesApi, "listStudies").mockResolvedValue([
      { ref: `Study:${STUDY_UUID}@1`, code: "CAD-101", title: "CAD-101" },
    ] as never);
    vi.spyOn(kernelStudiesApi, "listSites").mockResolvedValue([
      { ref: `Site:${SITE_UUID}@1`, code: "SITE-101", name: "Site 101" },
    ] as never);
    vi.spyOn(atlasApi, "listMonitoringVisits").mockResolvedValue([
      completedVisit,
      scheduledVisit,
    ] as never);
    vi.spyOn(atlasApi, "fileMonitoringReport").mockResolvedValue({
      ...scheduledVisit,
      status: "Reported",
      completed_at_utc: "2026-10-12T17:00:00Z",
    } as never);
    vi.spyOn(ctmsApi, "signOffMonitoringVisit").mockResolvedValue({
      id: "visit-comp-1",
      study_id: "CAD-101",
      site_id: "SITE-101",
      cra_id: "cra_alice",
      visit_type: "SIV",
      scheduled_date: "2026-09-10T00:00:00Z",
      actual_date: "2026-09-11T00:00:00Z",
      status: "SIGNED_OFF",
      findings: [],
    } as never);
    vi.spyOn(ctmsApi, "compileVisitLetter").mockResolvedValue({
      letterId: "LTR-ABCD1234",
      visitId: "visit-comp-1",
      letterType: "follow_up_letter",
      pdfSha256Hash: "a1b2c3d4e5f6", // pragma: allowlist secret
      pdfObjectKey: "letters/CAD-101/SITE-101/LTR-ABCD1234.pdf",
      isSigned: true,
      status: "FINALIZED",
      signatureManifestation: "Signed by cra_alice",
      etmfDocumentId: "ETMF-LTR-001",
      dispatchedAt: "2026-10-12T12:00:00Z",
      pdfAccessUrl: "/api/v1/ctms/letters/LTR-ABCD1234/pdf",
      pdfBase64: "JVBERi0xLjc=",
    });
    stepUp = mockStepUpRequiringCode("sig-token-letter-1");
  });

  afterEach(() => {
    clearAtlasQueryCache();
    vi.restoreAllMocks();
  });

  it("enforces CRA execution (complete visit with structured findings + compile signed letter) vs Monitor sign-off", async () => {
    signInAs(useAuthStore(), ["CRA"], { username: "cra_alice" });

    const wrapper = mount(CtmsView, {
      global: { plugins: [pinia] },
    });
    await flushPromises();

    expect(wrapper.find("#ctms-monitoring-section").exists()).toBe(true);
    expect(ctmsFinancialsApi.listWorkload).not.toHaveBeenCalled();

    // CRA can complete scheduled visits and compile letters, while supervisory Sign-off is gated
    expect(
      wrapper.find('[data-testid="btn-signoff-visit-visit-comp-1"]').exists()
    ).toBe(false);
    expect(wrapper.find("#ctms-visit-signoff-role-note").text()).toContain(
      "ctms_monitoring_visit:sign_off"
    );

    // Complete a selected SCHEDULED visit with structured findings via Atlas Part 11 e-signature
    await wrapper
      .find('[data-testid="btn-complete-visit-visit-sched-2"]')
      .trigger("click");
    expect(wrapper.find("#modal-complete-visit").exists()).toBe(true);

    await wrapper.find("#btn-add-visit-finding").trigger("click");
    await wrapper
      .find("#finding-text-0")
      .setValue("Informed consent version date mismatch on Subject 004");
    await wrapper.find("#finding-severity-0").setValue("MAJOR");
    await wrapper.find("#finding-resolution-0").setValue("IN_PROGRESS");
    await wrapper
      .find("#complete-visit-reason")
      .setValue("Completed on-site IMV review");
    await wrapper.find("#btn-confirm-complete-visit").trigger("click");
    await flushPromises();

    const sigModal = wrapper.findComponent({ name: "ClinicalSignatureModal" });
    expect(sigModal.props("isOpen")).toBe(true);
    sigModal.vm.$emit("submit", {
      username: "cra_alice",
      password: SIGNER_PASSWORD,
      totp: SIGNER_CODE,
      signerName: "CRA Alice",
      signerRole: "CRA Monitor",
      meaningCode: "APPROVAL",
      meaningLabel: "Monitoring Visit Report Filing",
    });
    await flushPromises();

    expect(stepUp).toHaveBeenCalledWith(
      expect.objectContaining({
        action: buildAtlasMonitoringReportSignatureAction("visit-sched-2"),
        semanticAction: ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION,
      })
    );
    expect(atlasApi.fileMonitoringReport).toHaveBeenCalledWith(
      expect.objectContaining({
        visitId: "visit-sched-2",
        studyKey: STUDY_UUID,
        findings: [
          "MAJOR: Informed consent version date mismatch on Subject 004",
        ],
        reasonForChange: "Completed on-site IMV review",
        sigToken: "sig-token-letter-1",
      })
    );

    // Compile a signed follow-up letter via POST /api/v1/ctms/letters/compile
    await wrapper
      .find('[data-testid="btn-compile-letter-visit-comp-1"]')
      .trigger("click");
    expect(wrapper.find("#modal-compile-letter").exists()).toBe(true);
    await wrapper
      .find("#compile-letter-reason")
      .setValue("Issue signed SIV follow-up report");
    await wrapper.find("#btn-confirm-compile-letter").trigger("click");
    await flushPromises();

    // Without the one-time code the signature is refused and no letter is issued
    await submitSignatureModal(wrapper);
    expect(stepUp).toHaveBeenLastCalledWith(
      expect.objectContaining({ totp: null })
    );
    expect(ctmsApi.compileVisitLetter).not.toHaveBeenCalled();
    expect(wrapper.find("#sig-error-msg").text()).toContain(
      "Identity verification failed"
    );

    await submitSignatureModal(wrapper, SIGNER_CODE);
    expect(stepUp).toHaveBeenLastCalledWith({
      username: "cra_alice",
      password: SIGNER_PASSWORD,
      totp: SIGNER_CODE,
      action: "/api/v1/ctms/letters/compile",
      semanticAction: "ctms.letter.compile",
    });
    expect(ctmsApi.compileVisitLetter).toHaveBeenCalledExactlyOnceWith(
      "follow_up_letter",
      expect.objectContaining({
        studyId: "CAD-101",
        siteId: "SITE-101",
        visitId: "visit-comp-1",
        finalize: true,
        findings: [
          {
            text: "Temperature log signature missing on Day 3",
            severity: "MINOR",
            resolutionStatus: "OPEN",
          },
        ],
      }),
      expect.objectContaining({
        changeReason: "Issue signed SIV follow-up report",
        sigToken: "sig-token-letter-1",
      })
    );
    expect(wrapper.find("#ctms-compiled-letters-container").text()).toContain(
      "LTR-ABCD1234"
    );
    expect(wrapper.find("#ctms-compiled-letters-container").text()).toContain(
      "ETMF-LTR-001"
    );
  });

  it("allows Monitor role to perform supervisory visit sign-off while gating CRA scheduling and letter compilation", async () => {
    signInAs(useAuthStore(), ["Monitor"], { username: "monitor_lead" });

    const wrapper = mount(CtmsView, {
      global: { plugins: [pinia] },
    });
    await flushPromises();

    expect(wrapper.find("#schedule-visit-form").exists()).toBe(false);
    expect(
      wrapper.find('[data-testid="btn-compile-letter-visit-comp-1"]').exists()
    ).toBe(false);
    expect(wrapper.find("#ctms-visit-schedule-role-note").text()).toContain(
      "ctms_monitoring_visit:create"
    );

    const signOffBtn = wrapper.find(
      '[data-testid="btn-signoff-visit-visit-comp-1"]'
    );
    expect(signOffBtn.exists()).toBe(true);
    await signOffBtn.trigger("click");
    await wrapper
      .find("#signoff-visit-reason")
      .setValue("Supervisory MVR review complete");
    await wrapper.find("#btn-confirm-signoff-visit").trigger("click");
    await flushPromises();

    expect(ctmsApi.signOffMonitoringVisit).toHaveBeenCalledWith(
      "visit-comp-1",
      "Supervisory MVR review complete"
    );
  });
});
