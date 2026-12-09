import { computed, ref } from "vue";
import { MINIMUM_CHANGE_REASON_LENGTH } from "../api/changeReason";
import {
  PROPOSAL_APPROVE_SEMANTIC_ACTION,
  proposalApproveAction,
} from "../api/kernel/proposals";
import { kernelApi, type KernelProposal } from "../api/kernelApi";
import { approvalBlockers, type PlanReviewState } from "../ai/proposals";

export type { KernelProposal };

/** What the approval needs from the review screen, read on every check. */
export interface ProposalApprovalSource {
  proposal: () => KernelProposal;
  reviewer: () => string;
  opened: () => ReadonlySet<string>;
  planState: () => PlanReviewState;
  riskClass: () => string | null;
}

/** The only meaning a proposal approval is signed with (21 CFR 11.50). */
export const APPROVAL_MEANINGS = ["Approved"];

/**
 * Approval of an open proposal as a 21 CFR Part 11 electronic signature (ADR-2489 §4.2, ADR-2635): the reviewer
 * confirms the signature means Approved and gives a reason; the step-up dialog then supplies a single-use token bound
 * to the approval route, and the kernel records an Approved attestation over the reviewed digest and approves it.
 */
export function useProposalApproval(source: ProposalApprovalSource) {
  const meaningConfirmed = ref(false);
  const reason = ref("");
  const error = ref("");
  const busy = ref(false);
  const signing = ref(false);
  let idempotencyKey = "";

  const blockers = computed(() =>
    approvalBlockers(source.proposal(), {
      reviewer: source.reviewer(),
      opened: source.opened(),
      plan: source.planState(),
      riskClass: source.riskClass(),
      meaningConfirmed: meaningConfirmed.value,
      reason: reason.value,
      minimumReasonLength: MINIMUM_CHANGE_REASON_LENGTH,
    })
  );

  const actionUrl = computed(() =>
    proposalApproveAction(source.proposal().ref ?? "")
  );

  function reset() {
    meaningConfirmed.value = false;
    reason.value = "";
    error.value = "";
    signing.value = false;
    idempotencyKey = "";
  }

  function start() {
    if (!source.proposal().ref || blockers.value.length || busy.value) return;
    error.value = "";
    idempotencyKey ||= globalThis.crypto.randomUUID();
    signing.value = true;
  }

  /** Called by the signature dialog with a fresh step-up token bound to this approval. */
  async function signWithToken(sigToken: string) {
    const { ref: proposalRef, content_hash: expectedContentHash } =
      source.proposal();
    if (!proposalRef || !expectedContentHash) return;
    busy.value = true;
    try {
      return await kernelApi.approveProposal({
        proposalRef,
        expectedContentHash,
        sigToken,
        reason: reason.value.trim(),
        idempotencyKey,
      });
    } catch (e) {
      error.value = e instanceof Error ? e.message : String(e);
      throw e;
    } finally {
      busy.value = false;
    }
  }

  return {
    meaningConfirmed,
    reason,
    error,
    busy,
    signing,
    blockers,
    actionUrl,
    semanticAction: PROPOSAL_APPROVE_SEMANTIC_ACTION,
    reset,
    start,
    signWithToken,
  };
}
