import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { mount, flushPromises, DOMWrapper } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { executionApi } from "../../src/api/executionApi";
import { ecrfQueriesApi } from "../../src/api/ecrfQueriesApi";
import { kernelApi } from "../../src/api/kernelApi";
import { ApiError } from "../../src/api/client";
import { useAuthStore } from "../../src/stores/auth";
import { reloadAiAssistance } from "../../src/ai/aiAssistance";
import { clearNodeResolutionCache } from "../../src/canvas/nodeResolver";
import StudyCanvasView from "../../src/views/StudyCanvasView.vue";

vi.mock("../../src/api/executionApi", () => ({
  executionApi: {
    listSubjects: vi.fn(),
    getSubjectCounts: vi.fn(),
    getSiteComplianceStatus: vi.fn(),
    activateSite: vi.fn(),
  },
}));

vi.mock("../../src/api/ecrfQueriesApi", () => ({
  ecrfQueriesApi: {
    listSdvAlerts: vi.fn(async () => []),
  },
}));

vi.mock("../../src/api/kernelApi", () => ({
  kernelApi: {
    search: vi.fn(),
    activity: vi.fn(),
    listProposals: vi.fn(),
    getProposal: vi.fn(),
    rejectProposal: vi.fn(),
    getNode: vi.fn(),
    getCommands: vi.fn(),
    listProtocolVersions: vi.fn(),
  },
  isMasked: (object) => object.mask !== null,
}));

const STUDY = "study:0192f3c4-5e6a-7b8c-9d0e-0000000000a1@2";
const PROPOSAL = "proposal:0192f3c4-5e6a-7b8c-9d0e-0000000000e1";
const PLAN = "artifact_version:0192f3c4-5e6a-7b8c-9d0e-0000000000d1@1";
const PARTICIPANT_ID = "0192f3c4-5e6a-7b8c-9d0e-000000000001";
const PARTICIPANT_REF = `participant:${PARTICIPANT_ID}`;
const PARTICIPANT = {
  id: PARTICIPANT_ID,
  subject_id: "017-0001",
  study_id: "CAD-101",
  site_id: "017",
  status: "ACTIVE",
  active_protocol_version: "3.0",
  enrollment_index: 1,
};

const proposal = (overrides = {}) => ({
  ref: `${PROPOSAL}@1`,
  study: STUDY,
  intent: "Query the out-of-range systolic pressure at visit 3",
  plan: {
    ref: PLAN,
    title: "Data review plan",
    number: 1,
    media_type: "text/markdown",
    content_hash: "sha256:plan",
    mask: null,
  },
  affected: [{ ref: `${PARTICIPANT_REF}@4`, mask: null }],
  simulated_impact: null,
  requested_capabilities: ["query.raise"],
  proposed_at: "2026-10-20T09:00:00Z",
  expires_at: "2026-10-27T09:00:00Z",
  proposed_by: "agent:data-reviewer",
  requested_by: "data-manager@sponsor.test",
  proposed_by_kind: "AutomationAgent",
  model_id: "claude-test-model",
  confidence_score: 0.82,
  content_hash: "sha256:proposal",
  status: "Open",
  decided_at: null,
  decided_by: null,
  approval_attestation: null,
  decision_reason: null,
  is_escalated: false,
  escalated_to: null,
  escalation_reason: null,
  mask: null,
  ...overrides,
});

