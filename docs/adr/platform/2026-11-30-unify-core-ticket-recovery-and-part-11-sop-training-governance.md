# ADR-PLATFORM-20261130-unify-core-ticket-recovery-and-part-11-sop-training-governance: Unify Core Ticket Recovery and Part 11 SOP Training Governance

- **Status:** Accepted
- **Date:** 2026-11-30
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-TCK-001, PRD-TCK-002, PRD-KNB-001, PRD-KNB-002, SRS-SYS-005

---

## 1. Context & Problem Statement

Live clinical workspaces exhibited three operational and regulatory governance gaps across `apps/tickets`, `apps/knowledge`, `packages/topology`, and `apps/web`:

1. **Ticket closure signature token mismatch and core profile gap (PRD-TCK-001, PRD-TCK-002, SRS-SYS-005):** The gateway step-up verification endpoint (`/api/v1/auth/signature-verification`) issues a single-use JWT under the JSON property `sig_token`, whereas `ticketsApi.verifyTicketSignature` previously disabled strict `sig_token` enforcement and read an undefined `signature_token` field, causing live resolved-ticket sign-offs (`POST /api/v1/tickets/{ticket_id}/sign`) to fail with HTTP `401`. In addition, `ServiceTopology` marked `tickets` as `Core: false` while `knowledge` ran in `Core: true`, resulting in `502` errors when escalating support issues from the contextual help drawer in `core` topologies, and `RequireCallerStudyAndSiteScope` blocked newly onboarded founders with empty `AssignedStudies` from filing `ACCESS_CONTROL` or `SYSTEM_SUPPORT` recovery tickets.
2. **Incomplete live ticket triage and verified audit export (PRD-TCK-001, PRD-TCK-002):** `PATCH /api/v1/tickets/{ticket_id}` only updated titles, `Ticket` lacked a persisted `updated_at` column, SLA amber warnings were not dynamically evaluated against elapsed acknowledge/resolve windows, and audit exports were stubbed on the client.
3. **Read-only SOP service and disconnected study training assignment (PRD-KNB-001, PRD-KNB-002, SRS-SYS-005):** `apps/knowledge` exposed read-only contextual help and catalog endpoints without server-backed category creation, SOP draft authoring, immutable revision snapshots on edits/transitions, four-eyes 21 CFR Part 11 approval and publication signatures, study/site SOP scoping, or automatic `PENDING` training assignment for delegated staff on linked study curricula.

## 2. Decision Drivers & Constraints

- **Driver 1:** Enforce 21 CFR Part 11 single-use `X-Sig-Token` step-up verification and four-eyes separation across ticket closure, SOP approval, and SOP publication (SRS-SYS-005).
- **Driver 2:** Guarantee unobstructed support escalation in `core` topology profiles for unscoped onboarding founders while preserving reporter-only isolation and participant PII rejection (PRD-TCK-001, PRD-TCK-002).
- **Driver 3:** Preserve the PostgreSQL insert-only temporal revision trigger on `knowledge_article_versions` by inserting a new immutable snapshot row on every draft update and status transition, requiring RFC 8187 `X-Change-Reason` headers of at least 10 characters and Merkle-chained `AuditLogEntry` records (PRD-KNB-001, PRD-KNB-002).

## 3. Options Considered

### Option 1: Unified Core Topology, Scoped Recovery Gate, and End-to-End Part 11 SOP-Training Governance (Selected)

- **Overview:** Promote `tickets` to the `core` topology profile alongside `knowledge`; switch `/api/v1/tickets` to `.RequireTenantScope()` with reporter-isolated unscoped support categories (`ACCESS_CONTROL`, `SYSTEM_SUPPORT`, `TECHNICAL_SYSTEM`); add `updated_at`, full `PATCH` triage, dynamic SLA amber/breach computation, and `GET /api/v1/tickets/export` (`csv`/`json`); implement full SOP authoring, four-eyes `X-Sig-Token` approval/publication, optional `study_code`/`site_code`/`curriculum_id` persistence, and automatic `PENDING` `TrainingAssignment` creation in `apps/knowledge`; and align `apps/web` to eliminate unbacked live controls and unused participant SOP filters.
- **Pros:**
  - Satisfies PRD-TCK-001, PRD-TCK-002, PRD-KNB-001, PRD-KNB-002, and SRS-SYS-005 with verified server persistence and Merkle-chained audit trails.
  - Preserves strict tenant, study, site, and reporter isolation without weakening clinical scope boundaries on clinical ticket categories.
  - Maintains insert-only immutability on `knowledge_article_versions` and connects published SOP revisions directly to study delegation training assignments.
- **Cons:**
  - Increases the default `core` profile service footprint by one lightweight Minimal API microservice (`tickets` on port `8009`).

### Option 2: Client-Only Workarounds and Deferred SOP Governance

- **Overview:** Fix only the `sig_token` field mapping in `apps/web` while leaving `tickets` outside `core` startup and keeping SOP authoring disabled outside demo mode.
- **Pros:**
  - Minimal schema and endpoint surface changes.
- **Cons:**
  - Leaves `502` contextual help escalations in `core` profiles, `403` onboarding recovery dead-ends for unscoped founders, and unbacked SOP governance workflows unresolved.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 resolves live ticket closure `401` errors, `core` profile `502` support escalations, unscoped founder `403` blockers, and controlled SOP authoring/re-training governance within existing microservice boundaries and cryptographic signature contracts.

## 5. Consequences & Trade-offs

- **Positive Impact:** Every visible control in live `/tickets` and `/knowledge` workspaces is backed by a verified `.NET` endpoint, 10-character minimum `X-Change-Reason` audit justification, single-use Part 11 `X-Sig-Token` verification where required, and deterministic delegation-log training assignment.
- **Negative Impact / Technical Debt:** Binary ticket file attachments, batch ticket transitions, and cross-service Kernel `Qualification` synchronization remain explicitly deferred to dedicated future capabilities and hidden in live builds.
- **Mitigation Strategy:** Automated xUnit endpoint tests, PostgreSQL migration/trigger integration tests, architecture RBAC baseline checks, OpenAPI contract synchronization, and Vitest live-mode suites enforce end-to-end parity.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/topology`, `packages/security`, `apps/apphost`, `apps/tickets`, `apps/knowledge`, `apps/web`, `docs/openapi`, `docs/schema`, and `docs/api`.
- **Verification Plan:** Verified via `Cadence.ArchitectureTests`, `Cadence.UnitTests` (`TicketEndpointsTests`, `KnowledgeAuthoringAndTrainingTests`), `Cadence.IntegrationTests` (`TicketPersistenceAndAuditPostgresTests`), `cadence check adrs`, and `apps/web` Vitest suites.
