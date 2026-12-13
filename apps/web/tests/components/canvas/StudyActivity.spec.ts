import { describe, expect, it, vi, beforeEach } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import StudyActivity from "../../../src/components/canvas/StudyActivity.vue";
import { kernelApi } from "../../../src/api/kernelApi";

vi.mock("../../../src/composables/useScopedNavigation", () => ({
  useScopedNavigation: () => ({
    route: { value: { query: {} } },
    scopedStudyLocation: (params: Record<string, unknown>) => ({
      path: "/studies/CAD-101",
      query: params,
    }),
  }),
}));

vi.mock("../../../src/canvas/nodeResolver", () => ({
  ensureNodesResolved: vi.fn(),
  formatMaskedNode: (kind: string) => `Hidden ${kind}`,
  seedResolvedNodes: vi.fn(),
}));

describe("StudyActivity temporal integrity (WORK-NFR-713)", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it("renders both clinical occurrence time (Occurred) and system receipt time (Recorded) with explicit IANA timezone", async () => {
    vi.spyOn(kernelApi, "activity").mockResolvedValue({
      entries: [
        {
          event_id: "evt-1",
          family: "Evidence",
          type: "ObservationRecorded",
          subject: "observation:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d70",
          subject_kind: "observation",
          actor_id: "crc.site1",
          occurred_valid: "2026-03-14T08:00:00Z",
          recorded: "2026-03-14T14:15:00Z",
          mask: null,
        },
      ],
      next: null,
      nodes: {},
    } as never);

    const wrapper = mount(StudyActivity, {
      props: { studyCode: "CAD-101" },
      global: {
        stubs: {
          NodeRefChip: { template: '<span class="node-ref-stub" />' },
          SupportDetails: { template: '<span class="support-stub" />' },
        },
      },
    });

    await flushPromises();

    const text = wrapper.text();
    expect(text).toContain("Occurred:");
    expect(text).toContain("Recorded:");

    const occurred = wrapper.find(
      '[data-testid="clinical-timestamp-occurred"]'
    );
    const recorded = wrapper.find(
      '[data-testid="clinical-timestamp-recorded"]'
    );
    expect(occurred.exists()).toBe(true);
    expect(recorded.exists()).toBe(true);
    expect(occurred.attributes("datetime")).toBe("2026-03-14T08:00:00Z");
    expect(recorded.attributes("datetime")).toBe("2026-03-14T14:15:00Z");
    expect(occurred.text()).toMatch(/(UTC|[A-Za-z]+\/[A-Za-z_]+)/);
    expect(recorded.text()).toMatch(/(UTC|[A-Za-z]+\/[A-Za-z_]+)/);
  });
});
