# Review and corrections

## FOLI-FEAT-739 Open a discrepancy

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Monitor, data manager, site responder or investigator. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a user with query authority identifies an issue on an in-scope record or item occurrence, Folio shall create a query linked to the affected occurrence and visible in scope.

**Boundary.** When clinical data become unavailable after opening, Folio shall preserve the query and distinguish unavailable evidence from accepted resolution.

**Applicability.** An item-level discrepancy addresses the specific instance and row. Histories for different repeats stay distinct.

```gherkin
Feature: FOLI-FEAT-739 Open a discrepancy
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a user with query authority identifies an issue on an in-scope record or item occurrence
    Then Folio creates a query linked to the affected occurrence and visible in scope

  Scenario: Boundary case
    Given the relevant study policy is active
    When clinical data become unavailable after opening
    Then Folio preserves the query and distinguish unavailable evidence from accepted resolution

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-740 Run selected edit checks

[RECOMMENDED STANDARD] A delegated data manager shall be able to run the admitted edit-check revision against a fixed clinical snapshot. Return evidence for each rule in approved numeric priority and then stable rule identity order. Rules read the same immutable input and never mutate it.

A missing required value yields Missing with a blocking result when the field is required for lock. A type, unit or precision violation yields Invalid. For optional missing operands, return Not assessable unless the rule explicitly tests absence. Separate an explicit valid zero from a missing or invalid operand. Compare exact declared decimal values against inclusive or exclusive profile boundaries. Quantize display only, to declared places using ties to even. Record input revision, ordered rule IDs, outcomes, counts, cutoffs and exact evidence references. Resuming an interrupted run with the same scoped identity shall return each already reconciled finding once. An unresolved lock-critical result blocks closeout under the master trial journey.

### Acceptance criteria

```gherkin
Scenario: Required value missing
  Given a lock-required result is absent in fixture revision 5
  When the data manager runs the validation policy
  Then the rule returns Missing and flags a lock blocker

Scenario: Invalid input is not zero
  Given an admitted numeric field contains invalid text and a separate field contains numeric zero
  When the manager evaluates both fields
  Then the first yields Invalid and the second is evaluated as zero

Scenario: Stable sequence at tied priority
  Given rules R02 and R01 have the same priority and read revision 5
  When two authorized reviewers run the same policy
  Then both reports list R01 before R02 with the same outcomes and input revision

Scenario: Displayed rounding leaves boundary intact
  Given a result of 2.505 is displayed with two places and the rule requires a value greater than 2.50
  When the review is generated
  Then the display is 2.50 but the comparison passes using the exact value

Scenario: Foreign scope cannot run checks
  Given an East data manager has no West grant
  When the manager submits a West snapshot selector
  Then no rule report or existence detail is returned
```

## FOLI-FEAT-741 Assign a discrepancy

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Monitor, data manager, site responder or investigator. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized reviewer assigns an open discrepancy to an eligible respondent, Folio shall show it in the respondent's authorized worklist.

**Boundary.** When the proposed recipient lacks scope for the record, Folio shall deny assignment without sending clinical details.

```gherkin
Feature: FOLI-FEAT-741 Assign a discrepancy
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized reviewer assigns an open discrepancy to an eligible respondent
    Then Folio shows it in the respondent's authorized worklist

  Scenario: Boundary case
    Given the relevant study policy is active
    When the proposed recipient lacks scope for the record
    Then Folio denies assignment without sending clinical details

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-742 Append a site response

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Monitor, data manager, site responder or investigator. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an eligible site user submits an explanation or references an accepted correction on an open discrepancy, Folio shall retain the response for authorized review.

**Boundary.** When the response proposes a value change without a permitted correction, Folio shall leave the accepted clinical value unchanged.

**Applicability.** An authorized reviewer can retrieve the earlier responses and their attribution in thread order after later responses or decisions.

