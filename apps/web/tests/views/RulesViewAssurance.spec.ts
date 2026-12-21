import { describe, it, expect, beforeEach, vi } from "vitest";
import { mount, flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import RulesView from "../../src/views/RulesView.vue";
import { useClinicalStore } from "../../src/stores/clinical";
import { useAuthStore } from "../../src/stores/auth";
import { useToastStore } from "../../src/stores/toasts";
import { rulesApi } from "../../src/api/rulesApi";

describe("RulesView live schema derivation & assurance validation", () => {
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

  function mountRulesView() {
    return mount(RulesView, {
      global: {
        plugins: [pinia],
        stubs: {
          ClinicalIcon: { template: "<span />" },
          AiLabel: { template: "<span />" },
          ReasonModal: {
            props: ["show"],
            template: '<div v-if="show" data-test="reason-modal" />',
          },
        },
      },
    });
  }

  it("denies access cleanly when caller lacks sponsor_designer/data_manager role", () => {
    const authStore = useAuthStore();
    authStore.rawRoles = ["site_coordinator"];

    const wrapper = mountRulesView();
    expect(wrapper.text()).toContain("Access Denied");
    expect(wrapper.find(".rule-editor-wrapper").exists()).toBe(false);
  });

  it("derives study fields from live USDM schema and blocks inverted numeric bounds before opening ReasonModal", async () => {
    const store = useClinicalStore();
    store.currentUsdm = {
      studyId: "ONC-204",
      studyTitle: "Oncology Phase II Study",
      objectives: [],
      epochs: [],
      arms: [],
      crossovers: [],
      forms: [
        {
          id: "form_vitals",
          name: "Vitals Panel",
          items: [
            { id: "sysbp", label: "Systolic BP" },
            { id: "diabp", label: "Diastolic BP" },
          ],
        },
      ],
      encounters: [],
      rows: [],
    };
    store.ecrfFields = [];

    vi.spyOn(rulesApi, "listStudyRules").mockResolvedValue([]);
    vi.spyOn(rulesApi, "validateStudyRule").mockRejectedValue(
      new Error("offline")
    );
    vi.spyOn(rulesApi, "previewStudyRule").mockRejectedValue(
      new Error("offline")
    );

    const wrapper = mountRulesView();
    await flushPromises();

    // Open new rule editor
    const createBtn = wrapper
      .findAll("button")
      .find((b) => b.text().includes("Create New Rule"));
    expect(createBtn).toBeDefined();
    await createBtn!.trigger("click");
    await flushPromises();

    // Verify live USDM field appears and hardcoded mock field does not
    const html = wrapper.find(".rule-editor-wrapper").html();
    expect(html).toContain("Systolic BP (sysbp)");
    expect(html).not.toContain("Adverse Event Term (aeterm)");

    // Switch to constraint, select target field, enter inverted min > max
    const typeSelect = wrapper.find("#rule-type-select");
    await typeSelect.setValue("constraint");
    await typeSelect.trigger("change");

    const targetSelect = wrapper.find("#target-field-select");
    await targetSelect.setValue("sysbp");
    await targetSelect.trigger("change");

    const minInput = wrapper.find("#numeric-min-input");
    await minInput.setValue("200");
    await minInput.trigger("input");

    const maxInput = wrapper.find("#numeric-max-input");
    await maxInput.setValue("100");
    await maxInput.trigger("input");
    await flushPromises();

    expect(wrapper.text()).toContain("Minimum (200) exceeds maximum (100)");

    const saveBtn = wrapper
      .findAll("button")
      .find((b) => b.text().includes("Save Signed Rule"));
    await saveBtn!.trigger("click");
    await flushPromises();

    // ReasonModal must NOT open when numeric bounds are inverted
    expect(wrapper.find('[data-test="reason-modal"]').exists()).toBe(false);
    const toasts = useToastStore();
    expect(
      toasts.toasts.some((t) => t.title === "Rule Validation Blocked")
    ).toBe(true);
  });

  it("blocks multi-hop derived_field cycles (A -> B -> C -> A) while preserving existing active rules", async () => {
    const store = useClinicalStore();
    store.currentUsdm = {
      studyId: "ONC-204",
      studyTitle: "Oncology Phase II Study",
      objectives: [],
      epochs: [],
      arms: [],
      crossovers: [],
      forms: [
        {
          id: "form_calc",
          name: "Calculations",
          items: [
            { id: "field_a", label: "Field A" },
            { id: "field_b", label: "Field B" },
            { id: "field_c", label: "Field C" },
          ],
        },
      ],
      encounters: [],
      rows: [],
    };
    store.ecrfFields = [];

    const existingRules = [
      {
        id: "r1",
        type: "derived_field",
        target_field: "field_a",
        dependencies: ["field_b"],
        condition: { type: "constant", value: true },
      },
      {
        id: "r2",
        type: "derived_field",
        target_field: "field_b",
        dependencies: ["field_c"],
        condition: { type: "constant", value: true },
      },
    ];
    vi.spyOn(rulesApi, "listStudyRules").mockResolvedValue(existingRules);
    vi.spyOn(rulesApi, "validateStudyRule").mockRejectedValue(
      new Error("offline")
    );
    vi.spyOn(rulesApi, "previewStudyRule").mockRejectedValue(
      new Error("offline")
    );

    const wrapper = mountRulesView();
    await flushPromises();

    const createBtn = wrapper
      .findAll("button")
      .find((b) => b.text().includes("Create New Rule"));
    await createBtn!.trigger("click");
    await flushPromises();

    const typeSelect = wrapper.find("#rule-type-select");
    await typeSelect.setValue("derived_field");
    await typeSelect.trigger("change");

    const targetSelect = wrapper.find("#target-field-select");
    await targetSelect.setValue("field_c");
    await targetSelect.trigger("change");

    const depsInput = wrapper.find("#derived-dependencies-input");
    await depsInput.setValue("field_a");
    await depsInput.trigger("input");
    await flushPromises();

    expect(wrapper.text()).toContain(
      "Cycle detected: field_a -> field_b -> field_c -> field_a"
    );

    const saveBtn = wrapper
      .findAll("button")
      .find((b) => b.text().includes("Save Signed Rule"));
    await saveBtn!.trigger("click");
    await flushPromises();

    expect(wrapper.find('[data-test="reason-modal"]').exists()).toBe(false);
    // Previously applied rules remain intact
    expect(wrapper.findAll(".rule-card-item")).toHaveLength(2);
  });
});
