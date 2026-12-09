# ADR-KERNEL-20261209-context-bound-fail-closed-protocol-conformance-gate: Context-Bound Fail-Closed Protocol Conformance Gate

- **ID:** ADR-KERNEL-20261209-context-bound-fail-closed-protocol-conformance-gate
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core, Blueprint
- **GxP-Impact:** Data Integrity, USDM/DDF
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2254, ADR-2462, ADR-2472
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/Protocol/ProtocolConformanceGateTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`CORE-FEAT-713` and `CORE-AMB-707` (supporting audited protocol governance under `PRD-SYS-001`) require mandatory conformance gating on every study protocol write (draft creation, recovery draft creation, draft revision, USDM/ODM import, review submission, and protocol approval). Previously, validation diagnostics did not define a uniform blocking taxonomy, context-binding freshness rule, or fail-closed indeterminate retry contract when mandatory validation timed out, became unavailable, or returned an unusable report.

## 2. Decision Drivers & Constraints

- **Determinism & Context Binding:** A conformance verdict is valid only for the exact `(CandidateDigest, ModelRelease, RuleRelease, VocabularyRelease, ImplementationGuideProfile)` tuple. Changing any context component MUST invalidate cached or supplied verdict reuse.
- **Fail-Closed Safety:** Mandatory validator timeouts, service unavailability, or malformed/unusable reports MUST NEVER permit a durable protocol write or revision commit (`PRD-SYS-001`).
- **Clock Governance:** Verdict timestamps and freshness windows MUST be evaluated exclusively through `Cadence.Kernel.Time.IClock`.

## 3. Options Considered

### Option 1: Best-effort client-supplied validation verdicts with fail-open fallback

- **Pros:** Low latency when validation services are degraded.
- **Cons:** Allows stale verdicts from an older ruleset or terminology release to be replayed and permits non-conforming protocol versions during outages, violating `CORE-FEAT-713` and `PRD-SYS-001`.

### Option 2: Kernel-wide context-bound fail-closed `IProtocolConformanceGate` (Selected)

- **Pros:** Enforces identical context-bound verdict validation across every protocol write command handler with explicit `422` / `409` / `503` outcomes and zero durable commits on failure.
- **Cons:** Protocol writes cannot succeed while a mandatory conformance evaluator is unreachable; callers must retry once evaluator health is restored.

## 4. Decision Outcome

Introduce a kernel-wide `IProtocolConformanceGate` enforced across all protocol write command handlers (`CreateProtocolDraft`, `ReviseProtocolDraft`, `ImportProtocolDraft`, `SubmitProtocolVersionForReview`, `ApproveProtocolVersion`):

1. **Blocking Taxonomy (`ConformanceVerdictStatus`):**
   - `Acceptable`: Zero blocking (`Error`/`Fatal`) findings for the exact candidate digest and active `ConformanceContext`; write is permitted.
   - `Rejected` (`K.Protocol.ConformanceRejected`, HTTP `422`): One or more blocking findings; write is refused with structured findings and zero durable changes.
   - `ContextMismatch` (`K.Protocol.ConformanceContextMismatch`, HTTP `409`): Supplied or cached verdict does not match the exact candidate digest or active `(ModelRelease, RuleRelease, VocabularyRelease, ImplementationGuideProfile)` context; reuse is refused.
   - `IndeterminateUnavailable` / `IndeterminateTimeout` / `IndeterminateUnusableReport` (`K.Protocol.ConformanceIndeterminate`, HTTP `503`): Mandatory validation timed out, threw an availability error, or returned an unusable/null report; gate fails closed with zero protocol revision or state transition created.
2. **Freshness & Cache Invalidation:** Verdict reuse is keyed by `(TenantId, StudyId, CandidateDigest, ContextDigest)` and bounded by `ExpiresAt` evaluated against `IClock.UtcNow`. Any change to model release, rule release, vocabulary release, or implementation guide profile changes `ContextDigest` and immediately prevents reuse.
3. **Safe Retries:** Because indeterminate and rejected outcomes commit zero state and do not consume the protocol version lifecycle, callers may safely retry with the same or a new idempotency key once validation service health is restored.

## 5. Consequences & Trade-offs

- **Positive Impact:** Uniform fail-closed conformance gating across every study write path with zero drift between import, draft, submission, and approval flows.
- **Trade-off:** External or custom conformance evaluators must maintain high availability because timeouts and outages intentionally halt protocol mutations rather than degrading open.

## 6. Implementation & Verification

- **Abstractions & Errors:** `packages/kernel/src/Cadence.Kernel.Abstractions/Protocol/ConformanceGate.cs`, `packages/kernel/src/Cadence.Kernel.Abstractions/Commands/ProtocolCommands.cs`.
- **Gate & Handlers:** `packages/kernel/src/Cadence.Kernel.Application/Protocol/ProtocolConformanceGate.cs`, `packages/kernel/src/Cadence.Kernel.Application/Protocol/ProtocolCommandHandlers.cs`, `packages/ddf/src/UsdmDesignImporter.cs`.
- **Verification:** Verified by `tests/Cadence.UnitTests/Kernel/Protocol/ProtocolConformanceGateTests.cs` covering all 4/4 `CORE-FEAT-713` assertions.
