# Workflows and contracts

Workflow guarantees are candidate Cadence controls. Deployment validation and service-profile approval are pending.

## ASSU-WF-701 Recalculate and review monitoring evidence

[OBSERVED] Batch input, grouped rates and indicators, and date-based report assembly are supported by static evidence. [RECOMMENDED STANDARD] ICH E6(R3) risk-based quality management and ALCOA+ motivate the proposed correction and publication controls.

```mermaid
sequenceDiagram
  actor Steward as Data steward
  participant Map as Data preparation
  participant Calc as Metric calculation
  participant Evaluate as Indicator evaluation
  participant Report as Report assembly
  actor Reviewer as Risk reviewer
  Steward->>Map: Study extract revision and mapping policy
  Map->>Calc: Accepted mapped batch with cutoff and scoped keys
  Calc->>Evaluate: Measures, exposure, strata and scores
  Evaluate->>Report: Assessability, flags and weighted contributions
  Report-->>Reviewer: Current revision, earlier comparator and evidence
  Steward->>Map: Correction at the same cutoff
  Map->>Calc: New accepted revision
  Calc->>Evaluate: Recomputed measures
  Evaluate->>Report: Corrected evaluation
  Report-->>Reviewer: Superseding revision and revised comparison
```

| Interaction | Contract and failure behavior |
| --- | --- |
| Intake | Accept a batch of domain datasets and declared types scoped to one study. Identify missing domains, optional omissions and declaration conflicts separately. Return scoped diagnostics and a disposition for the batch. Proposed publication blocks on unresolved required inputs. |
| Calculate | Carry membership, group identity, cutoff, stratum and measure units. Count or sum from the cohort. Validate numeric inputs and record exposure alongside the rate. Missing inputs and undefined rates have distinct dispositions. |
| Evaluate | Carry metric version, policy, assessability, classification and eligible weight. Resolve minimum accrual before assigning a flag under the selected policy. Preserve a sparse result where supported. |
| Review | Apply authorized study, group level, group identity, metric, stratum and snapshot filters before returning rows, counts or export. Proposed session pins one report revision across pagination and evidence copies. Order by the requested sort and then the stable row key. Return an invalid-cursor outcome if the revision or filter changes. Pagination remains unverified. |
| Publish or replay | Proposed publication commits a complete scoped revision and its lineage as one observable change. A failed run preserves the prior revision and records a scoped failure outcome. Pinned study, cutoff, extract revision and policy identify equivalent attempts. Replaying a completed request returns the same published revision. Concurrent corrections with the same predecessor require explicit supersession resolution. |

Batch submissions and reads are the evidenced interactions. No observed event delivery guarantees or timing budgets were established. If deployed with asynchronous handoffs, use revision-scoped deduplication, process revision order within each study and cutoff, and reconcile duplicate delivery against the committed outcome. A proposed timeout reports an incomplete attempt with a retryable identifier and exposes no partial publication. Bulk completion, export and timeout limits require workload and risk approval. Interactive review and recovery use ASSU-NFR-707 and ASSU-NFR-710.

The mapped tabular shape has no confirmed CDISC release or terminology binding. For proposed versioned imports, validate the declared profile before processing, report unsupported versions or term failures with scoped acknowledgement, and account for each lossy conversion. CSV is evidence of a configured listing output. Round-trip conformance and signed export are unverified.

### Synthetic acceptance criteria

Use one study, three distinct site identities across two countries, and the same display code for two sites. Use one eligible measure and a second stratum with one missing measure. The pinned synthetic reference has expectation and variance of 1 at the first site. Use the standard-score policy and a minimum exposure of five. Give its monitored indicator weight 2 and a second eligible indicator with score 1 weight 3. The first score moves from 2 to 1 on correction, so the index moves from 7/5 to 5/5. Rates and percentage-point changes are separate descriptive measures.

