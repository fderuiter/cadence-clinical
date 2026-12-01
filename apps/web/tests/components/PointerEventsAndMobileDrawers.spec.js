import { describe, it, expect, beforeEach, vi } from "vitest";
import { mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import SoAMatrixEditor from "../../src/components/clinical/SoAMatrixEditor.vue";
import TicketDetailDrawer from "../../src/components/tickets/TicketDetailDrawer.vue";
import ShareDrawer from "../../src/components/fileshare/ShareDrawer.vue";
import EhrReconciliationDrawer from "../../src/components/clinical/EhrReconciliationDrawer.vue";
import BodyMapWidget from "../../src/components/crf/widgets/BodyMapWidget.vue";
import OncologyCalipers from "../../src/components/imaging/OncologyCalipers.vue";
import MediaPreviewModal from "../../src/components/fileshare/MediaPreviewModal.vue";

vi.mock("vue-router", () => ({
  onBeforeRouteLeave: () => {},
  useRoute: vi.fn(() => ({ query: {} })),
  useRouter: vi.fn(() => ({ push: vi.fn() })),
}));

describe("Unified Pointer Events API and Mobile Responsive Drawers", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
  });

  describe("SoAMatrixEditor.vue Pointer Events & Selection Parity", () => {
    const mockActivities = [
      {
        activity_id: "ACT-VS",
        activity_name: "Vital Signs",
        cdash_domain: "VS",
        encounters: { "Screening Visit": true, "Week 2 Visit": false },
      },
      {
        activity_id: "ACT-LAB",
        activity_name: "Safety Labs",
        cdash_domain: "LB",
        encounters: { "Screening Visit": false, "Week 2 Visit": false },
      },
    ];

    const mockVisits = [
      { encounter_id: "V-SCR", visit_name: "Screening Visit", target_day: 1 },
      { encounter_id: "V-WK2", visit_name: "Week 2 Visit", target_day: 14 },
    ];

    it("renders matrix cells with data attributes and scroll-safe default touch-action", () => {
      const wrapper = mount(SoAMatrixEditor, {
        props: { activities: mockActivities, visits: mockVisits },
      });

      const toggleCells = wrapper.findAll(".cell-toggle");
      expect(toggleCells.length).toBe(4);

      const firstCell = toggleCells[0];
      expect(firstCell.attributes("data-r-idx")).toBe("0");
      expect(firstCell.attributes("data-c-idx")).toBe("0");
      expect(firstCell.attributes("style")).toContain(
        "touch-action: manipulation"
      );
    });

    it("triggers range selection on desktop mouse pointerdown and pointerup", async () => {
      const wrapper = mount(SoAMatrixEditor, {
        props: { activities: mockActivities, visits: mockVisits },
      });

      const toggleCells = wrapper.findAll(".cell-toggle");
      const cell1 = toggleCells[0];

      const pointerDownEvt = new Event("pointerdown", { bubbles: true });
      Object.assign(pointerDownEvt, {
        pointerId: 1,
        pointerType: "mouse",
        clientX: 100,
        clientY: 100,
      });
      cell1.element.dispatchEvent(pointerDownEvt);
      await wrapper.vm.$nextTick();

      expect(wrapper.vm.isDragging).toBe(true);

      const pointerUpEvt = new Event("pointerup", { bubbles: true });
      Object.assign(pointerUpEvt, {
        pointerId: 1,
        pointerType: "mouse",
        clientX: 100,
        clientY: 100,
      });
      cell1.element.dispatchEvent(pointerUpEvt);
      await wrapper.vm.$nextTick();

      expect(wrapper.vm.isDragging).toBe(false);
    });

    it("keeps single-finger touch scroll-safe in default mode and enables two-tap range bounds in Paint Range mode", async () => {
      const wrapper = mount(SoAMatrixEditor, {
        props: { activities: mockActivities, visits: mockVisits },
      });

      const toggleCells = wrapper.findAll(".cell-toggle");
      const touchDownDefault = new Event("pointerdown", {
        bubbles: true,
        cancelable: true,
      });
      Object.assign(touchDownDefault, {
        pointerId: 10,
        pointerType: "touch",
        clientX: 80,
        clientY: 80,
      });
      toggleCells[0].element.dispatchEvent(touchDownDefault);
      await wrapper.vm.$nextTick();
      expect(wrapper.vm.isDragging).toBe(false);
      expect(touchDownDefault.defaultPrevented).toBe(false);

      const paintRangeBtn = wrapper.find('[data-testid="btn-paint-range"]');
      expect(paintRangeBtn.attributes("aria-pressed")).toBe("false");
      await paintRangeBtn.trigger("click");
      expect(paintRangeBtn.attributes("aria-pressed")).toBe("true");
      expect(toggleCells[0].attributes("style")).toContain(
        "touch-action: none"
      );

      // Two-tap multi-cell range selection (0,0) -> (1,1) = 4 cells
      await toggleCells[0].trigger("click");
      await toggleCells[3].trigger("click");
      expect(wrapper.text()).toContain("4 Cells Selected");
    });
  });

  describe("BodyMapWidget.vue Finite Keyboard & Preset Pinning", () => {
    it("emits finite bounded [0, 100] coordinates on Enter and arrow nudge without NaN", async () => {
      const wrapper = mount(BodyMapWidget, {
        props: { modelValue: [] },
      });

      const canvas = wrapper.find('[data-testid="body-map-canvas"]');
      await canvas.trigger("keydown", { key: "Enter" });
      const firstEmit = wrapper.emitted("update:modelValue")?.[0]?.[0];
      expect(firstEmit).toEqual([{ x: 50, y: 40 }]);
      expect(Number.isFinite(firstEmit[0].x)).toBe(true);
      expect(Number.isFinite(firstEmit[0].y)).toBe(true);

      await canvas.trigger("keydown", { key: "ArrowRight" });
      await canvas.trigger("keydown", { key: "ArrowDown" });
      await canvas.trigger("keydown", { key: " " });
      const secondEmit = wrapper.emitted("update:modelValue")?.[1]?.[0];
      expect(secondEmit[1]).toEqual({ x: 55, y: 45 });

      const regionBtns = wrapper.findAll(".region-preset-btn");
      expect(regionBtns.length).toBeGreaterThanOrEqual(4);
      await regionBtns[0].trigger("click");
      const thirdEmit = wrapper.emitted("update:modelValue")?.[2]?.[0];
      expect(thirdEmit[2]).toMatchObject({
        x: 50,
        y: 14,
        region: "Head / Neck",
      });
    });
  });

  describe("OncologyCalipers.vue Non-Drag Crosshair Placement & 1 mm Nudge", () => {
    it("emits placeAtCrosshair and 1 mm calibrated endpoint nudges", async () => {
      const mockAnnotations = [
        {
          id: "ann-1",
          lesion_id: "TL1",
          lesion_type: "TARGET",
          organ_site: "LIVER",
          timepoint: "BASELINE",
          measurement_type: "MANUAL",
          longest_diameter_mm: 24.0,
          short_axis_mm: null,
          slice_index: 24,
          start_x: 150,
          start_y: 190,
          end_x: 182,
          end_y: 190,
        },
      ];
      const wrapper = mount(OncologyCalipers, {
        props: {
          annotations: mockAnnotations,
          crosshair: { x: 190, y: 190, axialSlice: 24 },
        },
      });

      await wrapper
        .find('[data-testid="btn-place-at-crosshair"]')
        .trigger("click");
      expect(wrapper.emitted("placeAtCrosshair")?.[0]?.[0]).toMatchObject({
        lesion_id: "TL1",
        lesion_type: "TARGET",
        organ_site: "LIVER",
        plane: "AXIAL",
      });

      await wrapper.find('[data-testid="btn-nudge-right"]').trigger("click");
      const updated = wrapper.emitted("annotationUpdated")?.[0]?.[0];
      expect(updated.id).toBe("ann-1");
      expect(updated.longest_diameter_mm).toBe(25);
    });
  });

  describe("MediaPreviewModal.vue Image Routing via MediaPlayer", () => {
    it("renders shared MediaPlayer with four-way vector pan controls for image/* records", async () => {
      const wrapper = mount(MediaPreviewModal, {
        props: {
          fileRecord: {
            id: "file-img-1",
            filename: "Subject_101_Baseline_Echocardiogram.png",
            mime_type: "image/png",
            download_url: "data:image/png;base64,iVBORw0KGgo=",
            size_bytes: 102400,
            study_id: "STUDY-101",
          },
        },
      });

      expect(wrapper.find(".clinical-media-player").exists()).toBe(true);
      await wrapper.find('[aria-label="Zoom In"]').trigger("click");
      const panRightBtn = wrapper.find('[data-testid="pan-right-btn"]');
      expect(panRightBtn.exists()).toBe(true);
      expect(panRightBtn.attributes("disabled")).toBeUndefined();
    });
  });

  describe("Overlay Drawers CSS Constraints", () => {
    it("TicketDetailDrawer contains backdrop and panel when isOpen is true", () => {
      const mockTicket = {
        id: "TICK-001",
        title: "Discrepancy in VS",
        severity: "major",
        status: "open",
        created_at: new Date().toISOString(),
      };
      const wrapper = mount(TicketDetailDrawer, {
        props: { isOpen: true, ticket: mockTicket },
      });

      const backdrop = wrapper.find(".drawer-backdrop");
      expect(backdrop.exists()).toBe(true);

      const panel = wrapper.find(".drawer-panel");
      expect(panel.exists()).toBe(true);
    });

    it("ShareDrawer contains overlay and drawer container when isOpen is true", () => {
      const wrapper = mount(ShareDrawer, {
        props: {
          isOpen: true,
          artifact: { id: "ART-1", filename: "Protocol.pdf" },
        },
      });

      expect(wrapper.find(".share-drawer-overlay").exists()).toBe(true);
      expect(wrapper.find(".share-drawer").exists()).toBe(true);
    });

    it("EhrReconciliationDrawer contains backdrop and drawer when isOpen is true", () => {
      const wrapper = mount(EhrReconciliationDrawer, {
        props: { isOpen: true },
      });

      expect(wrapper.find(".drawer-backdrop").exists()).toBe(true);
      expect(wrapper.find(".ehr-reconciliation-drawer").exists()).toBe(true);
    });
  });
});
