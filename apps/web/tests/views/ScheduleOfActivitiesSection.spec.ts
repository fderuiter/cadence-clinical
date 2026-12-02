import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { mount, flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { executionApi } from "../../src/api/executionApi";
import { kernelApi } from "../../src/api/kernelApi";
import { kernelGovernanceApi } from "../../src/api/kernelGovernanceApi";
import { useAuthStore } from "../../src/stores/auth";
import { closeEntityPeekDrawer } from "../../src/composables/useEntityPeekDrawer";
import StudyCanvasView from "../../src/views/StudyCanvasView.vue";

vi.mock("../../src/api/executionApi", () => ({
  executionApi: {
    listSubjects: vi.fn(),
    getSubjectCounts: vi.fn(),
    getSiteComplianceStatus: vi.fn(),
    activateSite: vi.fn(),
  },
}));

vi.mock("../../src/api/kernelApi", async (importOriginal) => {
  const actual =
    await importOriginal<typeof import("../../src/api/kernelApi")>();
  return {
    ...actual,
    kernelApi: {
      ...actual.kernelApi,
      listProposals: vi.fn(async () => []),
      search: vi.fn(),
      listProtocolVersions: vi.fn(),
      getProtocolVersion: vi.fn(),
      getScheduleOfActivities: vi.fn(),
      getProtocolDesignSummary: vi.fn(async () => null),
      listProtocolTemplates: vi.fn(async () => []),
      getCommands: vi.fn(async () => []),
      getNode: vi.fn(),
      trace: vi.fn(),
      dependents: vi.fn(),
      amendmentImpact: vi.fn(),
      simulate: vi.fn(),
    },
  };
});

vi.mock("../../src/api/kernelGovernanceApi", async (importOriginal) => {
  const actual =
    await importOriginal<typeof import("../../src/api/kernelGovernanceApi")>();
  return {
    ...actual,
    kernelGovernanceApi: {
      ...actual.kernelGovernanceApi,
      listStudyArtifacts: vi.fn(async () => []),
      listStudyEffectivities: vi.fn(async () => []),
      listStudySites: vi.fn(async () => []),
      getProtocolApprovalReadiness: vi.fn(),
    },
  };
});

const STUDY_REF = "study:0192f3c4-5e6a-7b8c-9d0e-0000000000a1@1";
const V1_REF = "protocol_version:0192f3c4-5e6a-7b8c-9d0e-0000000000b1@2";
const V2_DRAFT_REF = "protocol_version:0192f3c4-5e6a-7b8c-9d0e-0000000000b2@1";
const EPOCH_SCREEN_EL =
  "protocol_element:0192f3c4-5e6a-7b8c-9d0e-000000001001@1";
const VISIT_SCREEN_EL =
  "protocol_element:0192f3c4-5e6a-7b8c-9d0e-000000001011@1";
const FORM_VS_EL = "protocol_element:0192f3c4-5e6a-7b8c-9d0e-000000001021@1";
const FORM_VS_SNAP =
  "form_version_snapshot:0192f3c4-5e6a-7b8c-9d0e-000000002021@1";
const CONCEPT_SYSBP = "concept:0192f3c4-5e6a-7b8c-9d0e-000000003001@1";

const V1 = {
  ref: V1_REF,
  study: STUDY_REF,
  number: 1,
  parent_version: null,
  status: "Approved",
  content_hash: "sha256:v1-frozen",
  amendment_intent: null,
  approval_attestation: "attestation:0192f3c4-5e6a-7b8c-9d0e-000000004001",
  withdrawal_reason: null,
  mask: null,
};

const V2_DRAFT = {
  ref: V2_DRAFT_REF,
  study: STUDY_REF,
  number: 2,
  parent_version: "protocol_version:0192f3c4-5e6a-7b8c-9d0e-0000000000b1",
  status: "Draft",
  content_hash: null,
  amendment_intent: "Add Week 4 home telehealth check",
  approval_attestation: null,
  withdrawal_reason: null,
  mask: null,
};

const SOA_GOVERNED = {
  version: V1_REF,
  title: "CAD-101 Schedule of Activities",
  content_hash: "sha256:v1-frozen",
  hash: "sha256:v1-matrix",
  epochs: [
    {
      epoch_id: "epoch.screening",
      name: "Screening",
      order: 1,
      first_column: 0,
      column_count: 1,
      protocol_element: EPOCH_SCREEN_EL,
    },
    {
      epoch_id: "epoch.followup",
      name: "Follow-up",
      order: 2,
      first_column: 1,
      column_count: 1,
      protocol_element: null,
    },
  ],
  columns: [
    {
      activity_id: "visit.screening",
      name: "Screening Visit",
      epoch_id: "epoch.screening",
      study_day: -7,
      window_before: 7,
      window_after: 0,
      locations: ["Clinic"],
      repeating: false,
      footnotes: [1],
      protocol_element: VISIT_SCREEN_EL,
    },
    {
      activity_id: "visit.telehealth",
      name: "Unscheduled Safety Call",
      epoch_id: "epoch.followup",
      study_day: null,
      window_before: 0,
      window_after: 0,
      locations: ["Telehealth / Home"],
      repeating: true,
      footnotes: [],
      protocol_element: null,
    },
  ],
  rows: [
    {
      collection_spec_id: "FORM-VS",
      name: "Vital Signs",
      item_ids: ["ITEM-SYSBP"],
      repeating: false,
      frequency: 1,
      concepts: [CONCEPT_SYSBP],
      columns: [0],
      footnotes: [1],
      protocol_element: FORM_VS_EL,
      form_version_snapshot: FORM_VS_SNAP,
    },
  ],
  footnotes: [
    {
      number: 1,
      kind: "Clinical",
      text: "Supine blood pressure after 5 minutes rest.",
      applies_to: ["visit.screening", "FORM-VS"],
    },
  ],
};

const SOA_UNGOVERNED_DRAFT = {
  ...SOA_GOVERNED,
  version: V2_DRAFT_REF,
  content_hash: null,
  hash: "sha256:v2-draft-matrix",
  epochs: [
    {
      epoch_id: "epoch.screening",
      name: "Screening",
      order: 1,
      first_column: 0,
      column_count: 1,
      protocol_element: null,
    },
  ],
  columns: [
    {
      activity_id: "visit.screening",
      name: "Screening Visit",
      epoch_id: "epoch.screening",
      study_day: -7,
      window_before: 7,
      window_after: 0,
      locations: ["Clinic"],
      repeating: false,
      footnotes: [],
      protocol_element: null,
    },
  ],
  rows: [
    {
      collection_spec_id: "FORM-VS",
      name: "Vital Signs",
      item_ids: ["ITEM-SYSBP"],
      repeating: false,
      frequency: 1,
      concepts: [CONCEPT_SYSBP],
      columns: [0],
      footnotes: [],
      protocol_element: null,
      form_version_snapshot: null,
    },
  ],
  footnotes: [],
};

describe("Design stage & Schedule of Activities matrix (ADR-2540)", () => {
  let pinia: ReturnType<typeof createPinia>;
  let router: ReturnType<typeof createRouter>;
  let wrapper: ReturnType<typeof mount> | undefined;

  beforeEach(() => {
    pinia = createPinia();
    setActivePinia(pinia);
    const auth = useAuthStore();
    auth.isAuthenticated = true;
    auth.rawRoles = ["Sponsor Designer"];

    router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: "/studies/:studyCode?",
          name: "study",
          component: StudyCanvasView,
          meta: { layout: "canvas" },
        },
        { path: "/ecrf", name: "ecrf", component: { template: "<div />" } },
      ],
    });

    vi.mocked(executionApi.listSubjects).mockResolvedValue({
      items: [],
      total: 0,
      limit: 50,
      offset: 0,
    });
    vi.mocked(executionApi.getSubjectCounts).mockResolvedValue({
      total: 0,
      counts: {},
    });
    vi.mocked(kernelApi.search).mockResolvedValue([
      {
        ref: STUDY_REF,
        kind: "study",
        title: "Cadence 101",
        code: "CAD-101",
        detail: null,
        exact_code: true,
        rank: 1,
      },
    ]);
    vi.mocked(kernelApi.listProtocolVersions).mockResolvedValue([V2_DRAFT, V1]);
    vi.mocked(kernelApi.getProtocolVersion).mockImplementation(async (ref) =>
      String(ref).includes("0000000000b2") ? V2_DRAFT : V1
    );
    vi.mocked(kernelApi.getScheduleOfActivities).mockImplementation(
      async (versionRef) =>
        String(versionRef).includes("0000000000b2")
          ? SOA_UNGOVERNED_DRAFT
          : SOA_GOVERNED
    );
    vi.mocked(kernelApi.getNode).mockImplementation(async (ref) => {
      if (String(ref).startsWith("concept:")) {
        return {
          ref: CONCEPT_SYSBP,
          kind: "concept",
          code: "SYSBP",
          title: "Systolic Blood Pressure",
          status: "Active",
          mask: null,
        };
      }
      if (String(ref).startsWith("protocol_element:")) {
        return {
          ref: String(ref),
          kind: "protocol_element",
          code: "FORM-VS",
          title: "Vital Signs",
          status: "Governed",
          mask: null,
        };
      }
      if (String(ref).startsWith("form_version_snapshot:")) {
        return {
          ref: FORM_VS_SNAP,
          kind: "form_version_snapshot",
          code: "FORM-VS",
          title: "Vital Signs form",
          status: "Frozen",
          mask: null,
        };
      }
      return {
        ref: String(ref),
        kind: "protocol_version",
        code: "v1",
        title: "Version 1",
        status: "Approved",
        mask: null,
      };
    });
  });

  afterEach(() => {
    closeEntityPeekDrawer();
    wrapper?.unmount();
    wrapper = undefined;
    vi.restoreAllMocks();
  });

  async function open(path: string) {
    await router.push(path);
    await router.isReady();
    wrapper = mount(
      { template: "<router-view />" },
      { global: { plugins: [pinia, router] }, attachTo: document.body }
    );
    await flushPromises();
  }

  it("lists Protocol versions and Schedule of activities on ?stage=design without rendering #stage-empty", async () => {
    await open("/studies/CAD-101?stage=design");

    expect(wrapper!.find("#nav-protocol-versions").exists()).toBe(true);
    expect(wrapper!.find("#nav-schedule-of-activities").exists()).toBe(true);
    expect(wrapper!.find("#stage-empty").exists()).toBe(false);
  });

  it("renders SoA epochs, visit windows, locations, CollectionSpec rows, concepts, footnotes, and phone cards, and focuses protocol_element or protocol_version on cell click", async () => {
    await open("/studies/CAD-101?stage=design&section=schedule-of-activities");

    await vi.waitFor(() => {
      expect(wrapper!.find("#soa-matrix-table").exists()).toBe(true);
    });

    const tableText = wrapper!.find("#soa-matrix-table").text();
    expect(tableText).toContain("Screening");
    expect(tableText).toContain("Follow-up");
    expect(tableText).toContain("Screening Visit");
    expect(tableText).toContain("Day -7 (-7/+0d)");
    expect(tableText).toContain("Clinic");
    expect(tableText).toContain("Event-driven");
    expect(tableText).toContain("Telehealth / Home");
    expect(tableText).toContain("Repeating");
    expect(tableText).toContain("Vital Signs");
    expect(tableText).toContain("FORM-VS");
    expect(tableText).toContain("Systolic Blood Pressure");

    // Footnotes and responsive mobile cards are rendered from the same matrix payload
    expect(wrapper!.find("#soa-footnotes").text()).toContain(
      "Supine blood pressure after 5 minutes rest."
    );
    expect(wrapper!.find("#soa-mobile-cards").exists()).toBe(true);
    expect(wrapper!.find("#soa-mobile-cards").text()).toContain(
      "Screening Visit"
    );

    // Clicking a governed matrix cell focuses the inspector on its protocol_element NodeRef
    await wrapper!.find("#soa-cell-FORM-VS-visit\\.screening").trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.node).toBe(FORM_VS_EL);
    expect(wrapper!.find("#canvas-inspector-title").text()).toContain(
      "Vital Signs"
    );

    // Selecting ungoverned Draft Version 2 renders Amends parent chip and falls back to protocol_version on cell click
    await wrapper!.find("#soa-version-select").setValue(V2_DRAFT_REF);
    await router.isReady();
    await flushPromises();

    expect(wrapper!.find(".soa-parent-chip").text()).toContain("Amends:");
    expect(router.currentRoute.value.query.node).toBe(V2_DRAFT_REF);

    await wrapper!.find("#soa-cell-FORM-VS-visit\\.screening").trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.node).toBe(V2_DRAFT_REF);
    expect(router.currentRoute.value.query.version).toBe(V2_DRAFT_REF);
    expect(router.currentRoute.value.query.visit).toBe("visit.screening");
    expect(router.currentRoute.value.query.spec).toBe("FORM-VS");
  });

  it("preserves Draft Version 3 across Protocol versions, navigator switches, Design schedule links, child selections, and reloads", async () => {
    const V3_DRAFT_REF =
      "protocol_version:0192f3c4-5e6a-7b8c-9d0e-0000000000b3@1";
    const V3_DRAFT = {
      ref: V3_DRAFT_REF,
      study: STUDY_REF,
      number: 3,
      parent_version: "protocol_version:0192f3c4-5e6a-7b8c-9d0e-0000000000b1",
      status: "Draft",
      content_hash: null,
      amendment_intent: "Forked Draft Version 3 with Week 4 home vitals",
      approval_attestation: null,
      withdrawal_reason: null,
      mask: null,
    };
    const SOA_V3_DRAFT = {
      ...SOA_UNGOVERNED_DRAFT,
      version: V3_DRAFT_REF,
      footnotes: [
        {
          number: 1,
          kind: "Clinical",
          text: "Seated blood pressure after 5 minutes rest.",
          applies_to: ["visit.screening", "FORM-VS"],
        },
      ],
      columns: [
        {
          ...SOA_UNGOVERNED_DRAFT.columns[0],
          footnotes: [1],
        },
      ],
      rows: [
        {
          ...SOA_UNGOVERNED_DRAFT.rows[0],
          footnotes: [1],
        },
      ],
    };

    vi.mocked(kernelApi.listProtocolVersions).mockResolvedValue([V3_DRAFT, V1]);
    vi.mocked(kernelApi.getProtocolVersion).mockImplementation(async (ref) =>
      String(ref).includes("0000000000b3") ? V3_DRAFT : V1
    );
    vi.mocked(kernelApi.getScheduleOfActivities).mockImplementation(
      async (versionRef) =>
        String(versionRef).includes("0000000000b3")
          ? SOA_V3_DRAFT
          : SOA_GOVERNED
    );
    vi.mocked(kernelApi.getProtocolDesignSummary).mockImplementation(
      async (versionRef) =>
        String(versionRef).includes("0000000000b3")
          ? ({
              version: V3_DRAFT,
              title: "Protocol Version 3 Amendment Draft",
              form_count: 1,
              item_count: 2,
              forms: [
                {
                  id: "FORM-VS",
                  name: "Vital Signs",
                  items: [
                    { oid: "SYSBP", prompt: "Systolic BP", concept: "SYSBP" },
                    { oid: "DIABP", prompt: "Diastolic BP", concept: "DIABP" },
                  ],
                },
              ],
              import_notes: [{ code: "USDM-1", message: "Mapped Week 4 VS" }],
              amendment: {
                intent: V3_DRAFT.amendment_intent,
                rationale: "Reduce clinic travel",
                classification: "Substantial",
                transition_policy: "RequiresReconsent",
                summary_of_changes: "Added Week 4 home vitals check.",
                impacted_elements: ["FORM-VS"],
              },
            } as never)
          : (null as never)
    );
    vi.mocked(kernelApi.amendmentImpact).mockResolvedValue({
      version: V3_DRAFT_REF,
      parent_version: V1_REF,
      amended: V3_DRAFT_REF,
      parent: V1_REF,
      changed_elements: [],
      elements: [],
      schedule: {
        changes_schedule: true,
        changes_eligibility: false,
        undeclared: [],
        directives: [],
      },
      dependents: {
        start: V1_REF,
        depth: 4,
        valid_at: "2026-11-30T00:00:00Z",
        known_at: "2026-11-30T00:00:00Z",
        groups: [],
        total: 0,
        truncated: false,
      },
    } as never);

    // Default order is unified: both Protocol versions and SoA default to Approved V1 until Draft V3 is selected.
    await open("/studies/CAD-101?stage=design&section=protocol-versions");
    await vi.waitFor(() => {
      expect(wrapper!.find("#protocol-version-1").exists()).toBe(true);
    });
    expect(
      wrapper!.find("#protocol-version-1").attributes("aria-pressed")
    ).toBe("true");

    // Select Draft Version 3 in Protocol versions
    await wrapper!.find("#protocol-version-3").trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.version).toBe(V3_DRAFT_REF);
    expect(wrapper!.find("#btn-open-version-soa").attributes("href")).toContain(
      `version=${V3_DRAFT_REF}`
    );
    expect(wrapper!.find("#inspector-open-soa").attributes("href")).toContain(
      `version=${V3_DRAFT_REF}`
    );

    // Impact tab also exposes Schedule of activities link for the amended version
    await wrapper!.find("#verb-impact").trigger("click");
    await flushPromises();
    expect(
      wrapper!.find("#kernel-amendment-open-soa").attributes("href")
    ).toContain(`version=${V3_DRAFT_REF}`);

    // Switch via Navigator #nav-schedule-of-activities -> retains version=V3_DRAFT_REF
    await wrapper!.find("#nav-schedule-of-activities").trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.version).toBe(V3_DRAFT_REF);
    const selectEl = wrapper!.find("#soa-version-select")
      .element as HTMLSelectElement;
    expect(selectEl.value).toBe(V3_DRAFT_REF);

    // Column click sets ?visit= while retaining ?version=
    await wrapper!.find("#soa-col-visit\\.screening").trigger("click");
    await router.isReady();
    await flushPromises();
    expect(router.currentRoute.value.query).toMatchObject({
      version: V3_DRAFT_REF,
      visit: "visit.screening",
    });
    expect(router.currentRoute.value.query.spec).toBeUndefined();

    // Row click sets ?spec= while retaining ?version=
    await wrapper!.find("#soa-row-btn-FORM-VS").trigger("click");
    await router.isReady();
    await flushPromises();
    expect(router.currentRoute.value.query).toMatchObject({
      version: V3_DRAFT_REF,
      spec: "FORM-VS",
    });
    expect(router.currentRoute.value.query.visit).toBeUndefined();

    // Cell click sets both ?visit= and ?spec= while retaining ?version=
    await wrapper!.find("#soa-cell-FORM-VS-visit\\.screening").trigger("click");
    await router.isReady();
    await flushPromises();
    expect(router.currentRoute.value.query).toMatchObject({
      version: V3_DRAFT_REF,
      node: V3_DRAFT_REF,
      visit: "visit.screening",
      spec: "FORM-VS",
    });

    // Concept chip click updates ?node=concept:... while keeping ?version=
    const conceptChip = wrapper!
      .findAll("#soa-row-FORM-VS .node-ref-chip")
      .find((el) => el.text().includes("Systolic"));
    expect(conceptChip).toBeDefined();
    await conceptChip!.trigger("click");
    await router.isReady();
    await flushPromises();
    expect(router.currentRoute.value.query.version).toBe(V3_DRAFT_REF);
    expect(router.currentRoute.value.query.node).toBe(CONCEPT_SYSBP);
    expect(router.currentRoute.value.query.spec).toBe("FORM-VS");

    // Simulate a full browser reload on the cell + concept URL
    const reloadUrl = `/studies/CAD-101?stage=design&section=schedule-of-activities&version=${encodeURIComponent(
      V3_DRAFT_REF
    )}&node=${encodeURIComponent(
      CONCEPT_SYSBP
    )}&visit=visit.screening&spec=FORM-VS`;
    wrapper!.unmount();
    wrapper = undefined;
    await open(reloadUrl);
    await vi.waitFor(() => {
      expect(wrapper!.find("#soa-version-select").exists()).toBe(true);
    });

    expect(
      (wrapper!.find("#soa-version-select").element as HTMLSelectElement).value
    ).toBe(V3_DRAFT_REF);
    expect(wrapper!.find("#inspector-soa-context").exists()).toBe(true);
    expect(wrapper!.find("#inspector-soa-status").text()).toBe("Scheduled");
    expect(wrapper!.find("#inspector-soa-window").text()).toContain(
      "Day -7 (-7/+0d)"
    );
    expect(wrapper!.find("#inspector-soa-locations").text()).toContain(
      "Clinic"
    );
    expect(wrapper!.find("#inspector-soa-footnotes").text()).toContain(
      "Seated blood pressure after 5 minutes rest."
    );
    expect(wrapper!.find("#inspector-soa-draft-summary").text()).toContain(
      "Added Week 4 home vitals check."
    );
  });

  it("opens parent ProtocolVersion in EntityPeekDrawerHost when clicking .soa-parent-chip without changing the active matrix until switched", async () => {
    await open(
      `/studies/CAD-101?stage=design&section=schedule-of-activities&version=${encodeURIComponent(
        V2_DRAFT_REF
      )}&node=${encodeURIComponent(V2_DRAFT_REF)}`
    );

    await vi.waitFor(() => {
      expect(wrapper!.find(".soa-parent-chip").exists()).toBe(true);
    });

    await wrapper!.find(".soa-parent-chip").trigger("click");
    await flushPromises();

    await vi.waitFor(() => {
      expect(
        document.body.querySelector('[data-testid="entity-peek-drawer"]')
      ).not.toBeNull();
    });

    // Active SoA matrix remains on Draft Version 2
    expect(
      (wrapper!.find("#soa-version-select").element as HTMLSelectElement).value
    ).toBe(V2_DRAFT_REF);
    expect(router.currentRoute.value.query.version).toBe(V2_DRAFT_REF);

    const switchLink = document.body.querySelector(
      '[data-testid="entity-peek-switch-version"]'
    ) as HTMLAnchorElement | null;
    expect(switchLink).not.toBeNull();
    expect(switchLink!.getAttribute("href")).toContain(
      "version=protocol_version:0192f3c4-5e6a-7b8c-9d0e-0000000000b1"
    );

    // Explicit switch action navigates to Version 1
    switchLink!.click();
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.version).toContain(
      "protocol_version:0192f3c4-5e6a-7b8c-9d0e-0000000000b1"
    );
    expect(
      (wrapper!.find("#soa-version-select").element as HTMLSelectElement).value
    ).toBe(V1_REF);
  });

  it("withholds the previous version matrix and inspector schedule context while a switched protocol version schedule is loading", async () => {
    const SOA_V2_DISTINCT = {
      ...SOA_UNGOVERNED_DRAFT,
      version: V2_DRAFT_REF,
      columns: [
        {
          ...SOA_UNGOVERNED_DRAFT.columns[0],
          footnotes: [1],
        },
      ],
      rows: [
        {
          ...SOA_UNGOVERNED_DRAFT.rows[0],
          footnotes: [1],
        },
      ],
      footnotes: [
        {
          number: 1,
          kind: "Clinical",
          text: "Draft v2 standing blood pressure check.",
          applies_to: ["visit.screening", "FORM-VS"],
        },
      ],
    };

    await open(
      `/studies/CAD-101?stage=design&section=schedule-of-activities&version=${encodeURIComponent(
        V1_REF
      )}&node=${encodeURIComponent(
        FORM_VS_EL
      )}&visit=visit.screening&spec=FORM-VS`
    );

    await vi.waitFor(() => {
      expect(wrapper!.find("#soa-matrix-table").exists()).toBe(true);
      expect(wrapper!.find("#inspector-soa-context").exists()).toBe(true);
    });
    expect(wrapper!.find(".inspector-kind").text()).toContain(
      "Version 1 (Approved)"
    );
    expect(wrapper!.find("#inspector-soa-footnotes").text()).toContain(
      "Supine blood pressure after 5 minutes rest."
    );

    // Defer V2 schedule resolution and switch versions while keeping cell visit/spec query params
    let resolveV2Schedule!: (matrix: typeof SOA_V2_DISTINCT) => void;
    const v2SchedulePromise = new Promise<typeof SOA_V2_DISTINCT>((resolve) => {
      resolveV2Schedule = resolve;
    });
    vi.mocked(kernelApi.getScheduleOfActivities).mockImplementation(
      (versionRef) =>
        String(versionRef).includes("0000000000b2")
          ? v2SchedulePromise
          : Promise.resolve(SOA_GOVERNED)
    );

    await router.push(
      `/studies/CAD-101?stage=design&section=schedule-of-activities&version=${encodeURIComponent(
        V2_DRAFT_REF
      )}&node=${encodeURIComponent(
        V2_DRAFT_REF
      )}&visit=visit.screening&spec=FORM-VS`
    );
    await flushPromises();

    // During the loading interval, V1's matrix and V1's inspector schedule evidence must be withheld
    expect(wrapper!.find("#soa-status").text()).toContain(
      "Loading schedule of activities…"
    );
    expect(wrapper!.find("#soa-matrix-table").exists()).toBe(false);
    expect(wrapper!.find("#soa-hashes").exists()).toBe(false);
    expect(wrapper!.find("#inspector-soa-context").exists()).toBe(false);
    expect(wrapper!.find("#canvas-inspector").text()).not.toContain(
      "Supine blood pressure after 5 minutes rest."
    );
    expect(wrapper!.find("#inspector-version-status").text()).toBe("Draft");

    // Once V2's schedule resolves, both the matrix and inspector reflect V2's paired schedule
    resolveV2Schedule(SOA_V2_DISTINCT);
    await flushPromises();

    expect(wrapper!.find("#soa-matrix-table").exists()).toBe(true);
    expect(wrapper!.find("#inspector-soa-context").exists()).toBe(true);
    expect(wrapper!.find(".inspector-kind").text()).toContain(
      "Version 2 (Draft)"
    );
    expect(wrapper!.find("#inspector-soa-governance").text()).toBe(
      "Draft (ungoverned preview)"
    );
    expect(wrapper!.find("#inspector-soa-footnotes").text()).toContain(
      "Draft v2 standing blood pressure check."
    );
    expect(wrapper!.find("#inspector-soa-footnotes").text()).not.toContain(
      "Supine blood pressure after 5 minutes rest."
    );

    // Switching back via #soa-version-select also withholds V2's matrix until V1 resolves
    let resolveV1Schedule!: (matrix: typeof SOA_GOVERNED) => void;
    const v1SchedulePromise = new Promise<typeof SOA_GOVERNED>((resolve) => {
      resolveV1Schedule = resolve;
    });
    vi.mocked(kernelApi.getScheduleOfActivities).mockImplementation(
      (versionRef) =>
        String(versionRef).includes("0000000000b1")
          ? v1SchedulePromise
          : Promise.resolve(SOA_V2_DISTINCT)
    );

    await wrapper!.find("#soa-version-select").setValue(V1_REF);
    await flushPromises();

    expect(wrapper!.find("#soa-matrix-table").exists()).toBe(false);
    expect(wrapper!.find("#inspector-soa-context").exists()).toBe(false);
    expect(wrapper!.find("#canvas-inspector").text()).not.toContain(
      "Draft v2 standing blood pressure check."
    );

    resolveV1Schedule(SOA_GOVERNED);
    await flushPromises();

    expect(wrapper!.find("#soa-matrix-table").exists()).toBe(true);
    expect(wrapper!.find("#soa-footnotes").text()).toContain(
      "Supine blood pressure after 5 minutes rest."
    );
  });

  it("shows ClinicalPopover on cell hover/focus with Escape dismissal, updates inspector on mobile card focus/click, and renders Conduct new-form links when ?participant= is scoped", async () => {
    const ENROLLMENT_REF = "enrollment:0192f3c4-5e6a-7b8c-9d0e-000000008001@1";
    vi.mocked(executionApi.listSubjects).mockResolvedValue({
      items: [
        {
          id: "0192f3c4-5e6a-7b8c-9d0e-000000008001",
          enrollment_id: "0192f3c4-5e6a-7b8c-9d0e-000000008001",
          enrollment_ref: ENROLLMENT_REF,
          subject_id: "SUBJ-1001",
          site_id: "SITE-101",
          status: "ON_STUDY",
        } as never,
      ],
      total: 1,
      limit: 50,
      offset: 0,
    });

    await open(
      `/studies/CAD-101?stage=design&section=schedule-of-activities&participant=${encodeURIComponent(
        ENROLLMENT_REF
      )}`
    );

    await vi.waitFor(() => {
      expect(wrapper!.find("#soa-matrix-table").exists()).toBe(true);
    });

    // Scheduled cell exposes keyboard-operable Conduct link with ?stage=conduct&participant=<ref>&form=new&spec=FORM-VS&visit=visit.screening
    const cellConductLink = wrapper!.find(
      "#soa-cell-conduct-FORM-VS-visit\\.screening"
    );
    expect(cellConductLink.exists()).toBe(true);
    const cellHref = cellConductLink.attributes("href") ?? "";
    expect(cellHref).toContain("stage=conduct");
    expect(cellHref).toContain(
      "participant=enrollment:0192f3c4-5e6a-7b8c-9d0e-000000008001"
    );
    expect(cellHref).toContain("form=new");
    expect(cellHref).toContain("spec=FORM-VS");
    expect(cellHref).toContain("visit=visit.screening");

    // Unscheduled cell has no Conduct new-form link
    expect(
      wrapper!.find("#soa-cell-conduct-FORM-VS-visit\\.telehealth").exists()
    ).toBe(false);

    // Focusing cell opens ClinicalPopover and populates #canvas-inspector, and Escape dismisses popover without stealing focus
    const cellBtn = wrapper!.find("#soa-cell-FORM-VS-visit\\.screening");
    (cellBtn.element as HTMLButtonElement).focus();
    await cellBtn.trigger("focusin");
    await flushPromises();

    await vi.waitFor(() => {
      expect(
        document.body.querySelector('[data-testid="soa-cell-popover"]')
      ).not.toBeNull();
    });
    expect(
      document.body.querySelector('[data-testid="soa-popover-conduct-link"]')
    ).not.toBeNull();
    expect(wrapper!.find("#inspector-soa-context").exists()).toBe(true);
    expect(
      wrapper!.find("#inspector-open-cell-form").attributes("href")
    ).toContain("form=new");

    window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape" }));
    await flushPromises();
    expect(
      document.body.querySelector('[data-testid="soa-cell-popover"]')
    ).toBeNull();

    // Mobile card focus/click at 390x844 also populates #canvas-inspector and exposes Conduct link
    const mobileConductLink = wrapper!.find(
      "#soa-mobile-conduct-FORM-VS-visit\\.screening"
    );
    expect(mobileConductLink.exists()).toBe(true);
    expect(mobileConductLink.attributes("href")).toContain("spec=FORM-VS");

    await wrapper!
      .find("#soa-mobile-cell-FORM-VS-visit\\.screening")
      .trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query).toMatchObject({
      visit: "visit.screening",
      spec: "FORM-VS",
    });
    expect(wrapper!.find("#inspector-soa-window").text()).toContain(
      "Day -7 (-7/+0d)"
    );
    expect(wrapper!.find("#inspector-soa-footnotes").text()).toContain(
      "Supine blood pressure after 5 minutes rest."
    );
  });

  it("aligns demo protocolDesign getScheduleOfActivities nullability for root drafts, forked drafts, and approved versions", async () => {
    const { createWebDemoStore } = await import("../../src/mocks/demoStore.js");
    const store = createWebDemoStore();

    // Approved v2 has both protocol_element and form_version_snapshot
    const approvedVersions = store.listProtocolVersions("CADENCE-101");
    const v2 = approvedVersions.find(
      (v: { status: string }) => v.status === "Approved"
    );
    const approvedSoa = store.getScheduleOfActivities(v2.ref);
    expect(approvedSoa.rows[0].protocol_element).toMatch(/^protocol_element:/);
    expect(approvedSoa.rows[0].form_version_snapshot).toMatch(
      /^form_version_snapshot:/
    );

    // Forked Draft v3 inherits ancestor protocol_element for baseline elements, resolves deterministic @3 draft protocol_element on newly added forms, and omits form_version_snapshot before approval
    const forkedRes = store.forkProtocolVersion(v2.ref, {
      intent: "Add home diary",
      rationale: "Patient burden",
      classification: "Minor",
      transition_policy: "Immediate",
      reason: "Fork v3 draft",
    });
    const v3Ref = forkedRes.data.ref;
    store.importProtocolDraft(
      "CADENCE-101",
      {
        templateIds: ["demographics"],
        replaceForms: false,
      },
      { reason: "Add DM form to v3 draft" }
    );
    const forkedSoa = store.getScheduleOfActivities(v3Ref);
    expect(forkedSoa.rows[0].protocol_element).toMatch(/^protocol_element:/);
    expect(forkedSoa.rows[0].form_version_snapshot).toBeNull();
    const addedRow = forkedSoa.rows.find(
      (r: { collection_spec_id: string }) => r.collection_spec_id === "DM"
    );
    expect(addedRow).toBeDefined();
    expect(addedRow.protocol_element).toMatch(
      /^protocol_element:00000000-0000-0000-0000-0000000069\d\d@3$/ // deid-ignore
    );
    expect(addedRow.form_version_snapshot).toBeNull();

    // Brand-new study root Draft v1 resolves deterministic @1 draft protocol_element refs while omitting sealed form_version_snapshot
    const sponsorRef = store.listOrganizations("Sponsor")[0].ref;
    const createdStudy = store.createStudy(
      {
        study_code: "CAD-ROOT-1",
        title: "Root Draft Study",
        phase: "Phase 2",
        sponsor_ref: sponsorRef,
      },
      { reason: "Create study" }
    );
    const rootImport = store.importProtocolDraft(
      createdStudy.data.ref,
      { templateIds: ["vital-signs"] },
      { reason: "Initial root draft import" }
    );
    const rootSoa = store.getScheduleOfActivities(rootImport.data.version.ref);
    expect(rootSoa.content_hash).toBeNull();
    expect(rootSoa.epochs[0].protocol_element).toMatch(
      /^protocol_element:.*@1$/
    );
    expect(rootSoa.columns[0].protocol_element).toMatch(
      /^protocol_element:.*@1$/
    );
    expect(rootSoa.rows[0].protocol_element).toMatch(/^protocol_element:.*@1$/);
    expect(rootSoa.rows[0].form_version_snapshot).toBeNull();
  });

  it("inspects parent Version 1 in #canvas-inspector when clicking Amends while keeping Version 2 open, with an explicit Switch workspace action", async () => {
    await open(
      `/studies/CAD-101?stage=design&section=schedule-of-activities&version=${encodeURIComponent(
        V2_DRAFT_REF
      )}&node=${encodeURIComponent(V2_DRAFT_REF)}`
    );

    await vi.waitFor(() => {
      expect(wrapper!.find("#soa-amends-chip").exists()).toBe(true);
    });

    await wrapper!.find("#soa-amends-chip").trigger("click");
    await router.isReady();
    await flushPromises();

    // Active SoA matrix stays locked to Draft Version 2 while inspector displays Version 1
    expect(router.currentRoute.value.query.version).toBe(V2_DRAFT_REF);
    expect(router.currentRoute.value.query.node).toBe(V1_REF);
    expect(
      (wrapper!.find("#soa-version-select").element as HTMLSelectElement).value
    ).toBe(V2_DRAFT_REF);
    expect(wrapper!.find("#canvas-inspector-title").text()).toBe("Version 1");
    expect(wrapper!.find("#inspector-version-status").text()).toBe("Approved");

    const switchBtn = wrapper!.find("#inspector-switch-version");
    expect(switchBtn.exists()).toBe(true);
    expect(switchBtn.text()).toBe("Switch workspace to Version 1");

    await switchBtn.trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.version).toContain(
      "protocol_version:0192f3c4-5e6a-7b8c-9d0e-0000000000b1"
    );
    expect(
      (wrapper!.find("#soa-version-select").element as HTMLSelectElement).value
    ).toBe(V1_REF);
    expect(wrapper!.find("#inspector-switch-version").exists()).toBe(false);
  });

  it("displays both visit and form details on cell click, toggles Trace and Impact between Collection form and Planned visit, and inspects draft elements on unapproved Version 1", async () => {
    vi.mocked(kernelApi.trace).mockImplementation(async (nodeRef) => ({
      start: String(nodeRef),
      direction: "backward",
      depth: 3,
      valid_at: "2026-11-30T00:00:00Z", // deid-ignore
      known_at: "2026-11-30T00:00:00Z", // deid-ignore
      nodes: [
        {
          handle: "n0",
          kind: "protocol_element",
          ref: String(nodeRef),
          mask: null,
          distance: 0,
        },
        {
          handle: "n1",
          kind: "protocol_element",
          ref: nodeRef === VISIT_SCREEN_EL ? EPOCH_SCREEN_EL : VISIT_SCREEN_EL,
          mask: null,
          distance: 1,
        },
      ],
      edges: [
        {
          from: "n0",
          to: "n1",
          kind: nodeRef === VISIT_SCREEN_EL ? "defined_by" : "required_by",
          activity: null,
          recorded_at: "2026-11-30T00:00:00Z", // deid-ignore
          valid_from: "2026-11-30T00:00:00Z", // deid-ignore
        },
      ],
      truncated: false,
    }));
    vi.mocked(kernelApi.dependents).mockImplementation(async (nodeRef) => ({
      start: String(nodeRef),
      depth: 3,
      valid_at: "2026-11-30T00:00:00Z", // deid-ignore
      known_at: "2026-11-30T00:00:00Z", // deid-ignore
      groups: [
        {
          kind: nodeRef === VISIT_SCREEN_EL ? "protocol_element" : "concept",
          count: 1,
          objects: [
            {
              handle: "d1",
              kind:
                nodeRef === VISIT_SCREEN_EL ? "protocol_element" : "concept",
              ref: nodeRef === VISIT_SCREEN_EL ? FORM_VS_EL : CONCEPT_SYSBP,
              mask: null,
              distance: 1,
            },
          ],
        },
      ],
      total: 1,
      truncated: false,
    }));

    // Test on an unapproved root Version 1 that resolves deterministic @1 draft protocol_element refs
    const V1_DRAFT_ROOT = {
      ...V1,
      ref: "protocol_version:0192f3c4-5e6a-7b8c-9d0e-0000000000b1@1",
      status: "Draft",
      content_hash: null,
      approval_attestation: null,
    };
    const SOA_V1_DRAFT_ROOT = {
      ...SOA_GOVERNED,
      version: V1_DRAFT_ROOT.ref,
      content_hash: null,
      rows: [
        {
          ...SOA_GOVERNED.rows[0],
          form_version_snapshot: null,
        },
      ],
    };
    vi.mocked(kernelApi.listProtocolVersions).mockResolvedValue([
      V1_DRAFT_ROOT,
    ]);
    vi.mocked(kernelApi.getProtocolVersion).mockResolvedValue(V1_DRAFT_ROOT);
    vi.mocked(kernelApi.getScheduleOfActivities).mockResolvedValue(
      SOA_V1_DRAFT_ROOT
    );

    await open("/studies/CAD-101?stage=design&section=schedule-of-activities");
    await vi.waitFor(() => {
      expect(wrapper!.find("#soa-matrix-table").exists()).toBe(true);
    });

    // Clicking column on unapproved v1 inspects draft visit protocol_element
    await wrapper!.find("#soa-col-visit\\.screening").trigger("click");
    await router.isReady();
    await flushPromises();
    expect(router.currentRoute.value.query.node).toBe(VISIT_SCREEN_EL);

    // Clicking row on unapproved v1 inspects draft form protocol_element
    await wrapper!.find("#soa-row-btn-FORM-VS").trigger("click");
    await router.isReady();
    await flushPromises();
    expect(router.currentRoute.value.query.node).toBe(FORM_VS_EL);

    // Clicking scheduled cell shows both visit and form details plus target toggle
    await wrapper!.find("#soa-cell-FORM-VS-visit\\.screening").trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.node).toBe(FORM_VS_EL);
    expect(wrapper!.find("#inspector-soa-visit").text()).toContain(
      "Screening Visit"
    );
    expect(wrapper!.find("#inspector-soa-window").text()).toContain(
      "Day -7 (-7/+0d)"
    );
    expect(wrapper!.find("#inspector-soa-visit-element").exists()).toBe(true);
    expect(wrapper!.find("#inspector-soa-form").text()).toContain(
      "Vital Signs"
    );
    expect(wrapper!.find("#inspector-soa-form-meta").text()).toContain(
      "1 item"
    );
    expect(wrapper!.find("#inspector-soa-form-element").exists()).toBe(true);
    expect(wrapper!.find("#inspector-cell-target-toggle").exists()).toBe(true);
    expect(
      wrapper!.find("#btn-cell-target-form").attributes("aria-pressed")
    ).toBe("true");
    expect(
      wrapper!.find("#btn-cell-target-visit").attributes("aria-pressed")
    ).toBe("false");

    // Trace defaults to Collection form element
    await wrapper!.find("#verb-trace").trigger("click");
    await flushPromises();
    expect(kernelApi.trace).toHaveBeenLastCalledWith(FORM_VS_EL);

    // Toggle target to Planned visit -> updates ?node=VISIT_SCREEN_EL and reloads Trace & Impact for visit
    await wrapper!.find("#btn-cell-target-visit").trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.node).toBe(VISIT_SCREEN_EL);
    expect(
      wrapper!.find("#btn-cell-target-visit").attributes("aria-pressed")
    ).toBe("true");

    await wrapper!.find("#verb-trace").trigger("click");
    await flushPromises();
    expect(kernelApi.trace).toHaveBeenLastCalledWith(VISIT_SCREEN_EL);

    await wrapper!.find("#verb-impact").trigger("click");
    await flushPromises();
    expect(kernelApi.dependents).toHaveBeenLastCalledWith(VISIT_SCREEN_EL);
    expect(kernelApi.amendmentImpact).not.toHaveBeenCalled();

    // Reloading shared URL restores Planned visit cell target
    const sharedCellUrl = router.currentRoute.value.fullPath;
    wrapper!.unmount();
    wrapper = undefined;
    await open(sharedCellUrl);
    await vi.waitFor(() => {
      expect(wrapper!.find("#inspector-cell-target-toggle").exists()).toBe(
        true
      );
    });
    expect(
      wrapper!.find("#btn-cell-target-visit").attributes("aria-pressed")
    ).toBe("true");
  });
});