```gherkin
Feature: ASSU-WF-701 Recalculate and review monitoring evidence
  Scenario: Initial snapshot and equivalent input permutation
    Given an earlier first-site rate of 1 event per 10 exposure units
    And a current batch with first-site 3 of 10, second-site 1 of 2 and third-site 0 of 0
    And an identical duplicate mapping and an absent optional measure
    When the authorized analyst processes the batch and repeats it with rows permuted
    Then mapped keys, types, counts and exposure are equivalent by analytical key
    And the first site shows 30 percent, a high watch flag at score 2, an index of 7/5 and change of plus 20 percentage points
    And the second site is sparse, the third site has undefined rate and the missing stratum is distinguishable
    And normalized review rows and their input and policy evidence references are equivalent

  Scenario: Late correction at the same cutoff
    Given the initial revision is published
    When a correction changes the first-site event count from 3 to 2
    Then a distinct revision shows 20 percent, an ordinary classification at score 1, an index of 5/5 and change of plus 10 percentage points
    And the earlier comparator is unchanged
    And the initial revision remains retrievable with its original source and policy references
    And unaffected group and stratum results are equivalent

  Scenario: Declaration conflict and required omission
    Given a batch has conflicting declarations for one target and lacks a required input
    When intake is attempted in both declaration orders
    Then each proposed intake rejects publication and records the applicable exceptions
    And the prior report revision stays visible

  Scenario: Inaccessible evidence
    Given a reviewer has access to only one of two sites with the same display code
    When the reviewer attempts to retrieve or export the other site's evidence
    Then no restricted row, count or evidence copy is returned
```

The correction workflow and equivalence scenarios are proposed and remain unexecuted.

## ASSU-WF-702 Reproduce a corrected run

[RECOMMENDED STANDARD] ICH E6(R3) traceability and ALCOA+.

- For each completed run, the analysis shall record one immutable run identity binding the study, group selection, input revision, indicator revision, method revision, observation window, receipt cutoff and output.
- For each replay of that identity, the analysis shall reproduce its published classification and numeric results at the declared calculation precision.
- For duplicate requests with the same study-scoped request identity and inputs, the candidate batch shall expose one published outcome.
- For reuse of that request identity with different inputs, the candidate batch shall report a conflict.
- After a failed calculation, the candidate batch shall preserve the last published snapshot.

Candidate consistency boundary is the whole run. Publish after the run completes and retain the previous run on failure or retry. Where a deployment emits completion events, storage of the result must precede delivery. Design verification probes duplicate delivery, restart and out-of-order completion using run identities. Ordering and replay guarantees for external events, deferred time budgets and retry limits remain owner decisions. No external event delivery is evidenced.

### Synthetic reviewer reconstruction

Use sites A and B with 10 and 40 eligible participants, respectively, plus site C with no eligible exposure. Supply 8 and 12 events and 100 and 800 participant-days to A and B. Site rates are 0.080 and 0.015. The pooled rate over those sites is 20/900. Test C with explicit zero exposure, missing exposure and positive exposure with zero events. Probe both threshold directions with scores immediately below, at and immediately above each limit, including pairs that display the same rounded value.

```gherkin
Feature: Reconstruct changes across runs
  Scenario: Isolate late data from a threshold amendment
    Given the data custodian supplies one late in-window event for site B after the initial receipt cutoff
    And the risk manager prepares a separate threshold revision
    When the authorized reviewer compares the original, data-only, definition-only and combined runs
    Then the original shows 12 events at site B and the corrected input shows 13
    And the data-only comparison preserves the original threshold revision
    And the definition-only comparison preserves the original numerator and denominator
    And the combined comparison identifies both changed revisions
    And the reviewer can recover the original score and classification by run identity
```

A sponsor assurance exercise may attach the applicable run to an escalation decision and trace assignment, rationale and closure in the designated oversight process. This exercise tests a candidate handoff under ASSU-AMB-705.

## ASSU-WF-703 Document review, release and retirement

[OBSERVED] Document-control and review procedures. An author submits an identified edition. An independent reviewer returns comments or approves that edition. The quality-authorized releaser releases after review and decides training needs. Obsolescence or supersession initiates archival. In the synthetic rejected revision walkthrough, release evidence remains absent and review comments explain why revision is needed. For the obsolete procedure, the archive supplies the historical edition. Final rejection, resubmission history, effective time and as-of reconstruction remain open under ASSU-AMB-709 and ASSU-AMB-710.

