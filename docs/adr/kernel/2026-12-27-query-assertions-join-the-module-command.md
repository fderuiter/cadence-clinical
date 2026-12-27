# ADR-KERNEL-20261227-query-assertions-join-the-module-command: Query Assertions Join the Module Command That States Them

- **ID:** ADR-KERNEL-20261227-query-assertions-join-the-module-command
- **Date:** 2026-12-27
- **Last-Revised:** 2026-12-27
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core, Folio
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2622, ADR-KERNEL-20261128-synchronous-query-projection-milestone-lock-readiness-and-asymmetric-database-lock-certificates
- **Related-ADRs:** ADR-2600, ADR-2621, ADR-2625, ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary
- **Enforced-By:** products/folio/tests/Cadence.Products.Folio.IntegrationTests/Ecrf/FormQueryKernelAtomicityPostgresTests.cs, tests/Cadence.UnitTests/Kernel/Evidence/ModuleQueryAssertionTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-QRY-001 (query state transitions), PRD-SYS-001 (audit fields and audit entries)
- **Specification amendments:** §5.1 (K-TX-1)

---

## 1. Context & Problem Statement

A data query has two records. Folio's `FormQuery` holds the workflow and the conversation. The kernel's `Queried` and `QueryAnswered` assertions are what database lock counts.

ADR-KERNEL-20261128 decided that each query step states its assertion within the query command's unit of work, and ADR-PLATFORM-20261204 describes the two as one transaction. The code did something else. `FormQueryKernelProjector` opened a second dependency injection scope and sent `RaiseQuery`, `AnswerQuery` or `RetractAssertion` as a command of its own, on a second connection, and that command committed before the query did. When the query's own save then failed:

- **Raise:** the kernel kept an open query that no form shows and nobody can close. It blocks database lock for good.
- **Close or cancel:** the kernel recorded the query as settled while the form still showed it open, so lock readiness no longer counted it. Every later attempt to close it was refused with `K.Assertion.AlreadyRetracted`.
- **Retry:** each attempt chose a new assertion id, so a retry stated the step again.

Two requests with one idempotency key, such as a double click, left the same orphan without any failure. A lock request that queued between the two connections stopped all three from finishing.

## 2. Decision Drivers & Constraints

- **K-TX-2:** an assertion, its audit entry and its event exist only if the change they describe does.
- **K-TX-1:** a command changes one aggregate. A `FormQuery` and an `Assertion` are two.
- **K-XS-2:** a product never sees the kernel's entities or persistence.
- **Zero-lag readiness (ADR-KERNEL-20261128):** lock readiness must see a raised query as soon as the request returns.

## 3. Options Considered

### Option 1: State the assertion only from the outbox

- **Overview:** Drop the synchronous projection. `MirrorFormQueryToKernel` already states each step from the committed `FormQueryChanged` event.
- **Pros:**
  - ✅ Needs no exception to K-TX-1.
- **Cons:**
  - ❌ Reopens the window that ADR-KERNEL-20261128 closed: a study can be locked between raising a query and the relay's delivery.

### Option 2: Undo the assertion when the query's save fails

- **Overview:** Keep the second transaction and send a compensating retraction.
- **Cons:**
  - ❌ The compensation can fail too, and a crash skips it.
  - ❌ The audit trail keeps two entries for a step that never happened.

### Option 3: Stage the assertion in the query command's own transaction (Selected)

- **Overview:** `Cadence.Kernel.Modules` gets one narrow port, `IQueryAssertionWriter`. A module command hands it a `RaiseQuery`, `AnswerQuery` or `RetractAssertion`, and the kernel's own handler for that command decides it against the running command's unit of work. A registered K-TX-1 rule, `ModuleQueryAssertionMultiAggregateRule`, permits exactly one module aggregate and one added query assertion.
- **Pros:**
  - ✅ PostgreSQL commits or rolls back both records together.
  - ✅ The kernel's checks on the assertion stay in one place.
  - ✅ One connection per command, so the two halves cannot wait for each other.
- **Cons:**
  - ❌ K-TX-1 gets another named exception.

## 4. Decision Outcome

- **Chosen Option:** Option 3
- **Justification:** It is the only option that keeps both records in step and keeps readiness immediate.

K-TX-1 now also permits a module command that changes one module aggregate to add the one kernel query assertion that states the change. It permits nothing else: no second assertion, no verification, review or lock, and no change to another kernel aggregate.

`svc:execution-queries` must still hold the capability of the kernel step. `AssertedBy` still names the person behind it.

Every query step now takes the exclusive advisory lock of the observation it is about, in place of the query's own. A command holds one exclusive lock (K-TX-4), and `VerifyObservation` and `RaiseQuery` already use this one. Steps on one query share an observation, so they still run one after another.

## 5. Consequences & Trade-offs

- **Positive Impact:** A query and its kernel record cannot disagree because of a failed save, a retry or a double click.
- **Audit trail:** The step has one provenance activity with two audit entries, the form query's and the assertion's, both under the actor of the query command: the person who took the step, or the service account of an automated one such as `svc:execution-edit-checks`. The assertion's entry used to name `svc:execution-queries`, which now only authorizes the kernel step. Both records carry the command's reason for change, which the pipeline requires. Each event keeps its own `subject`: `execution.FormQueryChanged` names the form query, and `AssertionMade` or `AssertionRetracted` names the assertion, so notification subscriptions on assertions still match.
- **Negative Impact / Technical Debt:** Steps on different queries about one value now wait for each other for the length of a command.
- **Mitigation Strategy:** `MirrorFormQueryToKernel` stays. It finds the assertion already stated and writes nothing, and it still delivers events that were queued before this change.
- **Existing data:** Records that already disagree are not repaired here.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel` (`Cadence.Kernel.Modules`, `Cadence.Kernel.Application`, `Cadence.Kernel.Persistence`), `products/folio/Cadence.Products.Folio.Ecrf`. No schema change, migration, route or contract change.
- **Verification Plan:** `FormQueryKernelAtomicityPostgresTests` makes PostgreSQL refuse the save at three points for each of the nine steps, retries with the same key, replays it, and covers concurrent requests and a competing lock request. `ModuleQueryAssertionTests` covers what the K-TX-1 rule and the port refuse.
