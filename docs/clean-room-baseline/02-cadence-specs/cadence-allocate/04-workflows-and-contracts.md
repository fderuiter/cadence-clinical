# Workflows and contracts

## ALLO-WF-701 Review, test and activate

Validate sites, arms, factors, capacity and strategy before activation. Exercise a synthetic enrollment in a test run. Bind approval where required to the exact version. Verify a transition event and zero test records in live projections. Check current state after response loss. For approved prospective amendments, decisions racing the change bind one complete version, or refuse if the effective boundary is unresolved. Exercise failed initialization and verify zero partial live activation. See ALLO-AMB-701 and ALLO-AMB-707.

## ALLO-WF-702 Admit and assign

Before assignment, verify the exact approved release, Cadence Atlas greenlight and applicable actor delegation, scoped enrollment binding and effective Beacon consent under the master trial journey. The decision and its audit shall commit under the same current admission predicate. A failed or stale predicate has zero allocation effects.

```mermaid
sequenceDiagram
    actor E as Site staff or integration
    participant A as Allocate
    participant R as Decision evidence
    E->>A: Scoped pseudonym and factor values
    A->>A: Resolve authority, version, stratum and limits
    alt Permitted and eligible
        A->>R: Commit assignment with attributable decision evidence
        A-->>E: Permitted result
    else Refused
        A-->>E: Scoped refusal
    end
```

One authoritative commit boundary orders capacity, uniqueness, assignment and strategy state. A failed precommit attempt consumes zero slots. Report invalid input, closed enrollment, conflict or exhaustion only within current scope. Use two sites and two arms with a last-slot race and a concurrent repeated pseudonym. Verify one eligible winner when the service is healthy and at most one commit under failure.

## ALLO-WF-703 Reconcile uncertain delivery

On timeout, use authorized lookup by the original scoped allocation identity. An equivalent retry binds the same tenant, sponsor, study, site, enrollment, design revision, initial consent evidence and canonical covariates. Under current disclosure authority, return the original opaque receipt and do not allocate again. Reject changed intent under the same operation identity. Retain assignment uniqueness and evidence for the life of the enrollment. Escalate inconclusive lookups. Delivery failure causes zero compensating assignments. Allocation timing budgets remain under ALLO-AMB-709.

## ALLO-WF-704 Handle corrections and emergency disclosure

Record reasoned corrections, withdrawals and releases with prior values. Exercise overlapping correction and repeat release with zero extra capacity returned. Emergency unblinding uses the dedicated authority and single-use attestation in PLAT-FEAT-704. Verify current policy, scope, reason and required approval before commitment. Record authorized and denied attempts without sending restricted content to ineligible recipients. Review the emergency disclosure under the applicable study procedure.

## ALLO-WF-705 Review, export and apply retention

Filter by current scope before counts and selection. Review results at a declared cutoff. For supported paging, use stable order by recorded time with a unique tie-breaker, bind continuation to the cutoff, and recheck current scope. Verify field and population parity across supported structured, delimited and grouped exports. Resolve size limits, partial failures and snapshot guarantees per version. Audit required reads, exports and disposition. Reconcile failed reminders and disposition against due work and current archive state. Release of archived records from ordinary access requires successful governed disposition.

| Contract | Boundary |
| --- | --- |
| Versions | Publish supported versions and operation coverage. Reject unsupported versions with a scoped error. Validate permitted results for each version. |
| Bulk | Scoped retrieval and approved exports are supported concepts. Bulk enrollment and atomicity of partial batches lack evidence. |
| Events | Decisions, design transitions, corrections, releases and required disclosure/export events carry stable evidence identity. Reconstruct their order within the owning record. Public delivery, cross-record ordering and replay guarantees need an approved contract. |
| Clinical exchange | No certified USDM, FHIR or ODM profile. Pin designated versions, terminology, identifier mapping, acknowledgment, replay and rejection granularity before enabling a profile. Verify scoped negative cases and lossless clinical round trips. |