```gherkin
Feature: FOLI-FEAT-742 Append a site response
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an eligible site user submits an explanation or references an accepted correction on an open discrepancy
    Then Folio retains the response for authorized review

  Scenario: Boundary case
    Given the relevant study policy is active
    When the response proposes a value change without a permitted correction
    Then Folio leaves the accepted clinical value unchanged

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-743 Close a reviewed discrepancy

[RECOMMENDED STANDARD] A delegated reviewer shall close a discrepancy only against its expected thread and target revisions with an attributable review disposition. The recorded evidence shall carry the policy revision, resolved target revision, rationale and reviewer. Concurrent correction invalidates a stale close request and a corrected target requires renewed evaluation before it can support a lock. When required closure evidence is absent, preserve the open thread.

Open lock-critical discrepancies shall prevent lock. A scoped independent sponsor quality approver may sign a justified, time-bound exception for an explicitly eligible noncritical item on an exact candidate. An exception leaves the discrepancy state visible. A changed candidate, expired exception or expired reviewer grant invalidates its use.

### Acceptance criteria

```gherkin
Scenario: Close exact corrected item
  Given the delegated reviewer has discrepancy revision 3 and target revision 8 with a verified correction
  When the reviewer closes it with an attributed reason
  Then one closed successor cites target revision 8 and retains all prior evidence

Scenario: Competing target edit
  Given a reviewer starts with target revision 8 and another authorized actor commits revision 9
  When the initial close is submitted
  Then the stale request fails and the issue is still pending review at revision 9

Scenario: Critical issue cannot be waived
  Given a lock-critical thread remains open
  When a quality approver attempts to waive it for the candidate
  Then the exception is refused and lock remains blocked

Scenario: Independent exception expires
  Given a signed eligible noncritical exception has expired
  When the lock readiness check reevaluates the exact candidate
  Then the exception cannot satisfy the gate and its history remains visible

Scenario: Wrong site cannot close
  Given a West reviewer has no grant for the East discrepancy
  When the reviewer attempts to close it
  Then no target metadata is disclosed and no thread transition occurs
```

## FOLI-FEAT-744 Commit a controlled correction

[RECOMMENDED STANDARD] The Cadence integrity baseline applies to attributable versions, controlled writes and recoverable outcomes.

**Authority.** Monitor, data manager, site responder or investigator. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized editor submits a valid reasoned correction against the current unlocked version, Folio shall commit a new version with the reason and recoverable prior values.

**Boundary.** When the base version is superseded or the record is protected at commit, Folio shall reject the correction without overwriting the accepted values.

```gherkin
Feature: FOLI-FEAT-744 Commit a controlled correction
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized editor submits a valid reasoned correction against the current unlocked version
    Then Folio commits a new version with the reason and recoverable prior values

  Scenario: Boundary case
    Given the relevant study policy is active
    When the base version is superseded or the record is protected at commit
    Then Folio rejects the correction without overwriting the accepted values

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-745 Record source verification

[RECOMMENDED STANDARD] An independently delegated monitor shall record source data verification for the exact clinical revision and specified item scope, with reviewer, comparison instant and controlled source evidence reference. The record of verification is immutable.

A clinical edit within the verified scope shall invalidate its current SDV status atomically with the successor revision. Preserve the prior verification and mark the successor as awaiting re-verification. Verification and edit requests shall compare against current expected revision at commitment. A required missing or invalidated SDV blocks lock. The verification worklist shall filter by requested status and current site scope before disclosing eligible records or counts. Assure and Cadence Atlas shall cite the candidate's exact verification evidence under the master trial journey.

### Acceptance criteria

```gherkin
Scenario: Verify current data
  Given the independent East monitor compares current item revision 4 against its controlled source
  When the monitor accepts verification
  Then the recorded evidence identifies revision 4 and the required SDV is satisfied

Scenario: Clinical correction invalidates SDV
  Given item revision 4 has a current verification
  When a clinical correction commits revision 5
  Then revision 4 verification remains readable and revision 5 is awaiting verification

Scenario: Verification races correction
  Given the monitor attempts verification of revision 4 after clinical revision 5 wins commitment
  When the verification commits against expected revision 4
  Then the stale request is rejected and no current verification is asserted

Scenario: Reviewer is the author
  Given a site data author has no independent monitor grant
  When the author attempts to verify their own revision
  Then the request is denied and creates no SDV evidence

Scenario: Invalidated SDV blocks filing
  Given a required SDV is invalidated after an Assure readiness disposition
  When the candidate is offered for lock and final inspection filing
  Then neither lock nor final filing proceeds with the stale evidence
```