describe("Clinical Canvas AI proposals (ADR-2635, PX-10, PX-17, UX-8)", () => {
  let pinia;
  let router;
  let wrapper;

  beforeEach(() => {
    localStorage.clear();
    clearNodeResolutionCache();
    reloadAiAssistance();
    pinia = createPinia();
    setActivePinia(pinia);
    useAuthStore().user = { id: "reviewer-1", username: "reviewer" };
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
      items: [PARTICIPANT],
      total: 1,
      limit: 50,
      offset: 0,
    });
    vi.mocked(executionApi.getSubjectCounts).mockResolvedValue({
      total: 1,
      counts: { ACTIVE: 1 },
    });
    vi.mocked(ecrfQueriesApi.listSdvAlerts).mockReset();
    vi.mocked(ecrfQueriesApi.listSdvAlerts).mockResolvedValue([]);
    for (const method of Object.values(kernelApi))
      vi.mocked(method).mockReset();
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
    vi.mocked(kernelApi.activity).mockResolvedValue({
      entries: [],
      next: null,
    });
    vi.mocked(kernelApi.listProposals).mockResolvedValue([proposal()]);
    vi.mocked(kernelApi.getProposal).mockResolvedValue(proposal());
    vi.mocked(kernelApi.getCommands).mockResolvedValue([]);
    vi.mocked(kernelApi.listProtocolVersions).mockResolvedValue([]);
    vi.mocked(kernelApi.getNode).mockResolvedValue({
      ref: `${PARTICIPANT_REF}@4`,
      kind: "participant",
      title: "017-0001",
      code: "017-0001",
      status: "Active",
      mask: null,
    });
    vi.spyOn(console, "error").mockImplementation(() => {});
  });

  afterEach(() => {
    wrapper?.unmount();
    wrapper = undefined;
    vi.restoreAllMocks();
  });

  async function open(path = "/studies/CAD-101") {
    await router.push(path);
    await router.isReady();
    wrapper = mount(
      { template: "<router-view />" },
      { global: { plugins: [pinia, router] }, attachTo: document.body }
    );
    await flushPromises();
  }

  const blockers = () =>
    wrapper.findAll("#proposal-approve-blockers li").map((li) => li.text());

  describe("Needs attention on study home", () => {
    it("lists the study's open proposals from the kernel, an agent's with the AI label", async () => {
      await open();

      expect(kernelApi.listProposals).toHaveBeenCalledWith("CAD-101", {
        status: "Open",
        limit: 20,
      });
      const item = wrapper.find("#needs-attention-list li");
      expect(item.find(".ai-label").text()).toContain(
        "Proposed by an AI agent"
      );
      expect(item.find(".ai-label").text()).toContain("claude-test-model");
      const link = wrapper.find("#needs-attention-proposal-0");
      expect(link.text()).toBe(
        "Query the out-of-range systolic pressure at visit 3"
      );
      expect(decodeURIComponent(link.attributes("href"))).toBe(
        `/studies/CAD-101?proposal=${PROPOSAL}@1`
      );
    });

    it("keeps a proposal the reader may not see in place as hidden", async () => {
      vi.mocked(kernelApi.listProposals).mockResolvedValue([
        proposal({ ref: null, intent: null, mask: "NotPermitted" }),
      ]);

      await open();

      expect(wrapper.find("#needs-attention-list li").text()).toContain(
        "Hidden proposal (not permitted)"
      );
      expect(wrapper.find("#needs-attention-proposal-0").exists()).toBe(false);
    });

    it("says so when nothing waits on a decision, and is accessible", async () => {
      vi.mocked(kernelApi.listProposals).mockResolvedValue([]);

      await open();

      expect(wrapper.find("#needs-attention-status").text()).toBe(
        "Nothing is waiting on a decision."
      );
      await expect(wrapper.find("#needs-attention").element).toBeAccessible();
    });

    it("surfaces active CRA SDV modification alerts (PRD-QRY-006) linking to the embedded observation, and is accessible", async () => {
      const formUuid = "0192f3c4-5e6a-7b8c-9d0e-00000000f101";
      const obsUuid = "0192f3c4-5e6a-7b8c-9d0e-00000000b101";
      vi.mocked(kernelApi.listProposals).mockResolvedValue([]);
      vi.mocked(ecrfQueriesApi.listSdvAlerts).mockResolvedValue([
        {
          alert_id: "0192f3c4-5e6a-7b8c-9d0e-00000000a901",
          study_id: "0192f3c4-5e6a-7b8c-9d0e-0000000000a1",
          enrollment_id: "0192f3c4-5e6a-7b8c-9d0e-00000000e101",
          form_id: formUuid,
          observation_id: obsUuid,
          item_id: "SYSBP",
          collection_spec_id: "VS",
          planned_activity_id: "WEEK2",
          site_code: "017",
          subject_code: "017-0001",
          superseded_revision: 1,
          current_revision: 2,
          verified_by: "cra@sponsor.test",
          verified_at: "2026-10-20T08:00:00Z",
          modified_by: "crc@site.test",
          modified_at: "2026-10-20T09:30:00Z",
          message:
            "Previously verified field modified on Subject 017-0001, Visit WEEK2, Field SYSBP",
        },
      ]);

      await open();

      expect(ecrfQueriesApi.listSdvAlerts).toHaveBeenCalledWith({
        studyId: "0192f3c4-5e6a-7b8c-9d0e-0000000000a1",
      });
      const alertItem = wrapper.find(
        '[data-testid="needs-attention-sdv-alert"]'
      );
      expect(alertItem.exists()).toBe(true);
      expect(alertItem.text()).toContain("SDV re-verification required");
      expect(alertItem.text()).toContain(
        "Rev 1 verified by cra@sponsor.test · edited to rev 2 by crc@site.test"
      );
      const link = wrapper.find("#needs-attention-sdv-alert-0");
      expect(link.text()).toBe(
        "Previously verified field modified on Subject 017-0001, Visit WEEK2, Field SYSBP"
      );
      expect(decodeURIComponent(link.attributes("href"))).toBe(
        `/studies/CAD-101?stage=conduct&site=017&form=collection_instance:${formUuid}&item=SYSBP`
      );
      expect(wrapper.find("#needs-attention-status").exists()).toBe(false);
      await expect(wrapper.find("#needs-attention").element).toBeAccessible();
    });

    it("renders Wave-1 attention.sdv_alerts directly without calling listSdvAlerts, links to Conduct observation, and is accessible", async () => {
      const formUuid = "0192f3c4-5e6a-7b8c-9d0e-00000000f202";
      const obsUuid = "0192f3c4-5e6a-7b8c-9d0e-00000000b202";
      kernelApi.getStudyAttention = vi.fn(async () => ({
        study_ref: STUDY,
        proposals: [],
        findings: [],
        sdv_alerts: [
          {
            alert_id: "0192f3c4-5e6a-7b8c-9d0e-00000000a902",
            study_id: "0192f3c4-5e6a-7b8c-9d0e-0000000000a1",
            study_site_id: "0192f3c4-5e6a-7b8c-9d0e-000000000201",
            enrollment_id: "0192f3c4-5e6a-7b8c-9d0e-00000000e101",
            form_id: formUuid,
            observation_id: obsUuid,
            study_code: "CAD-101",
            site_code: "017",
            subject_code: "017-0001",
            collection_spec_id: "VS",
            planned_activity_id: "WEEK4",
            item_id: "DIABP",
            superseded_revision: 2,
            current_revision: 3,
            verified_by: "cra@sponsor.test",
            verified_at: "2026-10-20T08:00:00Z",
            modified_by: "crc@site.test",
            modified_at: "2026-10-20T10:15:00Z",
            reason_for_change: "Source addendum",
            message:
              "Previously verified field modified on Subject 017-0001 - Visit WEEK4 (DIABP)",
          },
        ],
      }));

      try {
        await open();

        expect(kernelApi.getStudyAttention).toHaveBeenCalledWith("CAD-101", {
          limit: 20,
        });
        expect(ecrfQueriesApi.listSdvAlerts).not.toHaveBeenCalled();
        const alertItem = wrapper.find(
          '[data-testid="needs-attention-sdv-alert"]'
        );
        expect(alertItem.exists()).toBe(true);
        expect(alertItem.text()).toContain("SDV re-verification required");
        expect(alertItem.text()).toContain(
          "Rev 2 verified by cra@sponsor.test · edited to rev 3 by crc@site.test"
        );
        const link = wrapper.find("#needs-attention-sdv-alert-0");
        expect(link.text()).toBe(
          "Previously verified field modified on Subject 017-0001 - Visit WEEK4 (DIABP)"
        );
        expect(decodeURIComponent(link.attributes("href"))).toBe(
          `/studies/CAD-101?stage=conduct&site=017&form=collection_instance:${formUuid}&item=DIABP`
        );
        await expect(wrapper.find("#needs-attention").element).toBeAccessible();
      } finally {
        delete kernelApi.getStudyAttention;
      }
    });

    it("skips fallback listSdvAlerts when attention omits sdv_alerts and no active caller session exists", async () => {
      const auth = useAuthStore();
      auth.user = null;
      auth.accessToken = null;
      auth.isAuthenticated = false;
      kernelApi.getStudyAttention = vi.fn(async () => ({
        study_ref: STUDY,
        proposals: [],
        findings: [],
      }));

      try {
        await open();

        expect(kernelApi.getStudyAttention).toHaveBeenCalledWith("CAD-101", {
          limit: 20,
        });
        expect(ecrfQueriesApi.listSdvAlerts).not.toHaveBeenCalled();
      } finally {
        delete kernelApi.getStudyAttention;
      }
    });
  });

  describe("Proposal review", () => {
    it("shows the intent, proposer, model, capabilities and sources, and is accessible", async () => {
      await open(`/studies/CAD-101?proposal=${PROPOSAL}`);

      expect(kernelApi.getProposal).toHaveBeenCalledWith(PROPOSAL);
      expect(wrapper.find("#proposal-review-title").text()).toBe(
        "Query the out-of-range systolic pressure at visit 3"
      );
      expect(wrapper.find("#proposal-review-ai").text()).toContain(
        "claude-test-model"
      );
      expect(wrapper.find("#proposal-review-proposer").text()).toBe(
        "AI agent data-reviewer, for data-manager@sponsor.test"
      );
      expect(wrapper.find("#proposal-review-configuration").text()).toBe(
        "Not recorded for this proposal."
      );
      expect(
        wrapper.find("#proposal-review-configuration").text()
      ).not.toContain("#5385");
      expect(wrapper.find("#proposal-review-hash").text()).toBe(
        "sha256:proposal"
      );
      expect(wrapper.find("#proposal-review-capability-list").text()).toContain(
        "Raise query"
      );
      expect(wrapper.find("#proposal-review-safety").text()).toContain(
        "Nothing"
      );
      expect(wrapper.findAll("#proposal-review-source-list li")).toHaveLength(
        2
      );
      await expect(wrapper.find("#proposal-review").element).toBeAccessible();
    });

    it("offers approval only once each source is opened, and asks for the signature meaning and a reason in plain terms", async () => {
      await open(`/studies/CAD-101?proposal=${PROPOSAL}`);

      const approve = wrapper.find("#btn-approve-proposal");
      expect(approve.attributes("aria-disabled")).toBe("true");
      expect(blockers()).toEqual([
        "Open each source it reasoned over before approving: 2 still to open.",
        "Confirm what your signature means: you approve this proposal.",
        "Give your reason for approving (at least 10 characters); it is recorded with your signature.",
      ]);
      expect(blockers().join(" ")).not.toMatch(/#\d+|ADR-/);

      await wrapper.find("#proposal-source-open-0").trigger("click");
      await flushPromises();
      expect(wrapper.text()).toContain("Data review plan");
      await wrapper.find("#proposal-source-open-1").trigger("click");
      await flushPromises();

      expect(kernelApi.getNode).toHaveBeenCalledWith(`${PARTICIPANT_REF}@4`);
      expect(wrapper.find("#proposal-review-open-rule").text()).toContain(
        "2 of 2 opened"
      );
      expect(blockers()).toEqual([
        "Confirm what your signature means: you approve this proposal.",
        "Give your reason for approving (at least 10 characters); it is recorded with your signature.",
      ]);
      expect(approve.attributes("aria-disabled")).toBe("true");

      // Clicking a source NodeRefChip selects that object in CanvasInspector
      const sourceChip = wrapper
        .findAll("#proposal-review-source-list .node-ref-chip")
        .find((chip) => chip.text().includes("017-0001"));
      await sourceChip.trigger("click");
      await flushPromises();
      expect(router.currentRoute.value.query.node).toBe(`${PARTICIPANT_REF}@4`);
      expect(wrapper.find("#canvas-inspector-title").text()).toBe("017-0001");
    });

    it("counts a missing source summary as opened and explains it in plain terms", async () => {
      vi.mocked(kernelApi.getNode).mockRejectedValue(
        new ApiError("No such node.", 404)
      );
      await open(`/studies/CAD-101?proposal=${PROPOSAL}`);

      await wrapper.find("#proposal-source-open-1").trigger("click");
      await flushPromises();

      expect(wrapper.find("[role=alert]").text()).toContain(
        "Detailed preview isn't available for this participant yet"
      );
      expect(blockers()[0]).toContain("1 still to open");
    });

    it("refuses approval of the reviewer's own proposal and of one with hidden sources without ADR or issue codes", async () => {
      vi.mocked(kernelApi.getProposal).mockResolvedValue(
        proposal({
          proposed_by: "reviewer-1",
          proposed_by_kind: "Person",
          affected: [{ ref: null, mask: "NotPermitted" }],
        })
      );

      await open(`/studies/CAD-101?proposal=${PROPOSAL}`);

      expect(wrapper.find("#proposal-review-ai").exists()).toBe(false);
      expect(blockers()).toEqual([
        "You made this proposal, so another person must approve it.",
        expect.stringContaining("You may not see 1 of the objects it names"),
        "Confirm what your signature means: you approve this proposal.",
        "Give your reason for approving (at least 10 characters); it is recorded with your signature.",
      ]);
      expect(blockers().join(" ")).not.toMatch(/#\d+|ADR-/);
    });

    it("rejects with the reviewer's reason and shows the kernel's decision", async () => {
      vi.mocked(kernelApi.rejectProposal).mockResolvedValue({
        ref: `${PROPOSAL}@2`,
        status: "Rejected",
        content_hash: "sha256:proposal",
        decided_at: "2026-10-20T10:00:00Z",
        decided_by: "reviewer-1",
      });
      await open(`/studies/CAD-101?proposal=${PROPOSAL}`);

      const reject = wrapper.find("#btn-reject-proposal");
      expect(reject.attributes("disabled")).toBeDefined();
      await wrapper
        .find("#proposal-reject-reason")
        .setValue("The value is within the protocol's range.");
      vi.mocked(kernelApi.getProposal).mockResolvedValue(
        proposal({
          status: "Rejected",
          decided_at: "2026-10-20T10:00:00Z",
          decided_by: "reviewer-1",
          decision_reason: "The value is within the protocol's range.",
        })
      );
      await wrapper.find("#proposal-reject-form").trigger("submit");
      await flushPromises();

      expect(kernelApi.rejectProposal).toHaveBeenCalledWith({
        proposalRef: `${PROPOSAL}@1`,
        reason: "The value is within the protocol's range.",
        idempotencyKey: expect.any(String),
      });
      expect(wrapper.find("#proposal-review-state").text()).toBe("Rejected");
      expect(wrapper.find("#proposal-review-decision-text").text()).toContain(
        "Rejected by reviewer-1"
      );
      expect(wrapper.find("#btn-approve-proposal").exists()).toBe(false);
    });

    it("presents a plain status message and collapsible support details when rejection fails", async () => {
      vi.mocked(kernelApi.rejectProposal).mockRejectedValue(
        new ApiError("The proposal is no longer open.", 409)
      );
      await open(`/studies/CAD-101?proposal=${PROPOSAL}`);

      await wrapper.find("#proposal-reject-reason").setValue("Not needed.");
      await wrapper.find("#proposal-reject-form").trigger("submit");
      await flushPromises();

      expect(wrapper.find("#proposal-reject-error").text()).toContain(
        "Proposal couldn't be rejected right now."
      );
      expect(wrapper.find("#proposal-reject-error details").text()).toContain(
        "The proposal is no longer open."
      );
    });
  });

  describe("Assist and the palette's Ask", () => {
    const selectParticipant = () =>
      open(
        `/studies/CAD-101?stage=conduct&section=participants&node=${PARTICIPANT_REF}`
      );

    it("lists the proposals naming the selected node and explains why Ask waits", async () => {
      await selectParticipant();

      await wrapper.find("#verb-assist").trigger("click");
      await flushPromises();

      expect(kernelApi.listProposals).toHaveBeenCalledWith(STUDY, {
        limit: 100,
      });
      expect(wrapper.find("#ai-assist-proposal-0").text()).toBe(
        "Query the out-of-range systolic pressure at visit 3"
      );
      const ask = wrapper.find("#btn-ai-assist-ask");
      expect(ask.attributes("aria-disabled")).toBe("true");
      expect(wrapper.find("#ai-assist-unavailable").text()).toContain(
        "Interactive AI drafting isn't enabled"
      );
      expect(wrapper.find("#ai-assist-unavailable").text()).not.toMatch(
        /#\d+|ADR-|K-/
      );
      await expect(wrapper.find("#ai-assist").element).toBeAccessible();

      await wrapper.find("#btn-ai-assist-act").trigger("click");
      expect(wrapper.find("#verb-act").attributes("aria-pressed")).toBe("true");
    });

    it("leaves out proposals that don't name the selected node", async () => {
      vi.mocked(kernelApi.listProposals).mockResolvedValue([
        proposal({ affected: [] }),
      ]);
      await selectParticipant();

      await wrapper.find("#verb-assist").trigger("click");
      await flushPromises();

      expect(wrapper.find("#ai-assist-proposals").exists()).toBe(false);
      expect(wrapper.find("#ai-assist-status").text()).toBe(
        "No proposal names this yet."
      );
    });

    it("shows plain clinical guidance with collapsible support details when Assist proposals fail to load", async () => {
      await selectParticipant();
      vi.mocked(kernelApi.listProposals).mockRejectedValueOnce(
        new Error("Kernel gateway timeout")
      );

      await wrapper.find("#verb-assist").trigger("click");
      await flushPromises();

      const status = wrapper.find("#ai-assist-status");
      expect(status.attributes("role")).toBe("alert");
      expect(status.text()).toContain(
        "Proposals couldn't be loaded right now."
      );
      expect(status.text()).not.toContain("The kernel");
      expect(status.find("details").text()).toContain("Kernel gateway timeout");
      await expect(wrapper.find("#ai-assist").element).toBeAccessible();
    });

    it("turns a sentence in the palette into a question for Assist on the selection", async () => {
      const body = new DOMWrapper(document.body);
      await selectParticipant();

      await wrapper.find("#btn-open-palette").trigger("click");
      await body
        .find("#canvas-palette-input")
        .setValue("which visits are out of window");
      const options = body.findAll("#canvas-palette-list [role=option]");
      const ask = options.find((o) => o.text().includes("Ask AI"));
      expect(ask?.text()).toContain("Nothing changes until a person decides");
      await ask.trigger("click");
      await flushPromises();

      expect(router.currentRoute.value.query.ask).toBe(
        "which visits are out of window"
      );
      expect(router.currentRoute.value.query.node).toBe(PARTICIPANT_REF);
      expect(wrapper.find("#ai-assist-question").element.value).toBe(
        "which visits are out of window"
      );
    });

    it("offers no Ask for fewer than three words", async () => {
      const body = new DOMWrapper(document.body);
      await open();

      await wrapper.find("#btn-open-palette").trigger("click");
      await body.find("#canvas-palette-input").setValue("conduct");

      expect(body.find("#canvas-palette").text()).not.toContain("Ask AI");
    });
  });

  describe("with AI assistance off", () => {
    it("hides Assist and Ask, keeps Needs attention and review, and remembers the choice", async () => {
      const body = new DOMWrapper(document.body);
      await selectAndTurnOff();

      expect(
        wrapper.find("#btn-ai-assistance").attributes("aria-pressed")
      ).toBe("false");
      expect(localStorage.getItem("cadence.ai.assistance")).toBe("off");
      expect(wrapper.find("#verb-assist").exists()).toBe(false);
      expect(wrapper.find("#ai-assist").exists()).toBe(false);

      await wrapper.find("#btn-open-palette").trigger("click");
      await body
        .find("#canvas-palette-input")
        .setValue("which visits are out of window");
      expect(body.find("#canvas-palette").text()).not.toContain("Ask AI");

      await router.push("/studies/CAD-101");
      await flushPromises();
      expect(wrapper.find("#needs-attention-proposal-0").exists()).toBe(true);

      await router.push(`/studies/CAD-101?proposal=${PROPOSAL}`);
      await flushPromises();
      expect(wrapper.find("#proposal-review-ai").exists()).toBe(true);
      expect(wrapper.find("#proposal-reject-form").exists()).toBe(true);
    });

    async function selectAndTurnOff() {
      await open(
        `/studies/CAD-101?stage=conduct&section=participants&node=${PARTICIPANT_REF}`
      );
      await wrapper.find("#verb-assist").trigger("click");
      await flushPromises();
      expect(wrapper.find("#ai-assist").exists()).toBe(true);
      await wrapper.find("#btn-ai-assistance").trigger("click");
      await flushPromises();
    }
  });

  it("expands #canvas-inspector on ?proposal=proposal:<id> without ?node=, seeds proposal summary, and renders all toolbar verbs", async () => {
    vi.mocked(kernelApi.getProposal).mockResolvedValue(proposal());
    vi.mocked(kernelApi.getNode).mockRejectedValue(
      new ApiError("Proposal node projection pending", 404)
    );

    await router.push(`/studies/CAD-101?proposal=${PROPOSAL}`);
    await router.isReady();
    wrapper = mount(StudyCanvasView, { global: { plugins: [pinia, router] } });
    await flushPromises();

    const inspector = wrapper.find("#canvas-inspector");
    expect(inspector.attributes("data-collapsed")).toBe("false");
    expect(wrapper.find("#canvas-inspector-ref").text()).toContain(PROPOSAL);
    expect(wrapper.find("#canvas-inspector-title").text()).toBe(
      "Query the out-of-range systolic pressure at visit 3"
    );
    const verbIds = wrapper
      .findAll('#canvas-inspector [role="toolbar"] button')
      .map((btn) => btn.attributes("id"));
    expect(verbIds).toEqual([
      "verb-details",
      "verb-trace",
      "verb-impact",
      "verb-explain",
      "verb-simulate",
      "verb-act",
      "verb-assist",
    ]);
  });
});
