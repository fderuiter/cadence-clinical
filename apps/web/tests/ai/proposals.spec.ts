import { describe, it, expect } from "vitest";
import { mount } from "@vue/test-utils";
import type { KernelProposal } from "../../src/api/kernelApi";
import {
  approvalBlockers,
  capabilityWords,
  isAgentProposal,
  proposalSources,
  reviewRisk,
} from "../../src/ai/proposals";
import AiLabel from "../../src/components/ai/AiLabel.vue";

const PLAN = "artifact_version:0192f3c4-5e6a-7b8c-9d0e-0000000000d1@1";
const NODE = "participant:0192f3c4-5e6a-7b8c-9d0e-000000000001@4";

function proposal(overrides: Partial<KernelProposal> = {}): KernelProposal {
  return {
    ref: "proposal:0192f3c4-5e6a-7b8c-9d0e-0000000000e1@1",
    study: "study:0192f3c4-5e6a-7b8c-9d0e-0000000000a1@2",
    intent: "Raise a query",
    plan: {
      ref: PLAN,
      title: "Plan",
      number: 1,
      media_type: "text/markdown",
      content_hash: "sha256:plan",
      mask: null,
    },
    affected: [{ ref: NODE, mask: null }],
    simulated_impact: null,
    requested_capabilities: ["query.raise"],
    proposed_at: "2026-10-20T09:00:00Z",
    expires_at: "2026-10-27T09:00:00Z",
    proposed_by: "data-reviewer",
    proposed_by_kind: "AutomationAgent",
    model_id: "model",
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

const SIGNED = {
  meaningConfirmed: true,
  reason: "Reviewed every cited record",
  minimumReasonLength: 5,
};

const ids = (
  p: KernelProposal,
  opened: string[] = [],
  approval: Partial<Parameters<typeof approvalBlockers>[1]> = {}
) =>
  approvalBlockers(p, {
    reviewer: "reviewer-1",
    opened: new Set(opened),
    ...SIGNED,
    ...approval,
  }).map((b) => b.id);

describe("proposal review rules (ADR-2635)", () => {
  it("lists the plan first, then the affected objects", () => {
    expect(proposalSources(proposal()).map((s) => [s.role, s.ref])).toEqual([
      ["plan", PLAN],
      ["affected", NODE],
    ]);
  });

  it("reviews an agent's proposal as high risk and a person's as standard", () => {
    expect(isAgentProposal(proposal())).toBe(true);
    expect(reviewRisk(proposal())).toBe("high");
    const person = proposal({ proposed_by_kind: "Person" });
    expect(isAgentProposal(person)).toBe(false);
    expect(reviewRisk(person)).toBe("standard");
  });

  it("takes an agent proposal's risk from its plan's task configuration, never less strict when unknown", () => {
    expect(reviewRisk(proposal(), "High")).toBe("high");
    expect(reviewRisk(proposal(), "Medium")).toBe("standard");
    expect(reviewRisk(proposal(), "Low")).toBe("standard");
    expect(reviewRisk(proposal(), null)).toBe("high");
    expect(reviewRisk(proposal(), "Unexpected")).toBe("high");
    expect(ids(proposal(), [], { riskClass: "Low" })).toEqual([]);
  });

  it("asks for every visible source to be opened on a high-risk proposal", () => {
    expect(ids(proposal())).toEqual(["unopened-sources"]);
    expect(ids(proposal(), [PLAN])).toEqual(["unopened-sources"]);
    expect(ids(proposal(), [PLAN, NODE])).toEqual([]);
    expect(ids(proposal({ proposed_by_kind: "Person" }))).toEqual([]);
  });

  it("refuses the proposer and hidden sources", () => {
    const own = proposal({
      proposed_by: "reviewer-1",
      proposed_by_kind: "Person",
      affected: [{ ref: "masked:1", mask: "NotPermitted" }],
    });
    expect(ids(own)).toEqual(["own-proposal", "hidden-sources"]);
  });

  it("asks for the signature's meaning and a reason before it can be signed (21 CFR 11.50)", () => {
    const person = proposal({ proposed_by_kind: "Person" });
    expect(ids(person, [], { meaningConfirmed: false, reason: "" })).toEqual([
      "meaning-unconfirmed",
      "reason-missing",
    ]);
    expect(ids(person, [], { reason: "  ok  " })).toEqual(["reason-missing"]);
    const texts = approvalBlockers(person, {
      reviewer: "reviewer-1",
      opened: new Set(),
      meaningConfirmed: false,
      reason: "",
      minimumReasonLength: 5,
    }).map((b) => b.text);
    expect(texts.join(" ")).not.toMatch(/#\d+|ADR-|[0-9a-f]{8}-[0-9a-f]{4}/);
  });

  it("refuses a stored plan that is loading, changed or unreadable", () => {
    const person = proposal({ proposed_by_kind: "Person" });
    expect(ids(person, [], { plan: "verified" })).toEqual([]);
    expect(ids(person, [], { plan: "loading" })).toEqual(["plan-loading"]);
    expect(ids(person, [], { plan: "unverified" })).toEqual([
      "plan-unverified",
    ]);
    expect(ids(person, [], { plan: "unavailable" })).toEqual([
      "plan-unavailable",
    ]);
  });

  it("offers nothing on a decided or expired proposal", () => {
    expect(ids(proposal({ status: "Expired" }), [], { reason: "" })).toEqual([
      "not-open",
    ]);
  });

  it("puts a capability in plain words", () => {
    expect(capabilityWords("query.raise")).toBe("Raise query");
    expect(capabilityWords("protocol_version.approve")).toBe(
      "Approve protocol version"
    );
    expect(capabilityWords("bare")).toBe("bare");
  });
});

describe("AI label (UX-8)", () => {
  it("says AI in words, names the model and configuration, and is accessible", async () => {
    const wrapper = mount(AiLabel, {
      props: {
        label: "Proposed by an AI agent",
        model: "model-x",
        configuration: "data-review@3",
      },
    });

    expect(wrapper.find(".ai-mark").text()).toBe("AI");
    expect(wrapper.text()).toContain(
      "Proposed by an AI agent · model-x · configuration data-review@3"
    );
    expect(wrapper.attributes("title")).toContain("A person reviews");
    await expect(wrapper.element).toBeAccessible();
  });
});
