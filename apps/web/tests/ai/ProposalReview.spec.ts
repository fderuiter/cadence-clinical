import { describe, it, expect, vi, beforeEach } from "vitest";
import { defineComponent, h } from "vue";
import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { ApiError } from "../../src/api/client";
import { aiPlansApi, type AgentPlan } from "../../src/api/ai/plans";
import { kernelApi, type KernelProposal } from "../../src/api/kernelApi";
import { clearNodeResolutionCache } from "../../src/canvas/nodeResolver";
import ProposalReview from "../../src/components/ai/ProposalReview.vue";

vi.mock("../../src/api/kernelApi", () => ({
  kernelApi: {
    getProposal: vi.fn(),
    approveProposal: vi.fn(),
    rejectProposal: vi.fn(),
    getNode: vi.fn(),
  },
}));

vi.mock("../../src/api/ai/plans", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../../src/api/ai/plans")>()),
  aiPlansApi: { getPlan: vi.fn() },
}));

/** Stands in for the step-up dialog: the test signs through its on-sign callback, as the real dialog does. */
const SignatureDialog = defineComponent({
  name: "SignatureDialogStub",
  props: {
    isOpen: Boolean,
    actionUrl: { type: String, default: "" },
    semanticAction: { type: String, default: "" },
    reasons: { type: Array, default: null },
    onSign: { type: Function, default: null },
  },
  emits: ["success", "cancel"],
  setup: () => () => h("div", { id: "signature-dialog" }),
});
vi.mock("../../src/components/SignatureCaptureModal.vue", () => ({
  default: SignatureDialog,
}));

const PROPOSAL = "proposal:0192f3c4-5e6a-7b8c-9d0e-0000000000e1";
const PLAN = "artifact_version:0192f3c4-5e6a-7b8c-9d0e-0000000000d1";
const OBSERVATION = "observation:0192f3c4-5e6a-7b8c-9d0e-000000000031";
const HIDDEN = "observation:0192f3c4-5e6a-7b8c-9d0e-000000000032";
const UUID = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i;

function proposal(overrides: Partial<KernelProposal> = {}): KernelProposal {
  return {
    ref: PROPOSAL,
    study: "study:0192f3c4-5e6a-7b8c-9d0e-0000000000a1",
    intent: "Query the out-of-range potassium at visit 3",
    plan: {
      ref: PLAN,
      title: "Agent plan: Query the out-of-range potassium",
      number: 1,
      media_type: "application/vnd.cadence.agent-plan+json",
      content_hash: "sha256:plan",
      mask: null,
    },
    affected: [],
    simulated_impact: null,
    requested_capabilities: ["observation.query"],
    proposed_at: "2026-12-08T09:00:00Z",
    expires_at: "2026-12-15T09:00:00Z",
    proposed_by: "agent:data_review.query_draft",
    proposed_by_kind: "AutomationAgent",
    requested_by: "data-manager@sponsor.test",
    model_id: "claude-opus-5",
    confidence_score: null,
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
  } as KernelProposal;
}

function plan(overrides: Partial<AgentPlan> = {}): AgentPlan {
  return {
    plan_ref: PLAN,
    content_hash: "sha256:plan",
    hash_verified: true,
    media_type: "application/vnd.cadence.agent-plan+json",
    schema: "cadence.agent-plan/1",
    header: {
      task_key: "data_review.query_draft",
      task_version: 1,
      configuration_hash: "sha256:config",
      risk_class: "Medium",
      model_id: "claude-opus-5",
      created_at: "2026-12-08T09:00:00Z",
    },
    intent: "Query the out-of-range potassium at visit 3",
    claims: [
      {
        text: "Potassium at visit 3 is above the reference range.",
        citations: [
          {
            ref: OBSERVATION,
            kind: "observation",
            title: "Potassium, visit 3",
            mask: null,
          },
          {
            ref: HIDDEN,
            kind: "observation",
            title: null,
            mask: "not_permitted",
          },
        ],
        values: [{ ref: OBSERVATION, display: "5.9 mmol/L", mask: null }],
      },
    ],
    affected: [
      {
        ref: OBSERVATION,
        kind: "observation",
        title: "Potassium, visit 3",
        mask: null,
      },
    ],
    requested_capabilities: ["observation.query"],
    dropped: [{ kind: "claim", index: 1, reason: "citation_not_read" }],
    tool_calls: [
      {
        tool: "kernel.read",
        error_code: null,
        started_at: "2026-12-08T09:00:00Z",
        finished_at: "2026-12-08T09:00:01Z",
      },
    ],
    ...overrides,
  } as AgentPlan;
}

