# Workflows and contracts

## FOLI-WF-701 Activate capture from enrollment

Use a Folio local configuration bound to an Cadence Atlas site. At enrollment and acceptance, revalidate the exact Blueprint version, Cadence Atlas greenlight and actor delegation, scoped membership and active Beacon consent. Withdrawn or stale authority blocks deferred writes even when data entry began offline. Preserve earlier accepted evidence under its original binding.

[OBSERVED] FOLI-FEAT-719 through FOLI-FEAT-736. Resolve screening, eligibility, consent and enrollment at the action time. Under the selected approved definition, activation binds an accepted anchor to planned timepoints. The appointment outcome and occurrence identity determine the effective form selection. Reevaluate conditional obligations after each accepted triggering change. A failed activation leaves no active schedule or partially activated appointments. An uncertain activation is reconciled against the participant schedule before retry.

## FOLI-WF-702 Resolve a clinical discrepancy

[INFERRED: High] FOLI-FEAT-739 through FOLI-FEAT-744. A reviewer opens and may assign a query. A site response can supply an explanation or identify an accepted correction. The closure identifies the reviewed evidence and decision. A rejected correction leaves the query and accepted values intact. When a committed value is wrong, compensate by an attributable successor correction. A delayed notice does not reverse query assignment or establish clinical resolution. FOLI-FEAT-765 adds an attributable proposal that preserves the thread before review. A proposal and a response leave the accepted clinical value unchanged unless a separate correction commits.

## FOLI-WF-703 Verify, attest and protect

[OBSERVED] FOLI-FEAT-713 and FOLI-FEAT-744 through FOLI-FEAT-748. Eligible verification worklist results apply the requested study, site and verification-state filters within effective authority. Review and signing bind to the version being considered. A mutation checks the accepted version and protection at commit and updates affected current verification and attestation status consistently with the correction. A previous signature remains associated with the version signed. Qualified protection and unlock sequencing are open.

```mermaid
sequenceDiagram
    actor Editor
    participant Folio
    participant Shared as Shared assurance
    Editor->>Folio: Submit correction with base version and reason
    Folio->>Shared: Check authority for scoped operation
    alt Current version, valid correction and permitted protection state
        Folio->>Folio: Commit clinical successor, review effects and audit evidence
        Folio-->>Editor: Accepted version
    else Denied, stale or protected
        Folio-->>Editor: Scoped rejection without clinical mutation
    end
```

## FOLI-WF-704 Reconcile a disconnected write

[RECOMMENDED STANDARD] FOLI-FEAT-749 through FOLI-FEAT-753. A local save remains visibly pending. On reconnect, validate scope, definition and base version before accepting queued work. Lost acknowledgement leaves the client uncertain. Resolve by protected lookup or identical replay using the original operation identity. Preserve the last accepted revision and distinguish authorized competing proposals. A qualifying test interrupts transmission before and after commit, then replays both unchanged and altered requests.

## FOLI-WF-705 Produce scoped reports and copies

[INFERRED: High] FOLI-FEAT-704 and FOLI-FEAT-754 through FOLI-FEAT-757, FOLI-FEAT-766 through FOLI-FEAT-769. An exchange client can request study metadata under a dedicated read grant. A deferred extract binds its dataset and profile to a job identity. Cancellation accepted before start prevents that scheduled trigger from starting it. Running-job races and publication cutoffs remain under FOLI-AMB-720. Resolve saved selection against the effective grants, freeze the selection basis and reconcile output counts. Recheck authority at retrieval and delivery. A denied user receives zero restricted metadata, content and counts. The regulated copy preserves versions, audit history and signatures under the approved copy profile. A definition export contains no clinical participants. Tabular projections are declared as projections and report granularity and any omitted relationships.

## FOLI-WF-706 Validate and reconcile imports

[OBSERVED] FOLI-FEAT-758 and FOLI-FEAT-759. Interactive imports expose validation issues before confirmation. Scheduled imports record scoped run outcomes for eligible operators. Revalidate authority, schema profile, clinical rules and base version at commit. Report acceptance, rejection and pending status for each declared unit. Normalize an input only under approved policy and record material transformations. An interruption or uncertain response requires reconciliation by run identity before retry.

## Shared interaction rules

| Property | Folio behavior and verification |
| --- | --- |
| Inputs and error outcomes | Mutations identify scope, target, applicable definition and expected version where applicable. Use distinct scoped outcomes for invalid input, conflict, protection, denial, accepted and uncertain. For denied scope redact target existence. Compare clinical values and history before and after failure. |
| Filters and pagination | Apply access before selection, sorting, counting and pagination. Sort against the declared criterion with stable identity as tie-breaker. Bind a continuation to its selection basis, order and scope, and validate grants on each request. Insert an eligible record mid-traversal and verify the original result remains stable or the continuation reports invalidation. |
| Consistency and events | Commit clinical successor, attributable history and affected review-status changes as one observable transition. Identify events by operation, occurrence and accepted version. Per-record order follows accepted versions. Consumers tolerate repeat delivery and reject stale application where it would replace a newer version. No cross-record total order is assumed. |
| Audit | Retain actor, action, scope, occurrence and version, clinical event and recording time where relevant, prior and resulting information, and reason where required. An event or diagnostic response does not substitute for attributable record history. Rejected-attempt retention is open. |
| Bulk, timeout and compensation | An acceptance acknowledges durable committed units. Timeout alone confers neither acceptance nor rejection. Reconcile against authoritative state, preserve committed data and stage unfinished artifacts until their outcome is clear. Unit atomicity, retry horizon, job timeout, bulk size and delivery SLA require qualification under FOLI-AMB-709. |
| Profile negotiation | An exchange identifies format, edition, profile, terminology and transformation policy. Unsupported or structurally invalid input is reported before clinical commitment. ODM-XML evidence covers multiple editions, including 1.2.1, 1.3.0 and 1.3.2. Receiver profiles and conformance remain open. Verify repeat identities, units, missing and partial dates, reasoned changes and signature associations. USDM, FHIR and CDASH decisions remain with FOLI-AMB-710. |