```mermaid
sequenceDiagram
    actor Author
    actor Reviewer
    actor Quality
    participant Custody
    Author->>Reviewer: Submit identified revision
    alt Changes needed
        Reviewer-->>Author: Return revision-specific comments
    else Successful review
        Reviewer->>Quality: Approval for reviewed revision
        Quality->>Custody: Release reviewed revision
        opt Earlier edition replaced or obsolete
            Quality->>Custody: Archive historical edition
        end
    end
```

## ASSU-WF-704 Material amendment and custody

[OBSERVED] Record-control procedure. The process owner assesses significance. A minor correction follows case-specific assessment. A material amendment creates a replacement and archives the prior record. Apply the replacement's governing review rule. [RECOMMENDED STANDARD] For adopted electronic custody, the records custodian shall reconstruct the predecessor and replacement as one consistent chain after an interrupted transition. Test rejection of a stale predecessor decision and recovery after the replacement is recorded while archival is incomplete. Preserve the prior record during reconciliation. See ASSU-AMB-710 and ASSU-AMB-714.

## ASSU-WF-705 Change and risk handoff

[OBSERVED] Change and verification procedures. The process owner links origin and changed requirements. The quality and risk roles assess impact, including external referral where applicable, then review verification results and residual-risk approval before release. A failing required check withholds eligibility. Test a change with a new risk control, failed regression evidence and a later passing verification outcome. External acknowledgement, notification failure and response deadline remain open under ASSU-AMB-717.

## ASSU-WF-706 CAPA investigation to closure

[OBSERVED] Nonconformity and CAPA procedures and closure aid. Quality triages, decides on immediate action, investigates with the relevant subject matter contributor, evaluates action risk and assigns actions and dates. The action owner provides implementation evidence. The quality manager or permitted delegate records implementation verification and later evaluates effectiveness before closure. In the synthetic awaiting-effectiveness case, the reviewer can locate verification evidence separately and the case stays open. Reporting deadlines and criticality inform due dates. Failure, inconclusive evidence and closure timestamp capture remain open under ASSU-AMB-711 and ASSU-AMB-712.

```mermaid
sequenceDiagram
    actor Assignee
    actor Quality
    participant CaseEvidence
    Quality->>Assignee: Assign action and due date
    Assignee->>Quality: Supply implementation evidence
    Quality->>CaseEvidence: Record implementation verification
    alt Effectiveness evidence pending
        Note over CaseEvidence: Case remains open
    else Effectiveness demonstrated
        Quality->>CaseEvidence: Record effectiveness and dated closure
    end
```

## ASSU-WF-707 Audit and management review feedback

[OBSERVED] Audit and management review procedures and report forms. Audit planning weighs repeated findings and organizational change. The audit lead records findings and obtains applicable report sign-off. Follow-up confirms effectiveness before final closure. Management reviews prior measures, audit, CAPA, change, feedback, risk and performance inputs and assigns decisions and measures. Verify a case with an agreed report and an outstanding finding, followed by a review that carries the finding forward. End-to-end action linkage remains open under ASSU-AMB-716.

## ASSU-WF-708 Assess and verify an intended use

[INFERRED: High] Inventory, scoring, verification and evidence outputs support these working stages. The identities and handoffs in this sequence specify a proposed cross-domain contract.

```mermaid
sequenceDiagram
    actor Owner as System owner
    actor Risk as Risk assessor
    participant Record as Assurance record
    actor Executor as Assurance executor
    actor Review as Verification reviewer
    actor QA as QA lead
    Owner->>Record: Submit system scope and use revision
    Risk->>Record: Record policy, process risk and proposed plan
    Review->>Record: Accept scoped verification objectives
    Executor->>Record: Submit attempt outcomes and evidence with provenance
    Review->>Record: Review coverage, conflicts and issues
    QA->>Record: Record residual risk and release disposition
```

