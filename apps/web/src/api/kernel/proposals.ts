import { lazyKernelAction, type KernelSchemas } from "./shared";

const loadRouteTransport = () => import("./proposals.transport");

export type KernelProposal = KernelSchemas["Kernel_KernelProposalResponse"];
export type KernelProposalState =
  KernelSchemas["Kernel_KernelProposalStateResponse"];

/** A proposal's status as the kernel derives it: an open proposal past its expiry reads as Expired (ADR-2489). */
export type KernelProposalStatus =
  "Open" | "Approved" | "Rejected" | "Withdrawn" | "Expired";

/** A rejection of one proposal; the reason is stored as the decision reason and in the audit trail. */
export interface KernelProposalRejection {
  proposalRef: string;
  reason: string;
  /** One key per rejection the user confirms, reused if that request is retried. */
  idempotencyKey: string;
}

/** A signed approval of one proposal (21 CFR 11.50/11.70): the signer's meaning, the hash they reviewed and a reason. */
export interface KernelProposalApproval {
  proposalRef: string;
  /** The proposal content hash the signer reviewed; the kernel refuses any other. */
  expectedContentHash: string;
  /** The step-up token bound to this approval's route and semantic action. */
  sigToken: string;
  reason: string;
  /** One key per approval the user signs, reused if that request is retried. */
  idempotencyKey: string;
}

/** The semantic action a proposal approval's step-up token carries. */
export const PROPOSAL_APPROVE_SEMANTIC_ACTION = "kernel.proposal.approve";

/** The route a proposal approval's step-up token is bound to. */
export function proposalApproveAction(proposalRef: string): string {
  const at = proposalRef.indexOf("@");
  const ref = at < 0 ? proposalRef : proposalRef.slice(0, at);
  return `/api/v1/kernel/proposals/${ref}/approval`;
}

export const kernelProposalsApi = {
  /**
   * A study's proposals, newest first (GET /api/v1/kernel/studies/{studyRef}/proposals). A proposal the reader may
   * not see comes back masked; an affected object they may not see keeps its place with its mask (ADR-2471).
   */
  listProposals: lazyKernelAction(loadRouteTransport, "executeListProposals"),

  /** One proposal with its plan, affected objects, requested capabilities, model, content hash and decision. */
  getProposal: lazyKernelAction(loadRouteTransport, "executeGetProposal"),

  /**
   * Rejects an open proposal with a reason (POST /api/v1/kernel/proposals/{proposalRef}/rejection). Rejects with an
   * ApiError of status 409 when the proposal is already decided or expired, 422 without a reason and 403 without
   * proposal.reject in its study.
   */
  rejectProposal: lazyKernelAction(loadRouteTransport, "executeRejectProposal"),

  /**
   * Approves an open proposal with a step-up electronic signature (POST /api/v1/kernel/proposals/{proposalRef}/approval).
   * The kernel records an Approved attestation by the signer over the proposal's hash, then approves it. Rejects with an
   * ApiError of status 401 for a missing or reused signature token and 409 when the proposal changed or was decided.
   */
  approveProposal: lazyKernelAction(
    loadRouteTransport,
    "executeApproveProposal"
  ),
};