let wrapper: VueWrapper;

async function mountReview(): Promise<VueWrapper> {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      {
        path: "/studies/:studyCode",
        name: "study",
        component: { render: () => null },
      },
      { path: "/:pathMatch(.*)*", component: { render: () => null } },
    ],
  });
  await router.push("/studies/CAD-101");
  wrapper = mount(ProposalReview, {
    props: {
      studyCode: "CAD-101",
      proposalRef: PROPOSAL,
      reviewer: "reviewer-1",
    },
    global: { plugins: [router] },
    attachTo: document.body,
  });
  await flushPromises();
  return wrapper;
}

const blockers = () =>
  wrapper.findAll("#proposal-approve-blockers li").map((li) => li.text());

async function openPlan() {
  await wrapper.find("#proposal-source-open-0").trigger("click");
  await vi.waitFor(() =>
    expect(wrapper.find("#proposal-plan").exists()).toBe(true)
  );
  await flushPromises();
}

describe("ProposalReview signing (ADR-2635, 21 CFR Part 11)", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    clearNodeResolutionCache();
    vi.mocked(kernelApi.getProposal).mockReset().mockResolvedValue(proposal());
    vi.mocked(kernelApi.approveProposal).mockReset();
    vi.mocked(kernelApi.getNode).mockReset();
    vi.mocked(aiPlansApi.getPlan).mockReset().mockResolvedValue(plan());
    document.body.innerHTML = "";
  });

  it("shows the stored plan with titled, clickable citations and no raw identifiers, and is accessible", async () => {
    await mountReview();
    await openPlan();

    expect(aiPlansApi.getPlan).toHaveBeenCalledWith(PLAN);
    expect(wrapper.find("#proposal-review-configuration").text()).toBe(
      "data_review.query_draft version 1, medium risk"
    );
    expect(wrapper.find("#proposal-plan-verification").text()).toContain(
      "Verified"
    );
    const claims = wrapper.find("#proposal-plan-claims");
    expect(claims.text()).toContain(
      "Potassium at visit 3 is above the reference range."
    );
    expect(claims.findAll(".node-ref-chip").map((c) => c.text())).toEqual([
      "Observation: Potassium, visit 3",
    ]);
    expect(claims.text()).toContain("Hidden observation (not permitted)");
    expect(claims.text()).toContain("Value read: 5.9 mmol/L");
    expect(wrapper.find("#proposal-plan-dropped").text()).toContain(
      "a citation the agent never read"
    );
    expect(wrapper.find("#proposal-review").text()).not.toMatch(UUID);
    expect(wrapper.find("#proposal-review").text()).not.toMatch(
      /select |from intelligence\./i
    );
    await expect(wrapper.find("#proposal-review").element).toBeAccessible();
  });

  it("signs only after the meaning is confirmed and a reason given, then approves over the reviewed digest", async () => {
    await mountReview();
    const approve = wrapper.find("#btn-approve-proposal");
    expect(approve.attributes("aria-disabled")).toBe("true");
    expect(blockers()).toEqual([
      "Confirm what your signature means: you approve this proposal.",
      "Give your reason for approving (at least 10 characters); it is recorded with your signature.",
    ]);

    await wrapper.find("#proposal-approve-form").trigger("submit");
    expect(wrapper.find("#signature-dialog").exists()).toBe(false);

    await wrapper.find("#proposal-approve-meaning-confirm").setValue(true);
    await wrapper
      .find("#proposal-approve-reason")
      .setValue("Reviewed the cited potassium value");
    expect(blockers()).toEqual([]);
    expect(approve.attributes("aria-disabled")).toBeUndefined();

    await wrapper.find("#proposal-approve-form").trigger("submit");
    await flushPromises();
    const dialog = wrapper.findComponent(SignatureDialog);
    expect(dialog.props("actionUrl")).toBe(
      `/api/v1/kernel/proposals/${PROPOSAL}/approval`
    );
    expect(dialog.props("semanticAction")).toBe("kernel.proposal.approve");
    expect(dialog.props("reasons")).toEqual(["Approved"]);

    vi.mocked(kernelApi.approveProposal).mockResolvedValue({
      ref: PROPOSAL,
      status: "Approved",
      content_hash: "sha256:proposal",
      decided_at: "2026-12-08T10:00:00Z",
      decided_by: "reviewer-1",
    } as never);
    await (dialog.props("onSign") as (token: string) => Promise<unknown>)(
      "sig-token-1"
    );
    expect(kernelApi.approveProposal).toHaveBeenCalledWith({
      proposalRef: PROPOSAL,
      expectedContentHash: "sha256:proposal",
      sigToken: "sig-token-1",
      reason: "Reviewed the cited potassium value",
      idempotencyKey: expect.any(String),
    });

    vi.mocked(kernelApi.getProposal).mockResolvedValue(
      proposal({
        status: "Approved",
        decided_by: "reviewer-1",
        decided_at: "2026-12-08T10:00:00Z",
      })
    );
    dialog.vm.$emit("success");
    await flushPromises();
    expect(wrapper.emitted("decided")).toEqual([["Approved"]]);
    expect(wrapper.find("#proposal-review-decision-text").text()).toContain(
      "Approved by reviewer-1"
    );
    expect(wrapper.find("#btn-approve-proposal").exists()).toBe(false);
  });

  it("asks for every source to be opened when the plan's task configuration is high risk", async () => {
    vi.mocked(aiPlansApi.getPlan).mockResolvedValue(
      plan({ header: { ...plan().header!, risk_class: "High" } })
    );
    await mountReview();
    expect(blockers()[0]).toBe(
      "Open each source it reasoned over before approving: 1 still to open."
    );
    await openPlan();
    expect(blockers()[0]).not.toContain("still to open");
  });

  it("refuses to sign a plan that no longer matches its digest or could not be read", async () => {
    vi.mocked(aiPlansApi.getPlan).mockResolvedValue(
      plan({ hash_verified: false })
    );
    await mountReview();
    expect(blockers()).toContain(
      "The stored plan no longer matches its verification digest, so it can't be approved. Reject it and ask for a new proposal."
    );
    await openPlan();
    expect(wrapper.find("#proposal-plan-verification").attributes("role")).toBe(
      "alert"
    );

    wrapper.unmount();
    vi.mocked(aiPlansApi.getPlan).mockRejectedValue(
      new ApiError("Not visible", 403)
    );
    await mountReview();
    expect(blockers()).toContain(
      "The stored plan couldn't be read, so it can't be reviewed. Try again before approving."
    );
  });

  it("keeps the proposal open and explains a refused signature", async () => {
    await mountReview();
    await wrapper.find("#proposal-approve-meaning-confirm").setValue(true);
    await wrapper
      .find("#proposal-approve-reason")
      .setValue("Reviewed the cited potassium value");
    await wrapper.find("#proposal-approve-form").trigger("submit");
    await flushPromises();

    vi.mocked(kernelApi.approveProposal).mockRejectedValue(
      new ApiError("Re-authentication required", 401)
    );
    const onSign = wrapper.findComponent(SignatureDialog).props("onSign") as (
      t: string
    ) => Promise<unknown>;
    await expect(onSign("stale-token")).rejects.toThrow();
    await flushPromises();
    expect(wrapper.find("#proposal-approve-error").text()).toContain(
      "couldn't be approved"
    );
    expect(wrapper.find("#proposal-review-state").text()).toBe("Open");
  });
});