## FOLI-FEAT-746 Apply reviewer validation

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Monitor, data manager, site responder or investigator. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a user with review authority validates a record meeting the applicable review criteria, Folio shall record reviewer validation independently of capture completeness and signature.

**Boundary.** When an entry worker declares reviewer validation without authority, Folio shall reject the declaration without changing review status.

```gherkin
Feature: FOLI-FEAT-746 Apply reviewer validation
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a user with review authority validates a record meeting the applicable review criteria
    Then Folio records reviewer validation independently of capture completeness and signature

  Scenario: Boundary case
    Given the relevant study policy is active
    When an entry worker declares reviewer validation without authority
    Then Folio rejects the declaration without changing review status

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-747 Enforce effective record protection

[RECOMMENDED STANDARD] The Cadence integrity baseline applies to attributable versions, controlled writes and recoverable outcomes.

**Authority.** Monitor, data manager, site responder or investigator. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a clinical mutation reaches commit while effective record protection prohibits it, Folio shall refuse the mutation at the commit boundary.

**Boundary.** When a permitted protection transition precedes a valid mutation, Folio shall evaluate the mutation against the effective state and attribute both transitions.

**Applicability.** An authorized visit-definition lock changes effective protection on covered records. A release removes the selected lock. FOLI-AMB-707 retains the precedence decision for overlapping scopes and the rule for restoring prior state. Exercise correction, intake and replay against covered records and compare the accepted state after release.

```gherkin
Feature: FOLI-FEAT-747 Enforce effective record protection
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a clinical mutation reaches commit while effective record protection prohibits it
    Then Folio refuses the mutation at the commit boundary

  Scenario: Boundary case
    Given the relevant study policy is active
    When a permitted protection transition precedes a valid mutation
    Then Folio evaluates the mutation against the effective state and attribute both transitions

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-748 Bind investigator attestation

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Monitor, data manager, site responder or investigator. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized investigator confirms identity and attests to the eligible clinical version, Folio shall bind the attestation and its meaning to that exact version.

**Boundary.** When an amendment changes covered content or confirmation fails, Folio shall require a new attestation for changed content and never apply a failed signature.

```gherkin
Feature: FOLI-FEAT-748 Bind investigator attestation
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized investigator confirms identity and attests to the eligible clinical version
    Then Folio binds the attestation and its meaning to that exact version

  Scenario: Boundary case
    Given the relevant study policy is active
    When an amendment changes covered content or confirmation fails
    Then Folio requires a new attestation for changed content and never apply a failed signature

  Scenario: Previous signature survives amendment
    Given a signed form included in a signed visit and an authorized editor with permission to amend it
    When the editor commits a correction affecting the signed content
    Then the prior signature still identifies its old version and the affected current content requires renewed attestation

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```


## FOLI-FEAT-765 Record a proposed discrepancy resolution

**Origin.** [INFERRED: Medium] Discrepancy status and response actions.

**Authority.** Site responder or monitor. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When a user with proposal authority submits a resolution for an eligible open discrepancy, Folio shall expose the proposal as a pending review decision on that thread.

**Qualification.** Verify under FOLI-AMB-706 and the shared interaction rules for clinical operations. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-765 Record a proposed discrepancy resolution
  Scenario: Authorized outcome
    Given a user with proposal authority submits a resolution for an eligible open discrepancy
    When Folio processes the request
    Then Folio must expose the proposal as a pending review decision on that thread

  Scenario: Boundary outcome
    Given an eligible thread already has a response
    When an authorized responder proposes resolution
    Then the response stays in history and the thread remains eligible for closure review

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```
