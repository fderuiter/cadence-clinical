# ADR-FRONTEND-20261201-align-ticket-step-up-signing-with-gateway-sig-token-contract: Align Ticket Step-Up Signing with Gateway sig_token Contract

- **Status:** Accepted
- **Date:** 2026-12-01
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-SEC-001

---

## 1. Context & Problem Statement

Gateway step-up verification (`POST /api/v1/auth/signature-verification` in `apps/gateway/src/Signatures/SignatureTokenEndpoints.cs` and `docs/SDLC/Signature_Token_Cryptographic_Contract.md`) issues `{ sig_token, expires_in }` with a 5-attempt-per-minute rate limit, while downstream ticket signing (`POST /api/v1/tickets/{ticket_id}/sign`) consumes `X-Sig-Token` (`tickets.ticket.sign`) and persists the consumed token identifier on `TicketResponseDto.signature_token`.

Ticket closure signing on `/tickets` drifted from this contract in three places:

1. **Disabled Shared `sig_token` Invariant (`PRD-SEC-001`):** `apps/web/src/api/ticketsApi.ts` (`verifyTicketSignature`) passed `{ requireSigToken: false }` to `requestStepUpSignature` and typed the response with `signature_token`, while `packages/ui/signing.js` (`requestStepUpSignature`) checked `sigToken.length === 0` without trimming whitespace-only values.
2. **Client-Side Demo Bypass & Missing `verified.sig_token` Handoff (`PRD-SYS-001`):** `apps/web/src/components/tickets/TicketSignModal.vue` passed `verified.signature_token` (`undefined` against the gateway) to `ticketsApi.signTicket` in live mode (triggering client-side HTTP `401`) and bypassed both `verifyTicketSignature` and `signTicket` in demo mode via a fabricated `btoa(...)` token, while `TicketsView.vue` (`handleTicketSigned`) skipped merging `signedTicket` in demo mode.
3. **Missing MSW Endpoint for Demo Ticket Signing:** `apps/web/src/mocks/handlers/etmfAndTicketsHandlers.js` and `apps/web/src/mocks/domains/knowledgeAndTickets.js` omitted `POST /api/v1/tickets/:ticketId/sign`, causing real demo calls to hit the fail-closed `501` boundary.

## 2. Decision Drivers & Constraints

- **Fail-Closed Step-Up Token Validation (`PRD-SEC-001`):** Missing or whitespace-only `sig_token` responses from `POST /api/v1/auth/signature-verification` must fail immediately inside `packages/ui/signing.js` (`requestStepUpSignature`) before any downstream mutation request executes.
- **Live and Demo Parity Without Backend Drift (`PRD-SYS-001`):** Both live and demo modes on `/tickets` must execute `verifyTicketSignature` -> `signTicket` using `verified.sig_token` in `X-Sig-Token`, while keeping `apps/tickets` C# endpoints and `TicketResponseDto.signature_token` JTI display unchanged.
- **Stateful MSW Header & Duplicate-Sign Enforcement:** Demo MSW handlers must enforce non-empty `X-Sig-Token` (`401`), non-empty `X-Change-Reason` (`400`), unknown-ticket `404`, and duplicate-signature `409` responses.

## 3. Options Considered

### Option 1: Enforce Trimmed `sig_token` Validation in `packages/ui/signing.js`, Type `verifyTicketSignature` as `StepUpSignatureResponse`, Unify `TicketSignModal` / `TicketsView`, and Mount Stateful MSW `POST /api/v1/tickets/:ticketId/sign` (Selected)

- **Overview:** Tighten `packages/ui/signing.js` (`requestStepUpSignature`) to reject whitespace-only `sig_token` values (`sigToken.trim().length === 0`). Remove `{ requireSigToken: false }` in `apps/web/src/api/ticketsApi.ts` (`verifyTicketSignature`), type its return value as `Promise<StepUpSignatureResponse>` from `apps/web/src/api/signatureVerification.ts`, and trim `sigToken` in `signTicket`. Delete the `isDemoBuild` + `btoa` fallback in `TicketSignModal.vue` so `verified.sig_token` flows into `ticketsApi.signTicket` in all modes, merge `signedTicket` in `TicketsView.vue` (`handleTicketSigned`) across both modes, and register `http.post("*/api/v1/tickets/:ticketId/sign")` in `etmfAndTicketsHandlers.js` backed by `store.signTicket` in `knowledgeAndTickets.js`.
- **Pros:**
  - Aligns `verifyTicketSignature` with all 13 sibling `requestStepUpSignature` callers and eliminates client-side HTTP `401` failures during 21 CFR Part 11 ticket closure signing.
  - Exercises the identical step-up and `X-Sig-Token` path in live and demo builds, eliminating fabricated `btoa` tokens and catching contract drift in Vitest and Playwright CI suites.
  - Preserves `TicketResponseDto.signature_token` JTI display, modal layout, and focus retention inside `TicketDetailDrawer.vue`.
- **Cons:**
  - Requires demo MSW state in `knowledgeAndTickets.js` to accept signable in-memory demo tickets alongside seeded store records.

### Option 2: Accept Both `sig_token` and `signature_token` Aliases in `TicketSignModal.vue` and Retain the Demo `btoa` Bypass

- **Overview:** Read `verified.sig_token ?? verified.signature_token` in `TicketSignModal.vue` while leaving `{ requireSigToken: false }` in `ticketsApi.ts` and keeping the `isDemoBuild()` bypass.
- **Pros:**
  - Smaller diff in `apps/web/src/mocks/`.
- **Cons:**
  - Leaves `verifyTicketSignature` exempted from shared `requestStepUpSignature` validation, masks gateway schema drift, and keeps demo signing unverified against `X-Sig-Token` and `X-Change-Reason` transport headers.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Enforcing trimmed `sig_token` validation in `packages/ui/signing.js`, typing `verifyTicketSignature` as `StepUpSignatureResponse`, routing both live and demo `TicketSignModal` flows through `ticketsApi.signTicket`, and backing demo mode with a stateful MSW `POST /api/v1/tickets/:ticketId/sign` handler satisfies `PRD-SYS-001` and `PRD-SEC-001` with zero backend contract changes.

## 5. Consequences & Trade-offs

- **Positive Impact:** Live and demo `/tickets` Part 11 closure signing validates `sig_token` fail-closed before calling `POST /api/v1/tickets/{ticket_id}/sign`, persists signature metadata (`signature_token`, `signature_user`, `signature_meaning`, `signature_timestamp`) consistently, and rejects missing headers (`401`/`400`) and duplicate signatures (`409`) in MSW.
- **Negative Impact / Technical Debt:** In-memory demo transitions in `TicketsView.vue` remain client-managed until all ticket workflow transitions use MSW mutations, requiring `handleTicketSigned` to preserve in-memory `RESOLVED`/`CLOSED` status when merging `signedTicket`.
- **Mitigation Strategy:** Covered by `packages/ui/tests/session_logout_signing.test.js`, `apps/web/tests/views/TicketsView.spec.js`, `apps/web/tests/demo_isolation_stateful_msw.spec.js`, `apps/web/tests/unbacked_actions.test.js`, and `apps/web/tests/e2e/web-accessibility.spec.ts`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/web`, `docs/adr/frontend/`.
- **Verification Plan:** Verified via `pnpm --filter ui build`, `pnpm --filter ui test`, `pnpm --filter web exec vitest run`, `pnpm --filter web exec playwright test tests/e2e/web-accessibility.spec.ts --project=accessibility`, `pnpm -r typecheck`, and `pnpm cadence check --pre-commit`.
