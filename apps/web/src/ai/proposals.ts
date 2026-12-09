import type { KernelProposal } from "../api/kernelApi";

/**
 * Review rules for a kernel Proposal on the Canvas (ADR-2489, ADR-2630 §4.6, ADR-2635). The kernel decides; these
 * rules only decide what the screen asks of the reviewer before it offers a decision, and say why a control is
 * disabled (UX-9). They never relax a kernel rule: the kernel refuses self-approval, a stale hash and an expired
 * proposal whatever the screen shows.
 */

/** The media type of a plan the governed agent runtime stored; only these have a structured plan view. */
export const AGENT_PLAN_MEDIA_TYPE = "application/vnd.cadence.agent-plan+json";

/** True when an automation agent proposed it, so it carries the AI colour and label (UX-8). */
export function isAgentProposal(proposal: KernelProposal): boolean {
  return proposal.proposed_by_kind === "AutomationAgent";
}

/** A source the reviewer can open: the plan or an object the proposal names. */
export interface ProposalSource {
  ref: string;
  role: "plan" | "affected";
  /** Why the reviewer may not see it, or null when they may. */
  mask: string | null;
}

/** The plan first, then the affected objects in the order proposed. */
export function proposalSources(proposal: KernelProposal): ProposalSource[] {
  const sources: ProposalSource[] = [];
  if (proposal.plan) {
    sources.push({
      ref: proposal.plan.ref,
      role: "plan",
      mask: proposal.plan.mask,
    });
  }
  for (const item of proposal.affected ?? []) {
    sources.push({ ref: item.ref, role: "affected", mask: item.mask });
  }
  return sources;
}

/**
 * How closely the reviewer must check before approving. A high-risk task configuration requires each source to be
 * opened (ADR-2630 §4.6). An agent's proposal takes the risk class of the task configuration its stored plan names;
 * when the plan names none the screen reviews it as high risk, so it never asks less than the strictest configuration.
 */
export type ReviewRisk = "high" | "standard";

export function reviewRisk(
  proposal: KernelProposal,
  riskClass?: string | null
): ReviewRisk {
  if (!isAgentProposal(proposal)) return "standard";
  return riskClass === "Low" || riskClass === "Medium" ? "standard" : "high";
}

/** What the screen knows of the stored plan: none to read, still loading, read and verified, changed, or unreadable. */
export type PlanReviewState =
  "none" | "loading" | "verified" | "unverified" | "unavailable";

/** One reason the screen cannot offer approval yet, in words the reviewer can act on. */
export interface ApprovalBlocker {
  id:
    | "not-open"
    | "own-proposal"
    | "hidden-sources"
    | "unopened-sources"
    | "plan-loading"
    | "plan-unverified"
    | "plan-unavailable"
    | "meaning-unconfirmed"
    | "reason-missing";
  text: string;
}

export interface ApprovalContext {
  /** The signed-in person's id, as the kernel records actors. */
  reviewer: string;
  /** Sources the reviewer has opened on this screen. */
  opened: ReadonlySet<string>;
  /** The stored plan's state; an agent plan must be read and verified before it can be approved. */
  plan?: PlanReviewState;
  /** The plan's task configuration risk class, when the plan names one. */
  riskClass?: string | null;
  /** True once the reviewer has confirmed the signature means Approved (21 CFR 11.50). */
  meaningConfirmed: boolean;
  /** The reviewer's reason for approving, recorded with the signature. */
  reason: string;
  /** The shortest reason the kernel accepts. */
  minimumReasonLength: number;
}

/** Every reason approval can't be offered now; empty when the reviewer may sign. */
export function approvalBlockers(
  proposal: KernelProposal,
  {
    reviewer,
    opened,
    plan = "none",
    riskClass = null,
    meaningConfirmed,
    reason,
    minimumReasonLength,
  }: ApprovalContext
): ApprovalBlocker[] {
  const blockers: ApprovalBlocker[] = [];
  if (proposal.status !== "Open") {
    blockers.push({
      id: "not-open",
      text: `This proposal is ${(proposal.status ?? "not open").toLowerCase()}, so it can no longer be approved.`,
    });
    return blockers;
  }
  if (proposal.proposed_by === reviewer) {
    blockers.push({
      id: "own-proposal",
      text: "You made this proposal, so another person must approve it.",
    });
  }
  const sources = proposalSources(proposal);
  const hidden = sources.filter((s) => s.mask !== null).length;
  if (hidden > 0) {
    blockers.push({
      id: "hidden-sources",
      text: `You may not see ${hidden} of the objects it names, so you can't review all of it. Ask someone who can see them to approve it.`,
    });
  }
  if (reviewRisk(proposal, riskClass) === "high") {
    const left = sources.filter(
      (s) => s.mask === null && !opened.has(s.ref)
    ).length;
    if (left > 0) {
      blockers.push({
        id: "unopened-sources",
        text: `Open each source it reasoned over before approving: ${left} still to open.`,
      });
    }
  }
  const planProblem = planBlocker(plan);
  if (planProblem) blockers.push(planProblem);
  blockers.push(
    ...signatureBlockers(meaningConfirmed, reason, minimumReasonLength)
  );
  return blockers;
}

const PLAN_BLOCKERS: Partial<Record<PlanReviewState, ApprovalBlocker>> = {
  loading: { id: "plan-loading", text: "The stored plan is still loading." },
  unverified: {
    id: "plan-unverified",
    text: "The stored plan no longer matches its verification digest, so it can't be approved. Reject it and ask for a new proposal.",
  },
  unavailable: {
    id: "plan-unavailable",
    text: "The stored plan couldn't be read, so it can't be reviewed. Try again before approving.",
  },
};

/** Why the stored plan stops approval, or null when it is verified or there is none to read. */
function planBlocker(plan: PlanReviewState): ApprovalBlocker | null {
  return PLAN_BLOCKERS[plan] ?? null;
}

/** What the signature itself still needs: its meaning confirmed and a reason (21 CFR 11.50). */
function signatureBlockers(
  meaningConfirmed: boolean,
  reason: string,
  minimumReasonLength: number
): ApprovalBlocker[] {
  const blockers: ApprovalBlocker[] = [];
  if (!meaningConfirmed) {
    blockers.push({
      id: "meaning-unconfirmed",
      text: "Confirm what your signature means: you approve this proposal.",
    });
  }
  if (reason.trim().length < minimumReasonLength) {
    blockers.push({
      id: "reason-missing",
      text: `Give your reason for approving (at least ${minimumReasonLength} characters); it is recorded with your signature.`,
    });
  }
  return blockers;
}

/** "proposal.reject" or "protocol.approve" in plain words: "Approve protocol". */
export function capabilityWords(token: string): string {
  const [resource, verb] = token.split(".");
  if (!verb) return token;
  const action = verb.replace(/_/g, " ");
  const subject = resource.replace(/_/g, " ");
  return `${action.charAt(0).toUpperCase()}${action.slice(1)} ${subject}`;
}
