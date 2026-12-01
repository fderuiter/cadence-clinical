# ADR-KERNEL-20261130-index-outbox-history-and-batch-parent-scope-walks-for-activity-projection: Index Outbox History and Batch Parent Scope Walks for Activity Projection

- **ID:** ADR-KERNEL-20261130-index-outbox-history-and-batch-parent-scope-walks-for-activity-projection
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core, Workspace
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2485
- **Related-ADRs:** ADR-2485
- **Enforced-By:** tests/Cadence.IntegrationTests/Kernel/KernelActivityPostgresTests.cs

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`KernelActivityProjector` (`ADR-2485`, `PRD-SYS-001`, `PRD-CRF-013`, `K-EVT-3`) projects committed `kernel.outbox_messages` envelopes into `kernel.activity_entries` every five seconds (`KernelBackgroundOptions.ActivityInterval`), stamping each entry with the unversioned `NodeRef` scope chain derived from its subject's zoom path (`ADR-2481`) so `GET /api/v1/kernel/activity` can filter by scope and enforce `K-AUTH-4` blinding and visibility masks on read. Four scaling and operational bottlenecks degraded projection latency and database CPU as clinical study volume grew:

1. **Unindexed historical outbox scans:** Existing composite indexes on `kernel.outbox_messages` (`IX_outbox_messages_tenant_id_enqueued_at` and `IX_outbox_messages_tenant_id_stream_key_enqueued_at`) were filtered with `WHERE dispatched_at IS NULL` for `KernelOutboxRelay`. Because `KernelActivityProjector` reads committed outbox rows regardless of relay dispatch status (`enqueued_at >= @since`), PostgreSQL could not use the partial relay indexes and fell back to sequential scans over retained dispatched `outbox_messages` rows on every 5-second tenant sweep (1.19 s across 20 idle tenants at 200,000 dispatched rows).
2. **Per-query connection churn, stalled multi-batch cursors, and look-back horizon loss:** `ProjectAsync` opened a fresh `KernelDbContext` for the high-water query, another per batch, and another per scope lookup, issuing two `pg_catalog.set_config('cadence.tenant_id', ...)` round-trips per context (`ADR-2250`). Consecutive batches within a pass recomputed `highWater - ActivityLookBack` from row timestamps without advancing a `(EnqueuedAt, Id)` keyset cursor, and full-history recovery (`ADR-2485`) lacked an explicit `RebuildAsync` entry point scanning from `DateTimeOffset.MinValue` when events fell older than the 5-minute look-back window or `kernel.activity_entries` was recreated.
3. **Per-event `GetZoomPathAsync` N+1 hydration and `AutoInclude` cartesian reads:** Resolving scopes one event at a time via `IKernelNavigator.GetZoomPathAsync` opened ~11 queries per observation, triggered `AutoInclude` loads of `Observation.Revisions` and `CollectionInstance.Members`, and read `ProtocolVersions.Content`, `Concepts`, and `ConceptRevisions` solely to format `NodeSummary` titles and labels that `KernelActivityProjector` immediately discarded (`9.41 s`, `2,205` EF queries, and `6,615` wire statements for a single 200-observation batch).
4. **Unlocked multi-replica background polling:** Unlike `KernelOutboxRelay`, `KernelAuditChainSealer`, and `KernelLineageOrphanCheck` (`ADR-2601`), `KernelActivityProjectionService` ran its 5-second timer loop without acquiring `IKernelLeaderLock`, causing multiple `kernel-api` replicas to execute duplicate outbox scans and contend on `IX_activity_entries_tenant_id_event_id` unique violations (`ProjectIndividuallyAsync` fallback).

## 2. Decision Drivers & Constraints