The record shall present the exact use, policy, plan and attempt revisions involved in a disposition. If evidence collection fails after an outcome is recorded, preserve that outcome and mark the affected evidence missing. If publication fails, retain the reviewed snapshot and expose the publication error. Republishing the snapshot leaves its review decision intact.

## ASSU-WF-709 Reconcile failure, conflict and change

[RECOMMENDED STANDARD] Use the following synthetic acceptance exercise for controlled change and objective evidence review.

```gherkin
Feature: ASSU-WF-709 Lot disposition assurance review
  Scenario: Separate a verification failure from a passing integrity check
    Given revision A includes High risk lot disposition and Not High administrative workload counts
    And the lot disposition authorization check failed and its fallback check was skipped
    And the administrative charter has accepted objective evidence
    And the audit extract passed its integrity check
    When a summary asserts that authorization passed
    Then the reviewer sees the disputed authorization claim and both underlying assertions
    And the audit integrity result remains a distinct pass
    And QA records a hold for revision A lot disposition with its open issue and reviewer
    And administrative coverage remains independently reviewable

  Scenario: Scope change requires a successor decision
    Given QA can retrieve the risk rationale, run, evidence, issue and disposition for revision A
    When revision B adds manual override for lot disposition
    Then the lot decision requires reassessment against the changed use
    And revision A history remains retrievable
    And revision B requires its own QA disposition

  Scenario: Corrected assurance preserves history
    Given a reviewer verified the correction for the original authorization issue
    When QA reviews a new complete matching run for its exact use revision
    Then the prior failure remains retrievable with the verified retest
    And approval is available only after acceptance of residual risk and resolution of blocking issues
```

## ASSU-WF-710 Regression, publication and recovery

[OBSERVED] Change, schedule and manual regression initiation are declared. Verification and evidence checks precede publication. Same-run lineage and publication of failed attempts remain open. [RECOMMENDED STANDARD] The workflow shall retain a reviewable terminal outcome for every registered attempt. An accepted request names its trigger, scope, attempt identity and deadline. At the deadline, an unfinished attempt is marked timed out and remains visible. Retry uses a new linked attempt after execution has begun. Exact replay of a submission uses the original identity. Automated recovery and notification delivery guarantees are unverified. The workflow owner sets execution and publication budgets by profile before deployment. Interactive metadata targets are in [NFR and compliance](05-nfr-and-compliance.md).
## Interaction and delivery contract

For every protected read, apply authorization before selecting, counting or paginating records. Bind continuation to the authorized scope, pinned revision, filter and sort. Break sort ties by stable record identity. Reject a mismatched continuation without disclosing results. Recheck current authorization when providing a copy or resuming deferred work.

An accepted transition has an actor, record identity, predecessor, new revision, decision outcome, effective time and recording time. Reject a stale predecessor. Exact retries with the same authorized scope, key and payload return the original outcome. Reuse of the key with changed input returns a conflict. For asynchronous consumers, expect duplicate delivery, deduplicate on event identity and apply accepted record revisions in order. Reconcile a gap before applying dependents.

Batch monitoring intake reconciles every required domain before publishing a complete revision. Batch assurance intake reports each evidence item's acceptance or rejection and credits only accepted items with matching bindings. Failure before publication preserves the prior authoritative revision. Failure after a commit returns the original outcome on replay. An in-flight external action remains pending until reconciled, with its identity and outcome retained.

Pin format version and approved field scope on export. Reject incompatible versions with a corrective diagnostic. For approved exchange profiles, validate vocabulary, units, required fields, authorization and acknowledgement. Round trip values, relationships and units and disclose any lossy transformation. USDM, FHIR and SDTM bindings require owner disposition in ASSU-AMB-708 and ASSU-AMB-727.

The service owner approves per-interaction timeouts, retry limits and deferred or bulk service objectives before release. A timeout gives a scoped pending or failed disposition and a reconciliation reference for uncertain commit. Interactive objectives are in ASSU-NFR-710 and ASSU-NFR-715. External change assessment remains pending under ASSU-AMB-717 until applicable evidence is received.
