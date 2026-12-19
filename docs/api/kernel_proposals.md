# kernel_proposals API

Generated from `docs/openapi/kernel_proposals_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/kernel/proposals/{proposalRef}` | KernelGetProposal | One proposal with its intent, plan, affected objects, requested capabilities, model, content hash and decision. |
| `POST` | `/api/v1/kernel/proposals/{proposalRef}/approval` | KernelApproveProposal | Records a 21 CFR Part 11 Approved attestation by the signer over the proposal's content hash and approves the open proposal (proposal.approve). Approval does not execute it. |
| `POST` | `/api/v1/kernel/proposals/{proposalRef}/rejection` | KernelRejectProposal | Rejects an open proposal; the signed reason for change is the rejection reason (proposal.reject). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/proposals` | KernelListProposals | A study's proposals, newest first, optionally only those with one status (Open, Approved, Rejected, Withdrawn, Expired). |