- **Index-backed outbox range scans (`PRD-SYS-001`):** Idle and active projection passes must seek `(tenant_id, enqueued_at, id)` directly via a B-tree index without sequential scans on `kernel.outbox_messages`, while leaving `KernelCommandTransaction`, `EventEnvelope`, and partial `dispatched_at IS NULL` relay indexes untouched.
- **Tenant isolation & single-connection leasing (`ADR-2250`, `PRD-CRF-013`):** `ENABLE` + `FORCE ROW LEVEL SECURITY` and `KernelTenantConnectionInterceptor` reset semantics (`cadence.tenant_id` set on open, cleared on close) must remain intact while leasing a single connection across an entire tenant pass.
- **Exact scope parity & `K-AUTH-4` blinding (`K-EVT-3`, `ADR-2481`, `ADR-2485`):** Batched parent walks and full-history `RebuildAsync` must produce byte-for-byte identical `Scope` arrays, event ordering, and `ActivityStream.ReadAsync` masking across all 38 `NodeKinds` without mutating insert-only `kernel.activity_entries` (`KA001`).
- **Write-boundary ratchet:** `SaveChangesAsync` call sites must remain confined to `KernelActivityProjector.ProjectBatchAsync` and `KernelActivityProjector.ProjectIndividuallyAsync` (`DirectStateWriteRules`).
- **Single-leader background execution (`ADR-2601`, `K-XS-2`):** Only one `kernel-api` replica may run the periodic `activity-projection` pass at a time, automatically failing over if the leader's PostgreSQL session closes.

## 3. Options Considered

### Option 1: Composite Outbox History Index, Leased-Connection Cursor Projection, Batched Parent-Only BFS Scope Walks, and Leader-Locked Polling (Selected)

- **Overview:**
  1. Add non-partial composite index `IX_outbox_messages_tenant_id_enqueued_at_id` on `kernel.outbox_messages (tenant_id, enqueued_at, id)` in `OutboxMessageConfiguration` marked `.IsCreatedConcurrently()`, with non-transactional `DROP INDEX CONCURRENTLY IF EXISTS` cleanup before `CREATE INDEX CONCURRENTLY` in the migration so clinical command appends (`INSERT INTO kernel.outbox_messages`) remain unblocked and interrupted index builds recover cleanly on retry.
  2. Lease one `KernelDbContext` connection per tenant pass in `KernelActivityProjector` (`OpenConnectionAsync` / `CloseConnectionAsync` in `finally`), share it across read-only scope graph queries via an internal `AsyncLocal<KernelDbContext?>` lease on `KernelTenantDbContextFactory`, reuse that same leased context inside `ProjectIndividuallyAsync` after batch rollback and `ChangeTracker.Clear()` so duplicate-event recovery stays strictly within the pass's single connection slot, compute `since` once per pass, advance a monotonic `(EnqueuedAt, Id)` keyset cursor across batches, and expose `RebuildAsync(TenantId, CancellationToken)` and `RebuildAllAsync(CancellationToken)` starting from `DateTimeOffset.MinValue`.
  3. Add `ScopeParent(ZoomParent, FallbackParent)` and `IKernelScopeGraph.FindParentsManyAsync` (`KernelScopeGraph`) using `.AsNoTracking().IgnoreAutoIncludes()` scalar projections and `CollectionInstanceMember`'s `(TenantId, ObservationId)` unique index across all 38 `NodeKinds`, paired with `IKernelNavigator.ResolveScopesAsync` (`KernelNavigator`) performing deduplicated breadth-first frontier hops up to `TenantNode` (`MaxDepth = 16`).
  4. Acquire `IKernelLeaderLock` (`"activity-projection"`) in `KernelActivityProjectionService` around `ProjectAllAsync`.
- **Pros:**
  - Eliminates sequential scans on `kernel.outbox_messages` regardless of `dispatched_at` state.
  - Collapses connection opens per tenant pass to `1` (`2` `pg_catalog.set_config` wire statements) and reduces 200-observation scope resolution from `O(N * D)` hydrated queries (`2,205` queries) to `O(D)` narrow parent-ID projections (`<= 12` queries total) with zero `ProtocolVersions.Content`, `ObservationRevisions`, `Concepts`, or `CollectionInstance.Members` loads.
  - Enables deterministic, idempotent full-history catch-up (`RebuildAsync` / `RebuildAllAsync`) over retained outbox messages while respecting insert-only `kernel.activity_entries` triggers (`KA001`).
  - Prevents duplicate multi-replica projection passes and `23505` unique-constraint fallback churn via `KernelLeaderLock`.
