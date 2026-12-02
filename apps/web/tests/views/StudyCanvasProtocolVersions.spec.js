import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { mount, flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { executionApi } from "../../src/api/executionApi";
import { kernelApi } from "../../src/api/kernelApi";
import { kernelGovernanceApi } from "../../src/api/kernelGovernanceApi";
import { requestStepUpSignature } from "../../src/api/signatureVerification";
import { ApiError } from "../../src/api/client";
import { useAuthStore } from "../../src/stores/auth";
import { useStudyCanvasStore } from "../../src/stores/studyCanvas";
import StudyCanvasView from "../../src/views/StudyCanvasView.vue";

vi.mock("../../src/api/signatureVerification", () => ({
  requestStepUpSignature: vi.fn(),
}));

vi.mock("../../src/api/executionApi", () => ({
  executionApi: {
    listSubjects: vi.fn(),
    getSubjectCounts: vi.fn(),
    getSiteComplianceStatus: vi.fn(),
    activateSite: vi.fn(),
  },
}));

vi.mock("../../src/api/kernelApi", () => ({
  kernelApi: {
    listProposals: vi.fn(async () => []),
    search: vi.fn(),
    listProtocolVersions: vi.fn(),
    getProtocolVersion: vi.fn(),
    getNode: vi.fn(),
    getCommands: vi.fn(),
    trace: vi.fn(),
    dependents: vi.fn(),
    amendmentImpact: vi.fn(),
    simulate: vi.fn(),
    listProtocolTemplates: vi.fn(async () => []),
    getProtocolDesignSummary: vi.fn(async () => null),
  },
  isMasked: (object) => object.mask !== null,
  describeKernelError: (err) => err?.message ?? String(err),
}));

vi.mock("../../src/api/kernelGovernanceApi", () => ({
  kernelGovernanceApi: {
    forkProtocolVersion: vi.fn(),
    getProtocolApprovalReadiness: vi.fn(),
    submitProtocolVersionForReview: vi.fn(),
    returnProtocolVersionToDraft: vi.fn(),
    approveProtocolVersion: vi.fn(),
    withdrawProtocolVersion: vi.fn(),
    saveSimulationReport: vi.fn(),
    reviewArtifactVersion: vi.fn(),
    listStudyArtifacts: vi.fn(async () => []),
    registerStudyArtifact: vi.fn(),
    listStudyEffectivities: vi.fn(async () => []),
    declareProtocolEffectivity: vi.fn(),
    changeEffectivityStatus: vi.fn(),
    listStudySites: vi.fn(async () => []),
  },
  PROTOCOL_APPROVE_SEMANTIC_ACTION: "kernel.protocol_version.approve",
  PROTOCOL_WITHDRAW_SEMANTIC_ACTION: "kernel.protocol_version.withdraw",
  ARTIFACT_VERSION_REVIEW_SEMANTIC_ACTION: "kernel.artifact_version.review",
  protocolVersionApproveAction: (versionRef) => {
    const clean = String(versionRef ?? "").split("@")[0];
    return `/api/v1/kernel/protocol-versions/${clean}/approve`;
  },
  protocolVersionWithdrawAction: (versionRef) => {
    const clean = String(versionRef ?? "").split("@")[0];
    return `/api/v1/kernel/protocol-versions/${clean}/withdraw`;
  },
  artifactVersionReviewAction: (artifactVersionRef) => {
    const clean = String(artifactVersionRef ?? "").split("@")[0];
    return `/api/v1/kernel/artifact-versions/${clean}/review`;
  },
}));

const STUDY = "study:0192f3c4-5e6a-7b8c-9d0e-0000000000a1@2";
const V1_ID = "0192f3c4-5e6a-7b8c-9d0e-0000000000b1";
const V2_ID = "0192f3c4-5e6a-7b8c-9d0e-0000000000b2";
const V1 = `protocol_version:${V1_ID}@3`;
const V2 = `protocol_version:${V2_ID}@1`;

const version = (overrides) => ({
  ref: null,
  study: STUDY,
  number: null,
  parent_version: null,
  status: null,
  content_hash: null,
  amendment_intent: null,
  approval_attestation: null,
  withdrawal_reason: null,
  mask: null,
  ...overrides,
});

const FIRST = version({
  ref: V1,
  number: 1,
  status: "Approved",
  content_hash: "sha256:aa",
});
const AMENDMENT = version({
  ref: V2,
  number: 2,
  status: "Draft",
  // The parent is named without its revision; the list still finds it.
  parent_version: `protocol_version:${V1_ID}`,
  amendment_intent: "Add a PK visit",
});
const HIDDEN = version({ mask: "NotPermitted" });

describe("Clinical Canvas protocol versions and amendment impact (ADR-2540, K-PROT-2)", () => {
  let pinia;
  let router;
  let wrapper;

  beforeEach(() => {
    pinia = createPinia();
    setActivePinia(pinia);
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
    for (const method of Object.values(kernelApi))
      vi.mocked(method).mockReset();
    vi.mocked(kernelApi.listProposals).mockResolvedValue([]);
    vi.mocked(kernelApi.listProtocolTemplates).mockResolvedValue([]);
    vi.mocked(kernelGovernanceApi.listStudyArtifacts).mockResolvedValue([]);
    vi.mocked(kernelGovernanceApi.listStudyEffectivities).mockResolvedValue([]);
    vi.mocked(kernelGovernanceApi.listStudySites).mockResolvedValue([]);
    vi.mocked(kernelGovernanceApi.forkProtocolVersion).mockReset();
    vi.mocked(kernelGovernanceApi.getProtocolApprovalReadiness).mockReset();
    vi.mocked(kernelGovernanceApi.withdrawProtocolVersion).mockReset();
    vi.mocked(kernelGovernanceApi.saveSimulationReport).mockReset();
    vi.mocked(kernelGovernanceApi.reviewArtifactVersion).mockReset();
    vi.mocked(requestStepUpSignature).mockReset();
    vi.mocked(kernelApi.search).mockResolvedValue([
      {
        ref: STUDY,
        kind: "study",
        title: "Cadence 101",
        code: "CAD-101",
        detail: null,
        exact_code: true,
        rank: 1,
      },
    ]);
    vi.mocked(kernelApi.listProtocolVersions).mockResolvedValue([
      AMENDMENT,
      HIDDEN,
      FIRST,
    ]);
    vi.mocked(kernelApi.getProtocolVersion).mockImplementation(async (ref) =>
      ref === V2 ? AMENDMENT : FIRST
    );
    vi.spyOn(console, "error").mockImplementation(() => {});
  });

  afterEach(() => {
    wrapper?.unmount();
    wrapper = undefined;
    vi.restoreAllMocks();
  });

  async function open(path) {
    await router.push(path);
    await router.isReady();
    wrapper = mount(
      { template: "<router-view />" },
      { global: { plugins: [pinia, router] }, attachTo: document.body }
    );
    await flushPromises();
  }

  it("lists the study's versions from the kernel, a hidden one in place", async () => {
    await open("/studies/CAD-101?stage=design");
    await wrapper.find("#nav-protocol-versions").trigger("click");
    await router.isReady();
    await flushPromises();

    expect(kernelApi.search).toHaveBeenCalledWith({
      text: "CAD-101",
      kinds: ["study"],
      limit: 5,
    });
    expect(kernelApi.listProtocolVersions).toHaveBeenCalledWith(STUDY);
    expect(wrapper.find("#protocol-versions-status").text()).toBe(
      "3 versions, 1 of them hidden from you."
    );
    const rows = wrapper.findAll("#protocol-versions-section tbody tr");
    expect(
      rows.map((r) => r.findAll("th, td").map((cell) => cell.text().trim()))
    ).toEqual([
      ["2", "Draft", "Version 1", "Add a PK visit"],
      ["A version you may not see (not permitted)"],
      ["1", "Approved", "Nothing (first version)", "None recorded"],
    ]);
  });

  it("says in plain terms when the study wasn't found or isn't visible", async () => {
    vi.mocked(kernelApi.search).mockResolvedValue([]);

    await open("/studies/CAD-101?section=protocol-versions");

    expect(wrapper.find("#protocol-versions-status").text()).toBe(
      "Study CAD-101 wasn't found or isn't visible to your account."
    );
    expect(kernelApi.listProtocolVersions).not.toHaveBeenCalled();
  });

  it("presents a plain status message and collapsible support details when versions cannot be read", async () => {
    vi.mocked(kernelApi.listProtocolVersions).mockRejectedValue(
      new ApiError("Not visible", 403)
    );

    await open("/studies/CAD-101?section=protocol-versions");

    expect(wrapper.find("#protocol-versions-status").text()).toContain(
      "Protocol versions couldn't be loaded right now."
    );
    expect(wrapper.find("#protocol-versions-section details").text()).toContain(
      "Not visible"
    );
  });

  it("shows an amendment in the inspector, and Impact lists what it changes and what depends on the version it amends", async () => {
    vi.mocked(kernelApi.amendmentImpact).mockResolvedValue({
      amended: V2,
      parent: `protocol_version:${V1_ID}`,
      impacted_elements: ["schedule_of_activities"],
      changed_elements: [
        {
          element_id: "act-pk",
          instance_type: "Activity",
          change: "Added",
          properties: [],
        },
        {
          element_id: "enc-v3",
          instance_type: "Encounter",
          change: "Changed",
          properties: ["/window/upper"],
        },
      ],
      schedule: {
        directives: [
          {
            kind: "VisitMoved",
            element_id: "visit.week12",
            impacted_elements: ["visit.week12"],
            impacted_concepts: [
              "concept:0192f3c4-5e6a-7b8c-9d0e-0000000000f1@1",
            ],
            before: {
              epoch_id: "ep.treatment",
              study_day: 84,
              window_before: 3,
              window_after: 3,
              locations: ["Site"],
            },
            after: {
              epoch_id: "ep.treatment",
              study_day: 91,
              window_before: 3,
              window_after: 5,
              locations: ["Site"],
            },
            frequency_before: null,
            frequency_after: null,
            collected_at_added: [],
            collected_at_removed: [],
          },
          {
            kind: "ActivityFrequencyChanged",
            element_id: "act.pk",
            impacted_elements: ["act.pk", "cs.pk"],
            impacted_concepts: [
              "concept:0192f3c4-5e6a-7b8c-9d0e-0000000000f1@1",
            ],
            before: null,
            after: null,
            frequency_before: 4,
            frequency_after: 5,
            collected_at_added: ["cs.pk"],
            collected_at_removed: [],
          },
          {
            kind: "CriterionChanged",
            element_id: "ic.sbp",
            impacted_elements: ["ic.sbp"],
            impacted_concepts: [],
            before: null,
            after: null,
            frequency_before: null,
            frequency_after: null,
            collected_at_added: [],
            collected_at_removed: [],
          },
        ],
        impacted_elements: ["visit.week12", "act.pk", "cs.pk", "ic.sbp"],
        undeclared: ["visit.week12"],
        impacted_concepts: ["concept:0192f3c4-5e6a-7b8c-9d0e-0000000000f1@1"],
        changes_schedule: true,
        changes_eligibility: true,
      },
      dependents: {
        start: V1,
        depth: 10,
        groups: [
          {
            kind: "participant",
            count: 2,
            objects: [
              {
                handle: "masked:1",
                kind: "participant",
                ref: null,
                mask: "NotPermitted",
                distance: 1,
              },
            ],
          },
        ],
        total: 2,
        truncated: false,
      },
    });
    await open("/studies/CAD-101?section=protocol-versions");

    await wrapper.find("#protocol-version-2").trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.node).toBe(V2);
    expect(kernelApi.getProtocolVersion).toHaveBeenCalledWith(V2);
    expect(wrapper.find("#canvas-inspector-title").text()).toBe("Version 2");
    expect(wrapper.find("#inspector-version-status").text()).toBe("Draft");

    await wrapper.find("#verb-impact").trigger("click");
    await flushPromises();

    expect(kernelApi.amendmentImpact).toHaveBeenCalledWith(V2);
    expect(kernelApi.dependents).not.toHaveBeenCalled();
    expect(wrapper.find("#kernel-impact-title").text()).toBe(
      "What this amendment changes"
    );
    const changes = wrapper.findAll("#kernel-amendment-changes li");
    expect(changes.map((c) => c.text().replace(/\s+/g, " "))).toEqual([
      "Added activity act-pk",
      "Changed encounter enc-v3 (Window · Upper)",
    ]);
    expect(wrapper.find("#kernel-impact-total").text()).toBe(
      "2 dependent objects"
    );
    expect(wrapper.find("#kernel-impact").text()).toContain(
      "Hidden participant (not permitted)"
    );
    expect(wrapper.find("#kernel-amendment-schedule-flags").text()).toContain(
      "Changes on-study visit schedule"
    );
    expect(wrapper.find("#kernel-amendment-schedule-flags").text()).toContain(
      "Changes entry eligibility"
    );
    expect(wrapper.find("#kernel-amendment-directives").text()).toContain(
      "visit.week12"
    );
    expect(wrapper.find("#kernel-amendment-directives").text()).toContain(
      "Day 84 (-3/+3d) in ep.treatment, Site -> Day 91 (-3/+5d) in ep.treatment, Site"
    );
    expect(wrapper.find("#kernel-amendment-directives").text()).toContain(
      "4 -> 5 visits; +cs.pk"
    );
    expect(
      wrapper
        .find("#kernel-amendment-directives")
        .findComponent({ name: "NodeRefChip" })
        .exists()
    ).toBe(true);
    expect(wrapper.find("#kernel-amendment-undeclared").text()).toContain(
      "visit.week12"
    );
  });

  it("uses the plain dependents read for a study's first version, which amends nothing", async () => {
    vi.mocked(kernelApi.dependents).mockResolvedValue({
      start: V1,
      depth: 10,
      groups: [],
      total: 0,
      truncated: false,
    });
    await open(`/studies/CAD-101?section=protocol-versions&node=${V1}`);

    await wrapper.find("#verb-impact").trigger("click");
    await flushPromises();

    expect(kernelApi.dependents).toHaveBeenCalledWith(V1);
    expect(kernelApi.amendmentImpact).not.toHaveBeenCalled();
    expect(wrapper.find("#kernel-impact-title").text()).toBe(
      "What depends on this"
    );
  });

  it("traces a protocol version through the kernel's lineage", async () => {
    vi.mocked(kernelApi.trace).mockResolvedValue({
      nodes: [],
      edges: [],
      truncated: false,
    });
    await open(`/studies/CAD-101?section=protocol-versions&node=${V2}`);

    await wrapper.find("#verb-trace").trigger("click");
    await flushPromises();

    expect(kernelApi.trace).toHaveBeenCalledWith(V2);
  });

  it("presents a plain status message and support details when a version named in the URL couldn't be read", async () => {
    vi.mocked(kernelApi.getProtocolVersion).mockRejectedValue(
      new ApiError(`${V2} does not exist in your tenant.`, 404)
    );

    await open(`/studies/CAD-101?section=protocol-versions&node=${V2}`);

    expect(wrapper.find("#inspector-version-error").text()).toContain(
      "This protocol version couldn't be loaded."
    );
    expect(wrapper.find("#canvas-inspector details").text()).toContain(
      "does not exist in your tenant"
    );
  });

  it("enables Simulate on protocol versions, renders structural diffs, schedule changes, dependents, hash seals, and matrix gap findings, and resets on version switch", async () => {
    const PARTICIPANT_REF =
      "participant:0192f3c4-5e6a-7b8c-9d0e-0000000000d9@1";
    vi.mocked(kernelApi.simulate).mockResolvedValue({
      scope: STUDY,
      as_of: {
        valid_at: "2027-03-14T10:00:00Z",
        known_at: "2027-03-14T10:00:00Z",
      },
      candidate: {
        kind: "ProtocolVersion",
        version: V2,
        base_version: V1,
        content_hash: "sha256:cand-v2",
        base_content_hash: "sha256:base-v1",
      },
      engine_versions: [
        { name: "lineage.dependents", version: "2" },
        { name: "protocol.expected_schedule", version: "1" },
        { name: "protocol.matrix_gap", version: "1" },
        { name: "protocol.structural_diff", version: "1" },
      ],
      input_hash: "sha256:input-v2",
      result_hash: "sha256:result-v2",
      structural_diff: [
        {
          element_id: "arm.A",
          instance_type: "StudyArm",
          change: "Changed",
          properties: ["/name"],
        },
      ],
      schedule_changes: [
        {
          activity_id: "act.week4",
          change: "Changed",
          before: {
            activity_id: "act.week4",
            activity_name: "Week 4",
            epoch_id: "ep.treatment",
            epoch_order: 2,
            study_day: 28,
            window_before: 2,
            window_after: 2,
          },
          after: {
            activity_id: "act.week4",
            activity_name: "Week 4",
            epoch_id: "ep.treatment",
            epoch_order: 2,
            study_day: 29,
            window_before: 2,
            window_after: 3,
          },
        },
      ],
      masked: [],
      dependents: {
        start: V1,
        depth: 10,
        valid_at: "2027-03-14T10:00:00Z",
        known_at: "2027-03-14T10:00:00Z",
        groups: [
          {
            kind: "participant",
            count: 2,
            objects: [
              {
                handle: PARTICIPANT_REF,
                kind: "participant",
                ref: PARTICIPANT_REF,
                mask: null,
                distance: 1,
              },
              {
                handle: "masked:1",
                kind: "participant",
                ref: null,
                mask: "Blinded",
                distance: 1,
              },
            ],
          },
        ],
        total: 2,
        truncated: false,
      },
      matrix_gaps: [
        {
          element_id: "act.pk",
          kind: "UnboundCollection",
          severity: "Warning",
          json_pointer_path: "/schedule/activities/2",
          description: "PK Blood Draw has no scheduled visit window.",
          recommendation: "Bind PK Blood Draw to Visit 3.",
        },
      ],
    });

    await open(`/studies/CAD-101?section=protocol-versions&node=${V2}`);

    const simBtn = wrapper.find("#verb-simulate");
    expect(simBtn.attributes("aria-disabled")).toBeUndefined();

    await simBtn.trigger("click");
    await flushPromises();

    expect(kernelApi.simulate).toHaveBeenCalledWith({
      storedVersionRef: V2,
    });
    expect(wrapper.find("#kernel-simulate-hashes").text()).toContain(
      "sha256:input-v2"
    );
    expect(wrapper.find("#kernel-simulate-hashes").text()).toContain(
      "sha256:result-v2"
    );
    expect(wrapper.find("#kernel-simulate-diff").text()).toContain(
      "Changed study arm arm.A (Name)"
    );
    expect(wrapper.find("#kernel-simulate-schedule").text()).toContain(
      "Day 28 (-2/+2d) in ep.treatment -> Day 29 (-2/+3d) in ep.treatment"
    );
    expect(wrapper.find("#kernel-simulate-dependents").text()).toContain(
      "2 dependent objects"
    );
    expect(wrapper.find("#kernel-simulate-dependents").text()).toContain(
      "Hidden participant (blinded)"
    );
    expect(
      wrapper
        .find("#kernel-simulate-dependents")
        .findComponent({ name: "NodeRefChip" })
        .exists()
    ).toBe(true);
    expect(wrapper.find("#kernel-simulate-gaps").text()).toContain(
      "PK Blood Draw has no scheduled visit window."
    );

    // Switching to Version 1 resets the active verb to Details and clears previous simulation results.
    await wrapper.find("#protocol-version-1").trigger("click");
    await router.isReady();
    await flushPromises();

    expect(wrapper.find("#verb-details").attributes("aria-pressed")).toBe(
      "true"
    );
    expect(wrapper.find("#kernel-simulate").exists()).toBe(false);
  });

  it("renders withheld simulation sections explicitly when masked by visibility rules", async () => {
    vi.mocked(kernelApi.simulate).mockResolvedValue({
      scope: STUDY,
      as_of: {
        valid_at: "2027-03-14T10:00:00Z",
        known_at: "2027-03-14T10:00:00Z",
      },
      candidate: {
        kind: "ProtocolVersion",
        version: null,
        base_version: null,
        content_hash: null,
        base_content_hash: null,
      },
      engine_versions: [],
      input_hash: "sha256:masked-in",
      result_hash: "sha256:masked-out",
      structural_diff: [],
      schedule_changes: [],
      masked: [
        { part: "dependents", reason: "Blinded" },
        { part: "matrix_gaps", reason: "Blinded" },
        { part: "schedule_changes", reason: "Blinded" },
        { part: "structural_diff", reason: "Blinded" },
      ],
      dependents: null,
      matrix_gaps: [],
    });

    await open(`/studies/CAD-101?section=protocol-versions&node=${V2}`);
    await wrapper.find("#verb-simulate").trigger("click");
    await flushPromises();

    const maskedText = wrapper.find("#kernel-simulate-masked").text();
    expect(maskedText).toContain("Downstream impact withheld (blinded)");
    expect(maskedText).toContain("Schedule findings withheld (blinded)");
    expect(maskedText).toContain("Visit schedule changes withheld (blinded)");
    expect(maskedText).toContain("Protocol element changes withheld (blinded)");
    expect(wrapper.find("#kernel-simulate-gaps").exists()).toBe(false);
    expect(wrapper.find("#kernel-simulate-gaps-empty").exists()).toBe(false);
    expect(wrapper.find("#kernel-simulate-diff").exists()).toBe(false);
    expect(wrapper.find("#kernel-simulate-schedule").exists()).toBe(false);
    expect(wrapper.find("#kernel-simulate-dependents").exists()).toBe(false);
  });

  it("ignores stale in-flight simulation responses when switching versions and surfaces kernel simulation errors", async () => {
    let resolveV2Sim;
    vi.mocked(kernelApi.simulate)
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            resolveV2Sim = resolve;
          })
      )
      .mockRejectedValueOnce(
        new ApiError("Base protocol version is not frozen.", 422)
      );

    await open(`/studies/CAD-101?section=protocol-versions&node=${V2}`);
    await wrapper.find("#verb-simulate").trigger("click");
    await flushPromises();

    // Switch to V1 before V2's simulation finishes.
    await wrapper.find("#protocol-version-1").trigger("click");
    await router.isReady();
    await flushPromises();

    resolveV2Sim({
      scope: STUDY,
      as_of: {
        valid_at: "2027-03-14T10:00:00Z",
        known_at: "2027-03-14T10:00:00Z",
      },
      candidate: { source: "stored", version_ref: V2 },
      engine_versions: [],
      input_hash: "sha256:stale-v2",
      result_hash: "sha256:stale-v2-out",
      structural_diff: [],
      schedule_changes: [],
      masked: [],
      matrix_gaps: [],
    });
    await flushPromises();

    expect(wrapper.text()).not.toContain("sha256:stale-v2");

    await wrapper.find("#verb-simulate").trigger("click");
    await flushPromises();

    expect(kernelApi.simulate).toHaveBeenLastCalledWith({
      storedVersionRef: V1,
    });
    expect(wrapper.find("#kernel-simulate-error").text()).toBe(
      "Base protocol version is not frozen."
    );

    // Simulation error Explain opens #kernel-explain; Retry re-runs simulation
    await wrapper
      .find('#kernel-simulate [data-testid="canvas-error-explain"]')
      .trigger("click");
    await flushPromises();
    expect(wrapper.find("#kernel-explain").exists()).toBe(true);

    vi.mocked(kernelApi.simulate)
      .mockRejectedValueOnce(
        new ApiError("Base protocol version is not frozen.", 409)
      )
      .mockResolvedValueOnce({
        input_hash: "sha256:v1-retry",
        result_hash: "sha256:v1-out",
        structural_diff: [],
        schedule_changes: [],
        masked: [],
        matrix_gaps: [],
      });
    await wrapper.find("#verb-simulate").trigger("click");
    await flushPromises();
    expect(wrapper.find("#kernel-simulate-error").exists()).toBe(true);
    await wrapper
      .find('#kernel-simulate [data-testid="canvas-error-retry"]')
      .trigger("click");
    await flushPromises();
    expect(wrapper.find("#kernel-simulate-error").exists()).toBe(false);

    // Protocol version load error Retry & Explain
    const missingRef = "protocol_version:0192f3c4-5e6a-7b8c-9d0e-000000000999";
    vi.mocked(kernelApi.getProtocolVersion)
      .mockRejectedValueOnce(new ApiError("Transient read timeout", 503))
      .mockResolvedValueOnce(
        version({ ref: `${missingRef}@1`, number: 1, status: "Approved" })
      );
    await router.push(
      `/studies/CAD-101?stage=design&section=protocol-versions&node=${missingRef}`
    );
    await flushPromises();

    const versionErr = wrapper.find("#inspector-version-error");
    expect(versionErr.exists()).toBe(true);
    await versionErr
      .find('[data-testid="canvas-error-explain"]')
      .trigger("click");
    await flushPromises();
    expect(wrapper.find("#kernel-explain").exists()).toBe(true);

    await versionErr
      .find('[data-testid="canvas-error-retry"]')
      .trigger("click");
    await flushPromises();
    expect(wrapper.find("#inspector-version-error").exists()).toBe(false);
    expect(wrapper.find("#canvas-inspector-title").text()).toBe("Version 1");
  });

  it("drives Draft -> InReview -> Part 11 Approved -> Artifact registration -> Effectivity Effective and refreshes study schedule options", async () => {
    const auth = useAuthStore();
    auth.isAuthenticated = true;
    auth.user = { username: "designer.lead", fullName: "Dr. Elena Vance" };
    auth.rawRoles = ["Sponsor Designer"];

    const FROZEN_HASH =
      "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    const IRB_HASH =
      "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
    const ARTIFACT_VER_ID = "0192f3c4-5e6a-7b8c-9d0e-0000000000c1";
    const EFFECTIVITY_ID = "0192f3c4-5e6a-7b8c-9d0e-0000000000d1";

    let currentV2 = { ...AMENDMENT };
    const artifactsState = [];
    const effectivitiesState = [];

    vi.mocked(kernelApi.listProtocolVersions).mockImplementation(async () => [
      currentV2,
      FIRST,
    ]);
    vi.mocked(kernelApi.getProtocolVersion).mockImplementation(async (ref) =>
      String(ref).startsWith(`protocol_version:${V2_ID}`) ? currentV2 : FIRST
    );
    vi.mocked(kernelGovernanceApi.listStudyArtifacts).mockImplementation(
      async () => [...artifactsState]
    );
    vi.mocked(kernelGovernanceApi.listStudyEffectivities).mockImplementation(
      async () => [...effectivitiesState]
    );

    vi.mocked(
      kernelGovernanceApi.submitProtocolVersionForReview
    ).mockImplementation(async () => {
      currentV2 = {
        ...currentV2,
        status: "InReview",
        content_hash: FROZEN_HASH,
      };
      return currentV2;
    });
    vi.mocked(
      kernelGovernanceApi.returnProtocolVersionToDraft
    ).mockImplementation(async () => {
      currentV2 = { ...currentV2, status: "Draft", content_hash: null };
      return currentV2;
    });
    vi.mocked(requestStepUpSignature).mockResolvedValue({
      sig_token: "step-up-sig-token-60s",
    });
    vi.mocked(kernelGovernanceApi.approveProtocolVersion).mockImplementation(
      async () => {
        currentV2 = {
          ...currentV2,
          status: "Approved",
          approval_attestation:
            "attestation:0192f3c4-5e6a-7b8c-9d0e-0000000000e1",
        };
        return currentV2;
      }
    );
    vi.mocked(kernelGovernanceApi.registerStudyArtifact).mockImplementation(
      async (payload) => {
        const created = {
          artifact_ref: "artifact:0192f3c4-5e6a-7b8c-9d0e-0000000000c0",
          artifact_id: "0192f3c4-5e6a-7b8c-9d0e-0000000000c0",
          artifact_version_ref: `artifact_version:${ARTIFACT_VER_ID}`,
          artifact_version_id: ARTIFACT_VER_ID,
          study_ref: STUDY,
          kind: payload.kind,
          title: payload.title,
          version_number: 1,
          content_hash: payload.contentHash,
          size_bytes: 1,
          media_type: "application/pdf",
          storage_ref: payload.storageRef,
          created_at: "2026-10-15T10:00:00Z",
        };
        artifactsState.push(created);
        return created;
      }
    );
    vi.mocked(
      kernelGovernanceApi.declareProtocolEffectivity
    ).mockImplementation(async (payload) => {
      const declared = {
        effectivity_ref: `effectivity:${EFFECTIVITY_ID}`,
        effectivity_id: EFFECTIVITY_ID,
        study_ref: STUDY,
        protocol_version_ref: `protocol_version:${V2_ID}`,
        protocol_version_number: 2,
        scope_level: payload.scopeLevel,
        country: null,
        study_site_ref: null,
        status: "Pending",
        status_since: "2026-10-15T10:01:00Z",
        evidence_artifact_version_refs: [],
      };
      effectivitiesState.push(declared);
      return declared;
    });
    vi.mocked(kernelGovernanceApi.changeEffectivityStatus).mockImplementation(
      async (payload) => {
        effectivitiesState[0] = {
          ...effectivitiesState[0],
          status: payload.status,
          evidence_artifact_version_refs: payload.evidenceRefs,
        };
        return effectivitiesState[0];
      }
    );

    const canvasStore = useStudyCanvasStore();
    const loadScheduleSpy = vi
      .spyOn(canvasStore, "loadScheduleOptions")
      .mockResolvedValue(null);

    await open(`/studies/CAD-101?section=protocol-versions&node=${V2}`);

    // 1. Submit Draft v2 for review -> InReview
    await wrapper
      .find("#protocol-governance-reason")
      .setValue("Freeze amendment v2 for QA review");
    await wrapper.find("#btn-submit-protocol-review").trigger("click");
    await flushPromises();

    expect(
      kernelGovernanceApi.submitProtocolVersionForReview
    ).toHaveBeenCalledWith(
      expect.objectContaining({
        versionRef: V2,
        reason: "Freeze amendment v2 for QA review",
      })
    );
    expect(wrapper.find("#btn-approve-protocol-version").exists()).toBe(true);
    expect(wrapper.find("#btn-return-protocol-draft").exists()).toBe(true);

    // 2. Return to Draft and re-submit for review to verify both transitions
    await wrapper
      .find("#protocol-governance-reason")
      .setValue("Revise visit window wording");
    await wrapper.find("#btn-return-protocol-draft").trigger("click");
    await flushPromises();
    expect(
      kernelGovernanceApi.returnProtocolVersionToDraft
    ).toHaveBeenCalledWith(
      expect.objectContaining({
        versionRef: V2,
        reason: "Revise visit window wording",
      })
    );

    await wrapper
      .find("#protocol-governance-reason")
      .setValue("Re-freeze amendment v2 for approval");
    await wrapper.find("#btn-submit-protocol-review").trigger("click");
    await flushPromises();

    // 3. Sign & approve protocol version via 21 CFR Part 11 step-up modal
    await wrapper.find("#btn-approve-protocol-version").trigger("click");
    await flushPromises();

    expect(wrapper.find("#signature-capture-modal").exists()).toBe(true);
    await wrapper.find("#sig-password").setValue("ClinicalPass!123");
    await wrapper
      .find("#sig-reason")
      .setValue("Approve frozen protocol version for clinical conduct");
    await wrapper.find("#btn-confirm-sig").trigger("click");
    await flushPromises();

    expect(requestStepUpSignature).toHaveBeenCalledWith(
      expect.objectContaining({
        username: "designer.lead",
        action: `/api/v1/kernel/protocol-versions/protocol_version:${V2_ID}/approve`,
        semanticAction: "kernel.protocol_version.approve",
      })
    );
    expect(kernelGovernanceApi.approveProtocolVersion).toHaveBeenCalledWith(
      expect.objectContaining({
        versionRef: V2,
        sigToken: "step-up-sig-token-60s",
        expectedContentHash: FROZEN_HASH,
      })
    );

    // 4. Register EthicsApproval evidence artifact
    await wrapper.find("#protocol-artifact-kind").setValue("EthicsApproval");
    await wrapper
      .find("#protocol-artifact-title")
      .setValue("Central IRB Approval v2.0");
    await wrapper.find("#protocol-artifact-hash").setValue(IRB_HASH);
    await wrapper
      .find("#protocol-artifact-storage")
      .setValue("s3://cadence-etmf/irb-v2.pdf");
    await wrapper
      .find("#protocol-artifact-reason")
      .setValue("Record central IRB approval letter");
    await wrapper.find("#protocol-artifact-form").trigger("submit");
    await flushPromises();

    expect(kernelGovernanceApi.registerStudyArtifact).toHaveBeenCalledWith(
      expect.objectContaining({
        studyRef: STUDY,
        kind: "EthicsApproval",
        title: "Central IRB Approval v2.0",
        contentHash: IRB_HASH,
      })
    );

    // 5. Declare study-wide effectivity and transition to Effective with IRB evidence
    await wrapper
      .find("#effectivity-declare-reason")
      .setValue("Declare study-wide effectivity for approved v2");
    await wrapper.find("#protocol-declare-effectivity-form").trigger("submit");
    await flushPromises();

    expect(kernelGovernanceApi.declareProtocolEffectivity).toHaveBeenCalledWith(
      expect.objectContaining({
        versionRef: V2,
        scopeLevel: "Study",
        reason: "Declare study-wide effectivity for approved v2",
      })
    );

    const evidenceCheckbox = wrapper.find(
      `#protocol-effectivity-card input[type="checkbox"][value="artifact_version:${ARTIFACT_VER_ID}"]`
    );
    expect(evidenceCheckbox.exists()).toBe(true);
    await evidenceCheckbox.setValue(true);
    await wrapper
      .find(`#effectivity-reason-${EFFECTIVITY_ID}`)
      .setValue("Go live study-wide with IRB approval");
    await wrapper
      .find(`[id="btn-transition-effectivity-${EFFECTIVITY_ID}"]`)
      .trigger("click");
    await flushPromises();

    expect(kernelGovernanceApi.changeEffectivityStatus).toHaveBeenCalledWith(
      expect.objectContaining({
        effectivityRef: `effectivity:${EFFECTIVITY_ID}`,
        status: "Effective",
        evidenceRefs: [`artifact_version:${ARTIFACT_VER_ID}`],
        reason: "Go live study-wide with IRB approval",
      })
    );
    expect(loadScheduleSpy).toHaveBeenCalledWith("CAD-101", { force: true });
  });

  it("forks a Draft amendment from an Approved parent, gates Part 11 approval on simulation save + Reviewed sign-off, explains blockers, and withdraws versions", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["Sponsor Designer"];
    authStore.user = {
      username: "designer.lead",
      firstName: "Dana",
      lastName: "Designer",
    };

    const FROZEN_HASH =
      "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
    const SIM_REPORT_VER_ID = "0192f3c4-5e6a-7b8c-9d0e-000000000901";
    const SIM_REPORT_VER_REF = `artifact_version:${SIM_REPORT_VER_ID}`;
    const REVIEW_ATTESTATION_REF =
      "attestation:0192f3c4-5e6a-7b8c-9d0e-000000000902";

    let versionsState = [FIRST];
    let reportSaved = false;
    let reviewSigned = false;

    vi.mocked(kernelApi.listProtocolVersions).mockImplementation(async () =>
      versionsState.map((v) => ({ ...v }))
    );
    vi.mocked(kernelApi.getProtocolVersion).mockImplementation(
      async (ref) =>
        versionsState.find((v) => v.ref === ref) ?? versionsState[0]
    );
    vi.mocked(kernelGovernanceApi.forkProtocolVersion).mockImplementation(
      async (payload) => {
        const forked = version({
          ref: V2,
          number: 2,
          status: "Draft",
          parent_version: `protocol_version:${V1_ID}`,
          amendment_intent: payload.intent,
        });
        versionsState = [forked, ...versionsState];
        return { ...forked };
      }
    );
    vi.mocked(
      kernelGovernanceApi.submitProtocolVersionForReview
    ).mockImplementation(async () => {
      versionsState[0] = {
        ...versionsState[0],
        status: "InReview",
        content_hash: FROZEN_HASH,
      };
      return { ...versionsState[0] };
    });
    vi.mocked(
      kernelGovernanceApi.getProtocolApprovalReadiness
    ).mockImplementation(async () => ({
      protocol_version_ref: `protocol_version:${V2_ID}`,
      status: versionsState[0].status,
      is_amendment: true,
      parent_version_ref: `protocol_version:${V1_ID}`,
      ready: reportSaved && reviewSigned,
      simulation_report_saved: reportSaved,
      review_signed: reviewSigned,
      simulation_report_artifact_version_ref: reportSaved
        ? SIM_REPORT_VER_REF
        : null,
      review_attestation_ref: reviewSigned ? REVIEW_ATTESTATION_REF : null,
      blocking_code:
        reportSaved && reviewSigned
          ? null
          : "K.Protocol.SimulationReviewRequired",
      explanation: {
        subject: `protocol_version:${V2_ID}`,
        claim:
          reportSaved && reviewSigned
            ? "Amendment v2 simulation review complete."
            : "Protocol Version 2 requires a saved SimulationReport and signed Reviewed attestation before Part 11 approval.",
        producer: "kernel.protocol.approval_readiness",
        steps: [],
        conditions: [
          {
            code: "protocol.amendment.simulation_report_saved",
            description: "Unmasked SimulationReport saved.",
            met: reportSaved,
            evidence: [V2],
          },
          {
            code: "protocol.amendment.review_signed",
            description: "Reviewed attestation signed.",
            met: reviewSigned,
            evidence: reportSaved ? [SIM_REPORT_VER_REF] : [V2],
          },
        ],
        next_actions: [],
      },
    }));
    vi.mocked(kernelApi.simulate).mockResolvedValue({
      scope: STUDY,
      as_of: {
        valid_at: "2026-03-01T12:00:00Z",
        known_at: "2026-03-01T12:00:00Z",
      },
      candidate: {
        kind: "ProtocolVersion",
        version: `protocol_version:${V2_ID}`,
        base_version: `protocol_version:${V1_ID}`,
        content_hash: FROZEN_HASH,
        base_content_hash: FIRST.content_hash,
      },
      engine_versions: [{ name: "protocol.structural_diff", version: "1" }],
      input_hash: "sha256:sim-in",
      result_hash: "sha256:sim-out",
      structural_diff: [
        {
          element_id: "visit-pk",
          instance_type: "PlannedVisit",
          change: "Added",
          properties: ["study_day"],
        },
      ],
      schedule_changes: [],
      masked: [],
      dependents: { root: V2, depth: 1, truncated: false, groups: [] },
      matrix_gaps: [],
      is_empty: false,
    });
    vi.mocked(kernelGovernanceApi.saveSimulationReport).mockImplementation(
      async () => {
        reportSaved = true;
        return {
          artifact_ref: "artifact:0192f3c4-5e6a-7b8c-9d0e-000000000900",
          artifact_id: "0192f3c4-5e6a-7b8c-9d0e-000000000900",
          artifact_version_ref: SIM_REPORT_VER_REF,
          artifact_version_id: SIM_REPORT_VER_ID,
          version_number: 1,
          kind: "SimulationReport",
          study_ref: STUDY,
          title: "Protocol Version 2 Simulation Report",
          content_hash: "sha256:sim-report",
          size_bytes: 512,
          media_type: "application/vnd.cadence.simulation-report+json",
          storage_ref: "urn:cadence:sim:901",
          recorded_at: "2026-03-01T12:01:00Z",
        };
      }
    );
    vi.mocked(kernelGovernanceApi.reviewArtifactVersion).mockImplementation(
      async () => {
        reviewSigned = true;
        return {
          attestation_ref: REVIEW_ATTESTATION_REF,
          attestation_id: "0192f3c4-5e6a-7b8c-9d0e-000000000902",
          artifact_ref: "artifact:0192f3c4-5e6a-7b8c-9d0e-000000000900",
          artifact_version_ref: SIM_REPORT_VER_REF,
          study_ref: STUDY,
          meaning: "Reviewed",
          content_hash: "sha256:sim-report",
          recorded_at: "2026-03-01T12:02:00Z",
        };
      }
    );
    vi.mocked(kernelGovernanceApi.approveProtocolVersion).mockImplementation(
      async () => {
        versionsState[0] = {
          ...versionsState[0],
          status: "Approved",
          approval_attestation:
            "attestation:0192f3c4-5e6a-7b8c-9d0e-000000000903",
        };
        return { ...versionsState[0] };
      }
    );
    vi.mocked(kernelGovernanceApi.withdrawProtocolVersion).mockImplementation(
      async (payload) => {
        versionsState[0] = {
          ...versionsState[0],
          status: "Withdrawn",
          withdrawal_reason: payload.reason,
        };
        return { ...versionsState[0] };
      }
    );
    vi.mocked(requestStepUpSignature).mockResolvedValue({
      sig_token: "step-up-sig-token-60s",
      expires_in: 60,
    });

    await open(`/studies/CAD-101?section=protocol-versions&node=${V1}`);

    // 1. Fork amendment Draft v2 from Approved v1
    expect(wrapper.find("#btn-open-fork-amendment").exists()).toBe(true);
    await wrapper.find("#btn-open-fork-amendment").trigger("click");
    await wrapper
      .find("#fork-amendment-intent")
      .setValue("Add Week 8 PK sampling visit");
    await wrapper
      .find("#fork-amendment-rationale")
      .setValue("Support exposure-response modeling");
    await wrapper
      .find("#fork-amendment-classification")
      .setValue("Substantial");
    await wrapper
      .find("#fork-amendment-transition-policy")
      .setValue("RequiresReconsent");
    await wrapper
      .find("#fork-amendment-reason")
      .setValue("Fork amendment v2 from baseline v1");
    await wrapper.find("#protocol-fork-form").trigger("submit");
    await flushPromises();

    expect(kernelGovernanceApi.forkProtocolVersion).toHaveBeenCalledWith(
      expect.objectContaining({
        parentVersionRef: V1,
        intent: "Add Week 8 PK sampling visit",
        rationale: "Support exposure-response modeling",
        classification: "Substantial",
        transitionPolicy: "RequiresReconsent",
        reason: "Fork amendment v2 from baseline v1",
      })
    );

    // 2. Submit Draft v2 for review -> InReview; readiness blocks approval without burning X-Sig-Token
    await wrapper
      .find("#protocol-governance-reason")
      .setValue("Freeze v2 for impact review");
    await wrapper.find("#btn-submit-protocol-review").trigger("click");
    await flushPromises();

    expect(wrapper.find("#protocol-amendment-impact-review").exists()).toBe(
      true
    );
    const approveBtn = wrapper.find("#btn-approve-protocol-version");
    expect(approveBtn.attributes("disabled")).toBeDefined();
    await approveBtn.trigger("click");
    await flushPromises();
    expect(requestStepUpSignature).not.toHaveBeenCalled();

    // 3. Explain button opens #kernel-explain with readiness explanation
    await wrapper.find("#btn-explain-approval-readiness").trigger("click");
    await flushPromises();
    expect(wrapper.find("#kernel-explain").text()).toContain(
      "requires a saved SimulationReport"
    );

    // 4. Open Simulate -> runs simulate with baseVersionRef, saves report, signs Reviewed (Part 11)
    await wrapper.find("#btn-open-amendment-simulate").trigger("click");
    await flushPromises();

    expect(kernelApi.simulate).toHaveBeenCalledWith({
      storedVersionRef: V2,
    });

    // Wait for lazy SimulationGovernanceActions chunk
    await vi.waitFor(() => {
      expect(wrapper.find("#btn-save-simulation-report").exists()).toBe(true);
    });
    await wrapper.find("#btn-save-simulation-report").trigger("click");
    await flushPromises();

    expect(kernelGovernanceApi.saveSimulationReport).toHaveBeenCalledWith(
      expect.objectContaining({
        studyRef: STUDY,
        title: "Protocol Version 2 Simulation Report",
      })
    );

    await wrapper.find("#btn-sign-simulation-review").trigger("click");
    await flushPromises();
    const simModal = wrapper.find("#signature-capture-modal");
    expect(simModal.exists()).toBe(true);
    await simModal.find("#sig-password").setValue("ClinicalPass!123");
    await simModal
      .find("#sig-reason")
      .setValue("Reviewed protocol amendment simulation and schedule impact");
    await simModal.find("#btn-confirm-sig").trigger("click");
    await flushPromises();

    expect(requestStepUpSignature).toHaveBeenCalledWith(
      expect.objectContaining({
        action: `/api/v1/kernel/artifact-versions/${SIM_REPORT_VER_REF}/review`,
        semanticAction: "kernel.artifact_version.review",
      })
    );
    expect(kernelGovernanceApi.reviewArtifactVersion).toHaveBeenCalledWith(
      expect.objectContaining({
        artifactVersionRef: SIM_REPORT_VER_REF,
        meaning: "Reviewed",
        sigToken: "step-up-sig-token-60s",
      })
    );

    // 5. Readiness is now met; Approve version (Part 11) forwards reviewAttestationRef
    expect(
      wrapper.find("#btn-approve-protocol-version").attributes("disabled")
    ).toBeUndefined();
    await wrapper.find("#btn-approve-protocol-version").trigger("click");
    await flushPromises();

    await wrapper.find("#sig-password").setValue("ClinicalPass!123");
    await wrapper
      .find("#sig-reason")
      .setValue("Approve frozen protocol version for clinical conduct");
    await wrapper.find("#btn-confirm-sig").trigger("click");
    await flushPromises();

    expect(kernelGovernanceApi.approveProtocolVersion).toHaveBeenCalledWith(
      expect.objectContaining({
        versionRef: V2,
        reviewAttestationRef: REVIEW_ATTESTATION_REF,
        expectedContentHash: FROZEN_HASH,
      })
    );

    // 6. Withdraw Approved protocol version via Part 11 Withdrawn signature
    expect(wrapper.find("#btn-withdraw-protocol-version").exists()).toBe(true);
    await wrapper.find("#btn-withdraw-protocol-version").trigger("click");
    await flushPromises();

    await wrapper.find("#sig-password").setValue("ClinicalPass!123");
    await wrapper
      .find("#sig-reason")
      .setValue("Withdraw superseded or rejected protocol version");
    await wrapper.find("#btn-confirm-sig").trigger("click");
    await flushPromises();

    expect(requestStepUpSignature).toHaveBeenLastCalledWith(
      expect.objectContaining({
        action: `/api/v1/kernel/protocol-versions/protocol_version:${V2_ID}/withdraw`,
        semanticAction: "kernel.protocol_version.withdraw",
      })
    );
    expect(kernelGovernanceApi.withdrawProtocolVersion).toHaveBeenCalledWith(
      expect.objectContaining({
        versionRef: V2,
        meaning: "Withdrawn",
        sigToken: "step-up-sig-token-60s",
      })
    );
    expect(wrapper.find("#protocol-versions-section").text()).toContain(
      "Withdrawn"
    );
  });

  it("decouples ?version= workspace scope from ?node= inspector target across deep links, child chips, reloads, explicit version switching, and palette navigation", async () => {
    const authStore = useAuthStore();
    authStore.isAuthenticated = true;
    authStore.rawRoles = ["Sponsor Designer"];
    authStore.user = {
      id: "0192f3c4-5e6a-7b8c-9d0e-0000000000c1",
      username: "designer1",
      firstName: "Dana",
      lastName: "Designer",
    };

    const ARTIFACT_VER_REF =
      "artifact_version:0192f3c4-5e6a-7b8c-9d0e-000000009001@1";
    vi.mocked(kernelGovernanceApi.listStudyArtifacts).mockResolvedValue([
      {
        artifact_ref: "artifact:0192f3c4-5e6a-7b8c-9d0e-000000009000@1",
        artifact_version_ref: ARTIFACT_VER_REF,
        title: "Central IRB Initial Approval",
        kind: "IrbEthicsApproval",
        version_number: 1,
        content_hash: "sha256:irb-v1",
      },
    ]);
    vi.mocked(kernelApi.getNode).mockImplementation(async (ref) => ({
      ref: String(ref),
      kind: String(ref).split(":")[0],
      code: "IRB-1",
      title: "Central IRB Initial Approval",
      status: "RECORDED",
      mask: null,
    }));

    // 1. Deep link specifying only ?node=protocol_version:... initializes BOTH workspace version and inspector target
    await open(
      `/studies/CAD-101?stage=design&section=protocol-versions&node=${encodeURIComponent(V2)}`
    );
    await vi.waitFor(() => {
      expect(wrapper.find("#protocol-governance-heading").exists()).toBe(true);
    });

    expect(wrapper.find("#protocol-governance-heading").text()).toBe(
      "Version 2 governance"
    );
    expect(wrapper.find("#protocol-version-2").attributes("aria-pressed")).toBe(
      "true"
    );
    expect(wrapper.find("#canvas-inspector-title").text()).toBe("Version 2");

    // 2. Clicking parent Version 1 chip in the versions table inspects Version 1 while keeping Version 2 active in governance card
    const parentChip = wrapper
      .findAll("#protocol-versions-section tbody .node-ref-chip")
      .find((el) => el.text().includes("Version 1"));
    expect(parentChip).toBeDefined();
    await parentChip.trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.version).toBe(V2);
    expect(router.currentRoute.value.query.node).toBe(V1);
    expect(wrapper.find("#protocol-governance-heading").text()).toBe(
      "Version 2 governance"
    );
    expect(wrapper.find("#protocol-version-2").attributes("aria-pressed")).toBe(
      "true"
    );
    expect(wrapper.find("#canvas-inspector-title").text()).toBe("Version 1");
    expect(wrapper.find("#inspector-switch-version").text()).toBe(
      "Switch workspace to Version 1"
    );

    // 3. Clicking child artifact_version chip loads artifact in inspector without resetting Version 2 governance card
    const artifactChip = wrapper.find(
      "#protocol-artifacts-list .node-ref-chip"
    );
    expect(artifactChip.exists()).toBe(true);
    await artifactChip.trigger("click");
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.version).toBe(V2);
    expect(router.currentRoute.value.query.node).toBe(ARTIFACT_VER_REF);
    expect(wrapper.find("#protocol-governance-heading").text()).toBe(
      "Version 2 governance"
    );
    expect(wrapper.find("#canvas-inspector-title").text()).toBe(
      "IRB-1 · Central IRB Initial Approval"
    );

    // 4. Reloading the shared URL restores both active Design version (Version 2) and inspected child record
    const reloadPath = router.currentRoute.value.fullPath;
    wrapper.unmount();
    wrapper = undefined;
    await open(reloadPath);
    await vi.waitFor(() => {
      expect(wrapper.find("#protocol-governance-heading").exists()).toBe(true);
    });
    expect(wrapper.find("#protocol-governance-heading").text()).toBe(
      "Version 2 governance"
    );
    expect(wrapper.find("#canvas-inspector-title").text()).toBe(
      "IRB-1 · Central IRB Initial Approval"
    );

    // 5. Command palette execution preserves active Design protocol version across Design views
    const { executePaletteTarget } =
      await import("../../src/canvas/paletteExecution");
    const canvasStore = useStudyCanvasStore();
    await executePaletteTarget(
      {
        kind: "concept",
        nodeRef: "concept:0192f3c4-5e6a-7b8c-9d0e-0000000000f1@1",
        studyCode: "CAD-101",
      },
      {
        router,
        currentRouteName: "study",
        currentQuery: router.currentRoute.value.query,
        scope: {
          studyCode: "CAD-101",
          siteId: "",
          explicitSiteId: "",
          subjectCode: "",
          participantRef: "",
          enrollmentId: "",
          recordParticipantParam: "",
          inspectorNodeParam: ARTIFACT_VER_REF,
          versionParam: canvasStore.getActiveDesignVersion("CAD-101"),
        },
      }
    );
    await router.isReady();
    await flushPromises();

    expect(router.currentRoute.value.query.version).toBe(V2);
    expect(router.currentRoute.value.query.section).toBe("protocol-versions");
    expect(router.currentRoute.value.query.node).toBe(
      "concept:0192f3c4-5e6a-7b8c-9d0e-0000000000f1"
    );
  });
});
