# ADR-FRONTEND-20261209-atomic-workspace-scope-activation-and-state-safety: Atomic Workspace Scope Activation, Branch-Wide Dirty Guards, and Uncertain Write Reconciliation

- **ID:** ADR-FRONTEND-20261209-atomic-workspace-scope-activation-and-state-safety
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2651, ADR-2671, ADR-FRONTEND-20261201-vue-frontend-constitution
- **Enforced-By:** apps/web/tests/stores/workspaceScopeAtomic.spec.ts, apps/web/tests/unsaved_navigation_guard_branch.spec.ts, apps/web/tests/ecrf_uncertain_write_reconcile.spec.ts, packages/ui/tests/clinical-workflows.test.ts, packages/ui/tests/clinical-primitives.test.ts
- **Authors:** @cadence-frontend
- **Deciders:** @cadence-frontend

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, Cadence Workspace coordinates clinical context across multiple Pinia UI scope stores (`clinicalScope`, `clinical`, `studyCanvas`, `etmf`) and the canonical URL query/params (ADR-2651). Prior to this decision, three foundational state-safety gaps (`WORK-FEAT-707`, `WORK-FEAT-709`, `WORK-FEAT-715`) and two architectural ambiguities (`WORK-ADR-701`, `WORK-AMB-701`) remained open:

1. **Non-atomic scope activation & stale responses (`WORK-FEAT-707` / `WORK-ADR-701` / `WORK-AMB-701`):** `syncWorkspaceScope` mutated Pinia stores immediately before firing `void router.replace(...)`. If a navigation guard cancelled the transition or `router.replace` failed, Pinia stores diverged from the URL. Rapid consecutive scope switches also had no shared monotonic `scopeEpoch` or `AbortController` to discard late responses from superseded scopes.
2. **Fragmented dirty-work departure guards (`WORK-FEAT-709`):** Standalone views and slide-over drawers implemented ad-hoc guards or lacked dirty tracking, and concurrent triggers (route navigation, scope switch, drawer close) could race without a branch-wide registry or single in-flight confirmation lock.
3. **Unreconciled uncertain eCRF writes (`WORK-FEAT-715`):** Network drops (`ApiError.status === null`) during eCRF `saveValues` collapsed into generic `"failed"` messaging without distinguishing unconfirmed network writes, preserving the idempotency key for safe manual retry, or offering read-only authoritative reconciliation on reconnect.

## 2. Decision Drivers & Constraints

- **GxP Data Integrity (21 CFR Part 11):** Never confirm an unacknowledged write on reconnect alone, never auto-replay a clinical mutation without explicit user intent, and never render stale scope data into an active participant/study view.
- **No Clinical Records in Pinia:** Pinia stores continue to hold only UI scope identifiers and navigation state — never server payloads or clinical records.
- **Accessible Confirmation & Feedback:** All departure prompts use `ConfirmationDialogHost` (`role="alertdialog"`, never `window.confirm`), and uncertain write feedback uses semantic Cadence warning tokens with explicit IANA timezone display.
- **Automatic Stand-Down:** Unsaved-work guards must stand down automatically during involuntary session expiry, RBAC `/forbidden` redirects, and confirmed sign-out transitions.

## 3. Options Considered

### Option 1: Blocking Prerequisite Fetch Before Scope Transition

- **Overview:** Wait for all destination study/site/form API prerequisites to resolve before mutating URL or Pinia scope.
- **Pros:**
  - ✅ Destination screen already has data when mounted.
- **Cons:**
  - ❌ Delays user navigation feedback on slow links and risks deadlocking when a destination endpoint is degraded.
  - ❌ Does not eliminate late-response races if the user switches scope again before the previous request settles.

### Option 2: Optimistic Snapshot-and-Rollback Atomic Activation with Monotonic `scopeEpoch` & `AbortController` (Selected)