- **Cons:**
  - Adds one additional B-tree index maintained on `INSERT` into `kernel.outbox_messages` (`UPDATE` of `dispatched_at` does not modify indexed key columns, allowing PostgreSQL HOT updates when page space permits).
  - `KernelScopeGraph` maintains both full `FindManyAsync` (for UI summaries/breadcrumbs) and lightweight `FindParentsManyAsync` (for scope-only callers).

### Option 2: Synchronous Activity Entry Writes Inside `KernelCommandTransaction`

- **Overview:** Materialize `kernel.activity_entries` synchronously inside every `KernelCommandTransaction` commit alongside `domain_events` and `outbox_messages`, eliminating asynchronous outbox projection.
- **Pros:**
  - Zero asynchronous projection lag and no outbox scan index needed for activity projection.
- **Cons:**
  - Violates `ADR-2485` decoupling by adding multi-hop scope-walk reads to every clinical write transaction, couples write latency to scope depth, and complicates rebuilding `kernel.activity_entries` if zoom hierarchy rules evolve (`ADR-2481`).

### Option 3: Keep `GetZoomPathAsync` Over `FindManyAsync` With Per-Pass In-Memory Caching Only

- **Overview:** Cache `ScopeNode` results in memory per pass while still calling `IKernelScopeGraph.FindManyAsync` for uncached nodes.
- **Pros:**
  - Deduplicates shared ancestors (`study`, `study_site`, `enrollment`) without adding `FindParentsManyAsync`.
- **Cons:**
  - Still executes `AutoInclude` joins (`Observation.Revisions`, `CollectionInstance.Members`) and reads `ProtocolVersions.Content` and `Concepts` for every distinct leaf observation and form in the batch, and leaves sequential outbox scans and unlocked multi-replica polling unresolved.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 preserves `ADR-2485`'s decoupled, rebuildable projection model and `ADR-2250`'s forced RLS guarantees while eliminating sequential outbox scans, `AutoInclude` payload bloat, per-query connection churn, multi-batch cursor re-scans, and multi-replica contention.

## 5. Consequences & Trade-offs

- **Positive Impact:** Idle 20-tenant sweeps over 200k dispatched outbox rows use `IX_outbox_messages_tenant_id_enqueued_at_id` in milliseconds; 200-observation batches project over a single leased connection in `O(D)` scalar queries without touching `protocol_versions`, `observation_revisions`, or `concepts`; `RebuildAsync` recovers historical events older than `ActivityLookBack`; and `KernelActivityProjectionService` coordinates cleanly across replicas under `"activity-projection"`.
- **Negative Impact / Technical Debt:** `FindParentsManyAsync` must stay synchronized with `FindManyAsync` whenever a new `NodeKind` is added to `NodeKinds.All`.
- **Mitigation Strategy:** Exhaustive integration test coverage across all 38 `NodeKinds` (`NodeKinds.All`) asserting parity between batched `ResolveScopesAsync` / `RebuildAsync` scopes and single-node `GetZoomPathAsync` paths, plus PostgreSQL `EXPLAIN (ANALYZE, BUFFERS)` and wire-level query count assertions.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel` (`Cadence.Kernel.Abstractions`, `Cadence.Kernel.Application`, `Cadence.Kernel.Persistence`), `apps/kernel-api`, `docs/schema/DATABASE_SCHEMA.md`, `docs/adr/kernel/`.
- **Verification Plan:** Verified via `Cadence.ArchitectureTests` (`DirectStateWriteRules` ratchet), `Cadence.UnitTests` (`KernelNavigatorTests`, `ActivityStreamTests`, `KernelApiHostTests`), `Cadence.IntegrationTests` on PostgreSQL 18 (`KernelActivityPostgresTests` covering 200k-row `EXPLAIN (ANALYZE, BUFFERS)` index usage, 200-observation single-connection wire telemetry, multi-batch `(EnqueuedAt, Id)` cursor advancement, 38-kind `RebuildAsync` + `K-AUTH-4` blinding parity, and `IKernelLeaderLock` contention), `pnpm cadence migrations verify all`, and `pnpm cadence check adrs`.
