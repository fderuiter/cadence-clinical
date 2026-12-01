import { describe, it, expect, beforeEach } from "vitest";
import { mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import CrfAuthoringCanvas from "../../src/components/crf/CrfAuthoringCanvas.vue";
import FormSectionContainer from "../../src/components/crf/FormSectionContainer.vue";
import CanvasFieldWidget from "../../src/components/crf/CanvasFieldWidget.vue";
import {
  useDesignerStore,
  type DesignerSection,
} from "../../src/stores/designer";

describe("CrfAuthoringCanvas.vue & Drag-and-Drop Authoring Component Suite", () => {
  let pinia: any;

  beforeEach(() => {
    pinia = createPinia();
    setActivePinia(pinia);
  });

  it("renders form sections and nested field widgets correctly", () => {
    const formSchema = {
      id: "form-test-1",
      name: "Subject Visit Log",
      sections: [
        {
          id: "section-1",
          name: "Vitals Section",
          isCollapsed: false,
          items: [
            {
              id: "field-vssbp",
              label: "Systolic Blood Pressure",
              type: "numeric",
              cdash: "VS.SYSBP",
              gridSpan: 6,
              required: true,
            },
            {
              id: "field-vsdpb",
              label: "Diastolic Blood Pressure",
              type: "numeric",
              cdash: "VS.DIABP",
              gridSpan: 6,
              required: true,
            },
          ],
        },
      ],
    };

    const wrapper = mount(CrfAuthoringCanvas, {
      props: {
        formSchema,
        selectedFieldId: "field-vssbp",
      },
    });

    // Check section header is rendered
    expect(wrapper.text()).toContain("Vitals Section");
    expect(wrapper.text()).toContain("Systolic Blood Pressure");
    expect(wrapper.text()).toContain("[VS.SYSBP]");
    expect(wrapper.text()).toContain("Diastolic Blood Pressure");
    expect(wrapper.text()).toContain("[VS.DIABP]");

    // Check we have the highlighted primary border on selected item
    const selectedWidget = wrapper.find(".is-selected");
    expect(selectedWidget.exists()).toBe(true);
    expect(selectedWidget.text()).toContain("Systolic Blood Pressure");
  });

  it("emits select-field event and updates Pinia selectedFieldId on clicking field widget", async () => {
    const formSchema = {
      id: "form-test-1",
      name: "Subject Visit Log",
      sections: [
        {
          id: "section-1",
          name: "Vitals Section",
          isCollapsed: false,
          items: [
            {
              id: "field-vssbp",
              label: "Systolic Blood Pressure",
              type: "numeric",
              cdash: "VS.SYSBP",
              gridSpan: 6,
              required: true,
            },
          ],
        },
      ],
    };

    const store = useDesignerStore();
    expect(store.selectedFieldId).toBeNull();

    const wrapper = mount(CrfAuthoringCanvas, {
      props: {
        formSchema,
        selectedFieldId: null,
      },
    });

    const widget = wrapper.findComponent(CanvasFieldWidget);
    await widget.trigger("click");

    // Verify select-field event is emitted
    const selectFieldEvents = wrapper.emitted("select-field");
    expect(selectFieldEvents).toBeTruthy();
    expect(selectFieldEvents?.[0]).toEqual(["field-vssbp"]);

    // Verify it updated the Pinia store selectedFieldId
    expect(store.selectedFieldId).toBe("field-vssbp");
  });

  it("supports section collapsing and expansion toggling", async () => {
    const section: DesignerSection = {
      id: "section-1",
      name: "Demographics",
      isCollapsed: false,
      items: [],
    };

    const store = useDesignerStore();
    store.activeForm = {
      id: "form-1",
      name: "Draft",
      sections: [section],
    };

    const wrapper = mount(FormSectionContainer, {
      props: {
        section,
        selectedFieldId: null,
      },
    });

    const bodyDiv = wrapper.find(".section-body");
    expect(bodyDiv.isVisible()).toBe(true);

    // Toggle collapse
    const header = wrapper.find(".section-header");
    await header.trigger("click");

    expect(section.isCollapsed).toBe(true);
  });

  it("appends new item to section items array on click '+ Add Row'", async () => {
    const section: DesignerSection = {
      id: "section-1",
      name: "Demographics",
      isCollapsed: false,
      items: [],
    };

    const store = useDesignerStore();
    // Populate activeForm in store so addFieldToSection works
    store.activeForm = {
      id: "form-1",
      name: "Draft",
      sections: [section],
    };

    const wrapper = mount(FormSectionContainer, {
      props: {
        section,
        selectedFieldId: null,
      },
    });

    expect(section.items.length).toBe(0);

    const btn = wrapper.find(".btn-add-item");
    await btn.trigger("click");

    // Verify item was appended to section items array
    expect(section.items.length).toBe(1);
    expect(section.items[0].label).toBe("New Field Entry");
    expect(section.items[0].type).toBe("text");
    expect(section.items[0].gridSpan).toBe(12);

    // Verify Pinia store got updated and selectedFieldId set
    expect(store.activeForm.sections[0].items.length).toBe(1);
    expect(store.selectedFieldId).toBe(section.items[0].id);
  });

  it("duplicates field widget successfully inside section list and Pinia", async () => {
    const section = {
      id: "section-1",
      name: "Demographics",
      isCollapsed: false,
      items: [
        {
          id: "field-dup",
          label: "Pulse Rate",
          type: "numeric",
          gridSpan: 4,
          required: false,
        },
      ],
    };

    const store = useDesignerStore();
    store.activeForm = {
      id: "form-1",
      name: "Draft",
      sections: [section],
    };

    const wrapper = mount(FormSectionContainer, {
      props: {
        section,
        selectedFieldId: "field-dup",
      },
    });

    expect(section.items.length).toBe(1);

    const dupBtn = wrapper.find("button[title='Duplicate Field']");
    expect(dupBtn.exists()).toBe(true);
    await dupBtn.trigger("click");

    // Verify item was duplicated
    expect(section.items.length).toBe(2);
    expect(section.items[0].id).toBe("field-dup");
    expect(section.items[1].label).toBe("Pulse Rate (Copy)");

    // Verify Pinia state reflects duplication
    expect(store.activeForm.sections[0].items.length).toBe(2);
    expect(store.activeForm.sections[0].items[1].label).toBe(
      "Pulse Rate (Copy)"
    );
    expect(store.selectedFieldId).toBe(section.items[1].id);
  });

  it("deletes field widget successfully from section list and Pinia", async () => {
    const section = {
      id: "section-1",
      name: "Demographics",
      isCollapsed: false,
      items: [
        {
          id: "field-del",
          label: "Pulse Rate",
          type: "numeric",
          gridSpan: 4,
          required: false,
        },
      ],
    };

    const store = useDesignerStore();
    store.activeForm = {
      id: "form-1",
      name: "Draft",
      sections: [section],
    };

    const wrapper = mount(FormSectionContainer, {
      props: {
        section,
        selectedFieldId: "field-del",
      },
    });

    expect(section.items.length).toBe(1);

    const delBtn = wrapper.find("button[title='Delete Field']");
    expect(delBtn.exists()).toBe(true);
    await delBtn.trigger("click");

    // Verify item was deleted
    expect(section.items.length).toBe(0);

    // Verify Pinia state reflects deletion
    expect(store.activeForm.sections[0].items.length).toBe(0);
    expect(store.selectedFieldId).toBeNull();
  });

  it("displays empty dropzone placeholder when section is empty", () => {
    const section = {
      id: "section-empty",
      name: "Empty Section",
      isCollapsed: false,
      items: [],
    };

    const wrapper = mount(FormSectionContainer, {
      props: {
        section,
        selectedFieldId: null,
      },
    });

    const placeholder = wrapper.find(".empty-dropzone-placeholder");
    expect(placeholder.exists()).toBe(true);
    expect(placeholder.text()).toContain(
      "Drag and drop clinical field widgets here"
    );
  });

  describe("Viewport-Aware Grid Inspector Suite", () => {
    let store: any;
    const formSchema = {
      id: "form-test-warnings",
      name: "Viewport Test Form",
      sections: [
        {
          id: "section-warnings-1",
          name: "Section 1",
          isCollapsed: false,
          items: [
            {
              id: "field-narrow",
              label: "Narrow Input Field",
              type: "text",
              gridSpan: 2,
              required: true,
            },
            {
              id: "field-wide",
              label: "Wide Input Field",
              type: "text",
              gridSpan: 12,
              required: false,
            },
          ],
        },
      ],
    };

    beforeEach(() => {
      store = useDesignerStore();
      store.activeForm = JSON.parse(JSON.stringify(formSchema));
    });

    it("allows switching viewports and updates store viewport state", async () => {
      const wrapper = mount(CrfAuthoringCanvas, {
        props: {
          formSchema: store.activeForm,
          selectedFieldId: null,
        },
      });

      expect(store.viewport).toBe("desktop");

      const mobileBtn = wrapper.find(".btn-viewport-mobile");
      expect(mobileBtn.exists()).toBe(true);
      await mobileBtn.trigger("click");

      expect(store.viewport).toBe("mobile");

      const tabletBtn = wrapper.find(".btn-viewport-tablet");
      expect(tabletBtn.exists()).toBe(true);
      await tabletBtn.trigger("click");

      expect(store.viewport).toBe("tablet");
    });

    it("displays warnings instantly when simulated column widths drop below 150px threshold", async () => {
      const wrapper = mount(CrfAuthoringCanvas, {
        props: {
          formSchema: store.activeForm,
          selectedFieldId: null,
        },
      });

      // On desktop, width of field-narrow (span 2) is (1200 / 12) * 2 = 200px. No warning.
      store.setViewport("desktop");
      await wrapper.vm.$nextTick();
      expect(wrapper.find(".warning-count").text()).toBe("0");

      // Switch to mobile. Width is (480 / 12) * 2 = 80px (< 150px). Warning should appear!
      store.setViewport("mobile");
      await wrapper.vm.$nextTick();

      expect(wrapper.find(".warning-count").text()).toBe("1");
      expect(wrapper.find(".warnings-section").text()).toContain(
        "Label may clip/overlap: column width is 80px (< 150px)"
      );
    });

    it("syncs properties inspector adjustments with the designer store state", async () => {
      const wrapper = mount(CrfAuthoringCanvas, {
        props: {
          formSchema: store.activeForm,
          selectedFieldId: "field-narrow",
        },
      });

      // Properties Inspector should display field-narrow attributes
      const labelInput = wrapper.find("#inspect-field-label");
      expect(labelInput.exists()).toBe(true);

      // Update the label
      await labelInput.setValue("Updated Label Name");
      expect(store.activeForm.sections[0].items[0].label).toBe(
        "Updated Label Name"
      );

      // Update gridSpan
      const spanSelect = wrapper.find("#inspect-field-span");
      expect(spanSelect.exists()).toBe(true);
      await spanSelect.setValue("8"); // change span from 2 to 8

      expect(store.activeForm.sections[0].items[0].gridSpan).toBe(8);
    });

    it("blocks compiler translation on warnings unless explicitly dismissed", async () => {
      const wrapper = mount(CrfAuthoringCanvas, {
        props: {
          formSchema: store.activeForm,
          selectedFieldId: null,
        },
      });

      // Enable mobile mode to trigger warnings
      store.setViewport("mobile");
      await wrapper.vm.$nextTick();

      expect(wrapper.find(".warning-count").text()).toBe("1");

      const compileBtn = wrapper.find(".btn-compile");
      expect(compileBtn.exists()).toBe(true);

      // Attempt compilation
      await compileBtn.trigger("click");
      expect(wrapper.find(".compilation-error").exists()).toBe(true);
      expect(wrapper.find(".compilation-success").exists()).toBe(false);

      // Dismiss layout warnings
      const dismissCheckbox = wrapper.find("#dismiss-warnings-checkbox");
      expect(dismissCheckbox.exists()).toBe(true);
      await dismissCheckbox.setValue(true);

      // Re-compile
      await compileBtn.trigger("click");
      expect(wrapper.find(".compilation-error").exists()).toBe(false);
      expect(wrapper.find(".compilation-success").exists()).toBe(true);
    });

    it("dynamically toggles touch-target utility classes based on viewport state", async () => {
      const wrapper = mount(CrfAuthoringCanvas, {
        props: {
          formSchema: store.activeForm,
          selectedFieldId: "field-narrow",
        },
      });

      // Default desktop: touch simulation inactive, no touch classes
      store.setViewport("desktop");
      await wrapper.vm.$nextTick();

      const widget = wrapper.findComponent(CanvasFieldWidget);
      // Verify standard text input doesn't have touch target helper classes
      const inputElement = widget.find("input[type='text']");
      expect(inputElement.classes()).not.toContain("touch-target-interactive");

      // Switch to tablet: touch simulation active, should append touch classes!
      store.setViewport("tablet");
      await wrapper.vm.$nextTick();

      expect(inputElement.classes()).toContain("touch-target-interactive");

      // Switch to mobile: touch simulation active, should append touch classes!
      store.setViewport("mobile");
      await wrapper.vm.$nextTick();

      expect(inputElement.classes()).toContain("touch-target-interactive");
    });
  });

  describe("Native HTML5 Handle-Gated Drag & Action Button Reordering", () => {
    it("reorders sections via handle-gated HTML5 drag events and ignores non-handle drags", async () => {
      const store = useDesignerStore();
      const formSchema = {
        id: "form-html5-sec-drag",
        name: "Section HTML5 Drag Test",
        sections: [
          {
            id: "sec-1",
            name: "Section 1",
            items: [{ id: "f-1", label: "Field 1", type: "text" }],
          },
          {
            id: "sec-2",
            name: "Section 2",
            items: [{ id: "f-2", label: "Field 2", type: "text" }],
          },
        ],
      };
      store.activeForm = JSON.parse(JSON.stringify(formSchema));

      const wrapper = mount(CrfAuthoringCanvas, {
        props: { formSchema: store.activeForm!, selectedFieldId: null },
      });

      const sectionEls = wrapper.findAll(".form-section-container");
      expect(sectionEls.length).toBe(2);
      expect(sectionEls[0].attributes("draggable")).toBe("true");

      // Non-handle drag attempt on section header title must be prevented
      const nonHandleDragStart = new Event("dragstart", {
        bubbles: true,
        cancelable: true,
      });
      sectionEls[0]
        .find(".section-title")
        .element.dispatchEvent(nonHandleDragStart);
      expect(nonHandleDragStart.defaultPrevented).toBe(true);
      await sectionEls[1].trigger("drop");
      expect(store.activeForm!.sections.map((s) => s.id)).toEqual([
        "sec-1",
        "sec-2",
      ]);

      // Handle-gated drag from Section 1 handle onto Section 2
      await sectionEls[0].find(".section-drag-handle").trigger("mousedown");
      await sectionEls[0].trigger("dragstart");
      await sectionEls[1].trigger("dragover");
      await sectionEls[1].trigger("drop");
      await sectionEls[0].trigger("dragend");

      expect(store.activeForm!.sections.map((s) => s.id)).toEqual([
        "sec-2",
        "sec-1",
      ]);
      const schemaEmits = wrapper.emitted("update-schema");
      expect(schemaEmits).toBeTruthy();
      const latestSchema = schemaEmits![schemaEmits!.length - 1][0] as any;
      expect(latestSchema.sections.map((s: any) => s.id)).toEqual([
        "sec-2",
        "sec-1",
      ]);
    });

    it("reorders fields within a section and moves fields across sections via handle-gated HTML5 drag events", async () => {
      const store = useDesignerStore();
      const formSchema = {
        id: "form-html5-field-drag",
        name: "Field HTML5 Drag Test",
        sections: [
          {
            id: "sec-source",
            name: "Source Section",
            isCollapsed: false,
            items: [
              { id: "f-a", label: "Field A", type: "text", gridSpan: 12 },
              { id: "f-b", label: "Field B", type: "numeric", gridSpan: 12 },
            ],
          },
          {
            id: "sec-target",
            name: "Target Empty Section",
            isCollapsed: false,
            items: [],
          },
        ],
      };
      store.activeForm = JSON.parse(JSON.stringify(formSchema));

      const wrapper = mount(CrfAuthoringCanvas, {
        props: { formSchema: store.activeForm!, selectedFieldId: null },
      });

      let sourceWrappers = wrapper
        .findAllComponents(FormSectionContainer)[0]
        .findAll(".field-item-wrapper");
      expect(sourceWrappers.length).toBe(2);

      // Non-handle drag attempt on field label must be prevented
      const nonHandleFieldDrag = new Event("dragstart", {
        bubbles: true,
        cancelable: true,
      });
      sourceWrappers[0]
        .find(".field-label-text")
        .element.dispatchEvent(nonHandleFieldDrag);
      expect(nonHandleFieldDrag.defaultPrevented).toBe(true);

      // 1. Intra-section reorder: drag f-a onto f-b
      await sourceWrappers[0].find(".field-drag-handle").trigger("mousedown");
      await sourceWrappers[0].trigger("dragstart");
      await sourceWrappers[1].trigger("dragover");
      await sourceWrappers[1].trigger("drop");
      await sourceWrappers[0].trigger("dragend");

      await wrapper.setProps({ formSchema: store.activeForm! });
      expect(store.activeForm!.sections[0].items.map((f) => f.id)).toEqual([
        "f-b",
        "f-a",
      ]);

      // 2. Cross-section move into empty dropzone: drag f-b from sec-source into sec-target
      sourceWrappers = wrapper
        .findAllComponents(FormSectionContainer)[0]
        .findAll(".field-item-wrapper");
      const emptyDropzone = wrapper
        .findAllComponents(FormSectionContainer)[1]
        .find(".empty-dropzone-placeholder");
      expect(emptyDropzone.exists()).toBe(true);

      await sourceWrappers[0].find(".field-drag-handle").trigger("mousedown");
      await sourceWrappers[0].trigger("dragstart");
      await emptyDropzone.trigger("dragover");
      await emptyDropzone.trigger("drop");
      await sourceWrappers[0].trigger("dragend");

      await wrapper.setProps({ formSchema: store.activeForm! });
      expect(store.activeForm!.sections[0].items.map((f) => f.id)).toEqual([
        "f-a",
      ]);
      expect(store.activeForm!.sections[1].items.map((f) => f.id)).toEqual([
        "f-b",
      ]);

      // 3. Cross-section move onto existing field: drag f-a onto f-b (index 0 in sec-target)
      sourceWrappers = wrapper
        .findAllComponents(FormSectionContainer)[0]
        .findAll(".field-item-wrapper");
      const targetWrappers = wrapper
        .findAllComponents(FormSectionContainer)[1]
        .findAll(".field-item-wrapper");
      expect(targetWrappers.length).toBe(1);

      await sourceWrappers[0].find(".field-drag-handle").trigger("mousedown");
      await sourceWrappers[0].trigger("dragstart");
      await targetWrappers[0].trigger("dragover");
      await targetWrappers[0].trigger("drop");
      await sourceWrappers[0].trigger("dragend");

      await wrapper.setProps({ formSchema: store.activeForm! });
      expect(store.activeForm!.sections[0].items).toEqual([]);
      expect(store.activeForm!.sections[1].items.map((f) => f.id)).toEqual([
        "f-a",
        "f-b",
      ]);
    });

    it("reorders form sections when move action buttons are clicked and respects boundary limits", async () => {
      const store = useDesignerStore();
      const formSchema = {
        id: "form-section-reorder",
        name: "Section Reorder Test",
        sections: [
          { id: "sec-1", name: "Section 1", items: [] },
          { id: "sec-2", name: "Section 2", items: [] },
          { id: "sec-3", name: "Section 3", items: [] },
        ],
      };
      store.activeForm = JSON.parse(JSON.stringify(formSchema));

      const wrapper = mount(CrfAuthoringCanvas, {
        props: {
          formSchema: store.activeForm!,
          selectedFieldId: null,
        },
      });

      const sectionContainers = wrapper.findAllComponents(FormSectionContainer);
      expect(sectionContainers.length).toBe(3);

      // Verify boundary disabled states
      const firstMoveUp = sectionContainers[0].find(".btn-section-move-up");
      expect(firstMoveUp.attributes("disabled")).toBeDefined();

      const lastMoveDown = sectionContainers[2].find(".btn-section-move-down");
      expect(lastMoveDown.attributes("disabled")).toBeDefined();

      // Click Move Up on Section 2 (index 1)
      const sec2MoveUp = sectionContainers[1].find(".btn-section-move-up");
      await sec2MoveUp.trigger("click");

      // Verify order changed to Sec 2, Sec 1, Sec 3
      expect(store.activeForm!.sections[0].id).toBe("sec-2");
      expect(store.activeForm!.sections[1].id).toBe("sec-1");
      expect(store.activeForm!.sections[2].id).toBe("sec-3");

      // Now click Move Down on Section 2 (which is now at index 0)
      const sec2MoveDown = wrapper
        .findAllComponents(FormSectionContainer)[0]
        .find(".btn-section-move-down");
      await sec2MoveDown.trigger("click");

      // Verify order restored to Sec 1, Sec 2, Sec 3
      expect(store.activeForm!.sections[0].id).toBe("sec-1");
      expect(store.activeForm!.sections[1].id).toBe("sec-2");
      expect(store.activeForm!.sections[2].id).toBe("sec-3");
    });

    it("reorders field widgets when move action buttons are clicked and respects boundary limits", async () => {
      const section: DesignerSection = {
        id: "sec-field-reorder",
        name: "Fields Section",
        isCollapsed: false,
        items: [
          { id: "f-1", label: "Field One", type: "text", gridSpan: 12 },
          { id: "f-2", label: "Field Two", type: "text", gridSpan: 12 },
          { id: "f-3", label: "Field Three", type: "text", gridSpan: 12 },
        ],
      };

      const store = useDesignerStore();
      store.activeForm = {
        id: "form-fields",
        name: "Fields Form",
        sections: [section],
      };

      const wrapper = mount(FormSectionContainer, {
        props: {
          section,
          selectedFieldId: null,
        },
      });

      const fieldWidgets = wrapper.findAllComponents(CanvasFieldWidget);
      expect(fieldWidgets.length).toBe(3);

      // Verify boundary disabled states
      const firstFieldMoveUp = fieldWidgets[0].find(".btn-field-move-up");
      expect(firstFieldMoveUp.attributes("disabled")).toBeDefined();

      const lastFieldMoveDown = fieldWidgets[2].find(".btn-field-move-down");
      expect(lastFieldMoveDown.attributes("disabled")).toBeDefined();

      // Click Move Up on Field 2 (index 1)
      const field2MoveUp = fieldWidgets[1].find(".btn-field-move-up");
      await field2MoveUp.trigger("click");

      // Verify items order is now f-2, f-1, f-3
      expect(section.items[0].id).toBe("f-2");
      expect(section.items[1].id).toBe("f-1");
      expect(section.items[2].id).toBe("f-3");

      // Click Move Down on Field 2 (now at index 0)
      const field2MoveDown = wrapper
        .findAllComponents(CanvasFieldWidget)[0]
        .find(".btn-field-move-down");
      await field2MoveDown.trigger("click");

      // Verify items order restored to f-1, f-2, f-3
      expect(section.items[0].id).toBe("f-1");
      expect(section.items[1].id).toBe("f-2");
      expect(section.items[2].id).toBe("f-3");
    });
  });
});