- **Overview:** Provide `activateWorkspaceScope()` in `apps/web/src/stores/workspaceScope.ts` that snapshots all synchronized scope stores (`clinicalScope`, `clinical`, `studyCanvas`, `etmf`, bridged study scope, explicit flags), advances a monotonic `scopeEpoch` and aborts the previous scope's `AbortController`, awaits `router.replace(...)`, and atomically restores the pre-switch snapshot if navigation is cancelled (`NavigationFailureType.aborted | cancelled`) or rejects. Pair this with a hierarchical `provide`/`inject` dirty-branch registry + single in-flight `confirmDepartureOnce` lock in `useUnsavedNavigationGuard.ts`, and a dedicated `uncertain` eCRF save state with read-only `reconcilePendingSave()` and idempotent `retryPendingSave()` in `useEcrfForm.ts` and `ClinicalSaveIndicator.vue`.
- **Pros:**
  - ✅ Immediate, non-blocking transition with deterministic atomic rollback on guard cancellation or router failure.
  - ✅ Every rapid context switch immediately invalidates superseded reads via `scopeEpoch` and `AbortSignal`, preventing stale data from overwriting the active scope.
  - ✅ Coalesces concurrent dirty-branch departure triggers into at most one accessible `ConfirmationDialogHost` prompt.
  - ✅ Preserves local eCRF drafts and idempotency keys across network drops while requiring authoritative read-only verification or explicit user retry.
- **Cons:**
  - ❌ Async callers that need to gate follow-up fetches (such as `StudySubjectsBar.vue`) must `await activateWorkspaceScope(...)` instead of calling fire-and-forget `syncWorkspaceScope(...)`.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 resolves `WORK-ADR-701` and `WORK-AMB-701` cleanly by combining immediate responsive transitions with atomic store/URL rollback and monotonic epoch cancellation, while keeping Pinia free of clinical record payloads and closing `WORK-FEAT-707`, `WORK-FEAT-709`, and `WORK-FEAT-715` with executable Vitest verification.

## 5. Consequences & Trade-offs

- **Positive Impact:**
  - Eliminates split-brain divergence between Pinia scope stores and the URL when dirty guards cancel a scope switch.
  - Eliminates stale-response overwrites during rapid study/site/subject switching.
  - Provides uniform branch-wide dirty protection across standalone views (`EcrfView`, `DocumentManagerView`, `TicketsView`, `KnowledgeView`) and slide-over drawers (`EhrReconciliationDrawer`, `BulkIpKitReconciliationDrawer`, `UsdmConceptStagingDrawer`).
  - Clearly distinguishes unconfirmed network-drop saves (`uncertain`) from confirmed saves and hard failures, with read-only reconnect verification and idempotent manual retry.
- **Negative Impact / Technical Debt:**
  - Legacy callers of synchronous `syncWorkspaceScope` still delegate to `activateWorkspaceScope` in the background; new scope-switching entry points should `await activateWorkspaceScope(...)` directly.
- **Mitigation Strategy:**
  - Enforced via unit and integration tests in `workspaceScopeAtomic.spec.ts`, `unsaved_navigation_guard_branch.spec.ts`, and `ecrf_uncertain_write_reconcile.spec.ts`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui` (`ecrf-editing.ts`, `ClinicalSaveIndicator.vue`), `apps/web` (`workspaceScope.ts`, `useUnsavedNavigationGuard.ts`, `useEcrfForm.ts`, `EcrfItemTable.vue`, `AppShell.vue`, `StudySubjectsBar.vue`, standalone views and slide-over drawers).
- **Verification Plan:**
  - `pnpm --filter ui exec vitest run tests/clinical-primitives.test.ts tests/clinical-workflows.test.ts`
  - `pnpm --filter web exec vitest run tests/stores/workspaceScopeAtomic.spec.ts tests/unsaved_navigation_guard_branch.spec.ts tests/ecrf_uncertain_write_reconcile.spec.ts tests/stores/workspaceScopeSync.spec.ts tests/ecrf_drafts_navigation.spec.js`
  - `pnpm -r typecheck && pnpm frontend:policy && pnpm frontend:dependencies && pnpm frontend:test-rules && pnpm frontend:bundle`
