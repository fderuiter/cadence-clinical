# ADR-PLATFORM-20261227-lease-etmf-completeness-outbox-messages: Find Pending eTMF Completeness Messages Under Row-Level Security and Lease Them to One Worker

- **ID:** ADR-PLATFORM-20261227-lease-etmf-completeness-outbox-messages
- **Date:** 2026-12-27
- **Last-Revised:** 2026-12-27
- **Status:** Accepted
- **Category:** platform
- **Scope:** Atlas
- **GxP-Impact:** Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2668, ADR-2548
- **Enforced-By:** tests/Cadence.IntegrationTests/Etmf/EtmfCompletenessOutboxPostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-EVT-001, PRD-CRF-013

---

## 1. Context & Problem Statement

When a reviewer approves or signs off an eTMF document, `apps/etmf` stores a completeness message in `etmf.transactional_outbox` in the same transaction and then tells Atlas, whose `SiteComplianceCache` gates site activation. `EtmfCompletenessOutboxDispatcher` exists to deliver whatever that first call could not. On PostgreSQL it never delivered anything (CAD-3291):

1. **The dispatcher saw no rows.** `transactional_outbox` has `FORCE ROW LEVEL SECURITY`, and the dispatcher queried it with no tenant bound. As `cadence_app` (`NOSUPERUSER NOBYPASSRLS`) that query returns nothing and reports no error.
2. **Nothing reserved a message.** Two workers, or a worker and a request, read the same message and both called Atlas. Whichever saved second failed with a concurrency error, and in a request that turned an approval that had already committed into `409 Conflict`.
3. **An outage used up every attempt.** Five attempts at a five-second interval end after about 20 seconds. `409` from Atlas was treated as permanent, although Atlas returns it for a lost concurrent update.

## 2. Decision Drivers & Constraints

- **Tenant isolation (ADR-2548):** the service role must not gain a way to read another tenant's messages.
- **Idle cost (ADR-2668):** workers look only at tenants with pending work.
- **No transaction across the network:** a call to Atlas can take up to a minute.
- **The activation gate must end on the newest result:** each delivery evaluates completeness when it runs, so two deliveries for one study can arrive in the wrong order.
- **Other services share `TransactionalOutboxMessage`:** a new property on it would change thirteen more schemas.

## 3. Options Considered

### Option 1: Lease columns plus a pending-tenant directory function (Selected)

- **Overview:** `etmf.pending_completeness_tenant_ids()` returns the tenants with deliverable messages, using the existing `StandaloneTenantIsolationSql.EnablePendingWorkDirectoryFunctionSql` helper. The dispatcher binds each tenant in turn. A worker claims one message in a short transaction by setting `LeaseExpiresAt`, calls Atlas with no transaction open, and records the outcome only if the row version is still the one it claimed.
- **Pros:**
  - Follows the directory function that `EtmfExportWorker` already uses.
  - A dead worker's message returns to the queue when its lease ends.
  - The existing `_version` column fences a worker that outlives its lease, so no owner column is needed.
- **Cons:**
  - Two nullable columns, one partial index and one function need a migration.

### Option 2: `FOR UPDATE SKIP LOCKED` held during delivery

- **Overview:** What `KernelOutboxRelay` does for in-process publishing.
- **Pros:**
  - Needs no lease columns.
- **Cons:**
  - Holds a transaction and a pooled connection open for every Atlas call.
  - Still needs a migration to find tenants, or a query for every active tenant on every pass.

### Option 3: Give the dispatcher a role that bypasses row-level security

- **Pros:**
  - Smallest change to the dispatcher.
- **Cons:**
  - Breaks ADR-2548. Completeness is computed from documents, so one tenant's documents could count for another's.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** It is the only option that keeps isolation, recovers from a crash and holds no transaction during a network call.

The rules are:

- A lease lasts 2 minutes. A delivery is cancelled after 1 minute, so only a dead worker's lease expires.
- A worker claims nothing for a study that has another delivery in flight. Claims of one tenant take turns on a transaction-scoped advisory lock, so two workers cannot both find the study free.
- An attempt counts when the message is claimed. A message that kills its worker still runs out of attempts.
- A message gets 12 attempts. The wait starts at 5 seconds and doubles up to 15 minutes, which spans a little over an hour. `409`, `408`, `429` and `5xx` are retried. Other `4xx` answers are dead-lettered at once.
- A pass stops at its first retryable failure, so an outage costs one attempt per pass.
- `LeaseExpiresAt` and `NextAttemptAt` are shadow properties of `EtmfDbContext`. Other services' schemas do not change.

## 5. Consequences & Trade-offs

- **Positive Impact:** Messages queued during an Atlas outage or a crash are delivered afterwards, for every tenant, by one worker at a time.
- **Negative Impact / Technical Debt:**
  - Delivery is still at least once. A worker that dies after Atlas answered and before it saved causes one repeat, which Atlas records as another update of the same cache row.
  - The attempt limit is in `MaxDeliveryAttempts` and in the directory function, so changing it needs a migration.
  - Messages that ran out of the old five attempts become deliverable again after this deploys. Each delivery evaluates current documents, so a late one is still correct.
- **Mitigation Strategy:** `PendingTenantDirectory_ListsOnlyTenantsWithLiveRows_AndOpensNoRowsToTheAppRole` fails if the two attempt limits differ.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/etmf` (`EtmfCompletenessOutboxDispatcher`, `HttpEtmfCompletenessWebhookPublisher`, `EtmfDbContext`, migration `LeaseCompletenessOutbox`), `docs/schema/etmf.md`.
- **Verification Plan:** `EtmfCompletenessOutboxPostgresTests` runs the eTMF host on PostgreSQL as `cadence_app` and covers tenant isolation, competing workers, an expired lease, a stalled worker, a crash and a 30-minute outage.
