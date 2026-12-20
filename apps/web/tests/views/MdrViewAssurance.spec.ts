import { describe, it, expect, beforeEach, vi } from "vitest";
import { mount, flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import MdrView from "../../src/views/MdrView.vue";
import { useClinicalStore } from "../../src/stores/clinical";
import { useAuthStore } from "../../src/stores/auth";
import { blueprintApi } from "../../src/api/blueprintApi";
import {
  terminologyClient,
  TerminologyNetworkError,
} from "../../src/api/terminologyClient";

vi.mock("vue-router", () => ({
  useRoute: () => ({ query: {} }),
  useRouter: () => ({ push: vi.fn() }),
}));

describe("MdrView explicit-apply live authoring & kernel assurance", () => {
  let pinia: ReturnType<typeof createPinia>;

  beforeEach(() => {
    pinia = createPinia();
    setActivePinia(pinia);
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.accessToken = "test-jwt-token";
    authStore.rawRoles = ["sponsor_designer"];
    vi.restoreAllMocks();
  });

  function mountMdrView() {
    return mount(MdrView, {
      global: {
        plugins: [pinia],
        stubs: {
          ClinicalSoAMatrix: {
            props: ["soaData"],
            template:
              '<div data-test="soa-matrix">{{ soaData?.studyId || "no-study" }} ({{ (soaData?.encounters || []).length }} visits)</div>',
          },
          ClinicalGanttVisualizer: {
            template: '<div data-test="gantt-stub" />',
          },
          CrfAuthoringCanvas: { template: "<div />" },
          BlueprintCompilationsPanel: { template: "<div />" },
          ReasonModal: { template: "<div />" },
          ClinicalModal: { template: "<div />" },
          ClinicalIcon: { template: "<span />" },
        },
      },
    });
  }

  it("preserves applied visual SoA revision when pending JSON is malformed or violates numeric bounds / DAG cycles", async () => {
    const wrapper = mountMdrView();
    const initialMatrixText = wrapper.find('[data-test="soa-matrix"]').text();
    expect(initialMatrixText).toContain("STUDY-USDM-001");
    expect(wrapper.text()).toContain("Applied revision 1");

    const editor = wrapper.find("#usdm-json");
    await editor.setValue("{ invalid json");
    expect(wrapper.find('[data-test="soa-matrix"]').text()).toBe(
      initialMatrixText
    );

    await wrapper.find("#btn-update-soa").trigger("click");
    await flushPromises();

    expect(wrapper.text()).toContain("Applied revision 1");
    expect(wrapper.text()).toContain("Kernel assurance diagnostics");
    expect(wrapper.text()).toContain("Certification blocked");
    expect(wrapper.find('[data-test="soa-matrix"]').text()).toBe(
      initialMatrixText
    );

    // Now enter syntactically valid JSON with inverted numeric bounds and a calculated-answer cycle
    const invalidSpec = JSON.stringify(
      {
        studyId: "ONC-204",
        encounters: [{ encounter_id: "V1", encounter_name: "Screening" }],
        items: [
          {
            id: "SYSBP",
            label: "Systolic Blood Pressure",
            numericBounds: { min: 180, max: 90 },
          },
          {
            id: "BMI",
            label: "Body Mass Index",
            calculatedAnswer: {
              expression: "Weight / (Height * Height)",
              dependencies: ["Weight"],
            },
          },
          {
            id: "Weight",
            label: "Weight",
            calculatedAnswer: {
              expression: "BMI * 2",
              dependencies: ["BMI"],
            },
          },
        ],
      },
      null,
      2
    );

    await editor.setValue(invalidSpec);
    await wrapper.find("#btn-update-soa").trigger("click");
    await flushPromises();

    expect(wrapper.text()).toContain("Minimum (180) exceeds maximum (90)");
    expect(wrapper.text()).toContain("Cycle detected: BMI -> Weight -> BMI");
    expect(wrapper.text()).toContain("Certification blocked");
    expect(wrapper.text()).toContain("Applied revision 1");
    expect(wrapper.find('[data-test="soa-matrix"]').text()).toBe(
      initialMatrixText
    );
  });

  it("does not overwrite unsaved pending edits when an external store.currentUsdm refresh arrives", async () => {
    const store = useClinicalStore();
    const wrapper = mountMdrView();

    const pendingDraft = JSON.stringify(
      {
        studyId: "PENDING-DRAFT-001",
        encounters: [{ encounter_id: "V1", encounter_name: "Screening" }],
      },
      null,
      2
    );
    await wrapper.find("#usdm-json").setValue(pendingDraft);

    // Simulate stale background refresh mutating store.currentUsdm
    store.currentUsdm = {
      ...store.currentUsdm,
      studyId: "EXTERNAL-STALE-999",
    };
    await flushPromises();

    const editorEl = wrapper.find("#usdm-json").element as HTMLTextAreaElement;
    expect(editorEl.value).toBe(pendingDraft);
    expect(wrapper.text()).toContain(
      "An external study revision arrived while you have unsaved pending edits."
    );
  });

  it("advances applied revision on authorized live validation and blocks on 403 permission denial", async () => {
    const validateSpy = vi.spyOn(blueprintApi, "validateSpecification");
    const wrapper = mountMdrView();

    const validNextSpec = JSON.stringify(
      {
        studyId: "ONC-204-REV2",
        encounters: [
          { encounter_id: "V1", encounter_name: "Screening" },
          { encounter_id: "V2", encounter_name: "Baseline" },
        ],
        rows: [],
      },
      null,
      2
    );

    // 1. Permission-denied case (403)
    validateSpy.mockRejectedValueOnce(
      Object.assign(new Error("Forbidden"), { status: 403 })
    );
    await wrapper.find("#usdm-json").setValue(validNextSpec);
    await wrapper.find("#btn-update-soa").trigger("click");
    await flushPromises();

    expect(wrapper.text()).toContain("Applied revision 1");
    expect(wrapper.text()).toContain("Permission denied");
    expect(wrapper.text()).toContain("Certification blocked");

    // 2. Authorized valid case
    validateSpy.mockResolvedValueOnce({
      valid: true,
      certification_blocked: false,
      revision_token: "rev-2",
      applied_revision: 2,
      topological_order: [],
      diagnostics: [],
      validated_at_utc: "2026-04-01T00:00:00Z",
    });

    await wrapper.find("#btn-update-soa").trigger("click");
    await flushPromises();

    expect(wrapper.text()).toContain("Applied revision 2");
    expect(wrapper.find('[data-test="soa-matrix"]').text()).toContain(
      "ONC-204-REV2"
    );
    expect(wrapper.text()).not.toContain("Certification blocked");
  });

  it("fails closed on terminology lookup error without fabricating C25406/C49645 concepts", async () => {
    vi.spyOn(
      terminologyClient,
      "searchBlueprintTerminology"
    ).mockRejectedValueOnce(
      new TerminologyNetworkError(
        "Terminology service unavailable — certification blocked.",
        503,
        "Service Unavailable"
      )
    );

    const wrapper = mountMdrView();
    await wrapper.find(".tab-btn-mdr").trigger("click");
    await wrapper.find("#concept-search-input").setValue("Systolic");
    await wrapper.find("#concept-search-input").trigger("keyup.enter");
    await flushPromises();

    expect(wrapper.text()).toContain(
      "Terminology service unavailable — certification blocked."
    );
    expect(wrapper.text()).not.toContain("C25406");
    expect(wrapper.text()).not.toContain("C49645");
  });
});
