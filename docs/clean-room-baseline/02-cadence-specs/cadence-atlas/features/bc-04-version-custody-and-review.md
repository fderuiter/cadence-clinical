# Version custody and review

The scope, authority, consistency and audit rules in the [interaction contract](../04-workflows-and-contracts.md) apply to each feature.

## ATLA-FEAT-736 Receive replacement content

**Origin** [OBSERVED] · Content, history and editing assertions with ALCOA+ custody controls.

**Requirement** Cadence Atlas shall record successfully received replacement bytes under the existing document.

**Authority** Contributor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Receive replacement content
  Scenario: Authorized outcome
    Given a permitted contributor in the selected scope
    When the actor attempts to submit an authorized replacement file for processing
    Then the new received file is visible to authorized custody users

  Scenario: Boundary condition
    Given processing invalid content fails
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-737 Assemble retained version

**Origin** [OBSERVED] · Content, history and editing assertions with ALCOA+ custody controls.

**Requirement** Cadence Atlas shall create an identifiable version from eligible, explicitly selected received bytes.

**Authority** Contributor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Assemble retained version
  Scenario: Authorized outcome
    Given a permitted contributor in the selected scope
    When the actor attempts to assemble selected files belonging to one document
    Then the version identifies the selected content and its order

  Scenario: Boundary condition
    Given content belongs to another document or is unavailable
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-738 Save document content

**Origin** [OBSERVED] · Content, history and editing assertions with ALCOA+ custody controls.

**Requirement** Cadence Atlas shall apply the effective version policy when accepting a save against the expected revision.

**Authority** Contributor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Draft policy may allow a save without a retained revision. Published, retained and signed versions follow version custody rules.

Related contract or decision · ATLA-AMB-709.

```gherkin
Feature: Save document content
  Scenario: Authorized outcome
    Given a permitted contributor in the selected scope
    When the actor attempts to save valid content with a configured minor version policy
    Then the newly appended minor revision carries the submitted bytes

  Scenario: Boundary condition
    Given the expected revision is stale or the policy disallows the save
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-739 Publish current version

**Origin** [OBSERVED] + [RECOMMENDED STANDARD] · Content, history and editing assertions with ALCOA+ custody controls. Candidate conditions require deployment verification.

**Requirement** Cadence Atlas shall change the current pointer and supersede its predecessor in one commit after required review.

**Authority** Custodian requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Related contract or decision · ATLA-WF-705.

```gherkin
Feature: Publish current version
  Scenario: Authorized outcome
    Given a permitted custodian in the selected scope
    When the actor attempts to publish an eligible successor against the expected current version
    Then only the successor is current and predecessor content and decisions remain retrievable

  Scenario: Boundary condition
    Given a mandatory disposition is missing or the current pointer changed
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-740 Read version history

**Origin** [OBSERVED] · Content, history and editing assertions with ALCOA+ custody controls.

**Requirement** Cadence Atlas shall return a stable ordered page of authorized version history.

**Authority** Reviewer requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Read version history
  Scenario: Authorized outcome
    Given a permitted reviewer in the selected scope
    When the actor attempts to request the two newest retained revisions
    Then the permitted entries are returned newest first

  Scenario: Boundary condition
    Given the caller lacks history access
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-741 Retrieve original bytes

**Origin** [OBSERVED] + [RECOMMENDED STANDARD] · Original retrieval assertions with controlled TMF access. Candidate conditions require deployment verification.

**Requirement** Cadence Atlas shall serve only an authorized original resolved by explicit version or by the current pointer.

**Authority** Reviewer or inspector requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

A missing explicit version produces an unavailable result. A missing current pointer produces no current bytes.

Related contract or decision · ATLA-AMB-709.

```gherkin
Feature: Retrieve original bytes
  Scenario: Authorized outcome
    Given a permitted reviewer in the selected scope
    When the actor attempts to request a readable historical version
    Then the delivered bytes match that exact retained version

  Scenario: Boundary condition
    Given the requested version is missing or forbidden
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-742 Reserve editing

**Origin** [OBSERVED] · Content, history and editing assertions with ALCOA+ custody controls.

**Requirement** Cadence Atlas shall issue one working copy for an eligible edit reservation.

**Authority** Contributor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Reserve editing
  Scenario: Authorized outcome
    Given a permitted contributor in the selected scope
    When the actor attempts to reserve a document with no competing reservation
    Then one distinct working copy is issued against the captured base version

  Scenario: Boundary condition
    Given an active reservation already exists
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-743 Check in reserved content

**Origin** [OBSERVED] · Content, history and editing assertions with ALCOA+ custody controls.

**Requirement** Cadence Atlas shall publish a valid reserved edit against its captured base under the effective version policy.

**Authority** Contributor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Check in reserved content
  Scenario: Authorized outcome
    Given a permitted contributor in the selected scope
    When the actor attempts to check in an eligible working copy against an unchanged base
    Then the original has the checked-in content and the reservation is closed

  Scenario: Boundary condition
    Given the base has changed or the caller lacks reservation authority
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-744 Cancel edit reservation

**Origin** [OBSERVED] · Content, history and editing assertions with ALCOA+ custody controls.

**Requirement** Cadence Atlas shall retire an authorized working copy without modifying published content.

**Authority** Contributor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Cancel edit reservation
  Scenario: Authorized outcome
    Given a permitted contributor in the selected scope
    When the actor attempts to cancel the caller's active reservation
    Then the working copy is retired and current bytes remain unchanged

  Scenario: Boundary condition
    Given the reservation is controlled by another actor
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-745 Restore historical version

**Origin** [OBSERVED] · Content, history and editing assertions with ALCOA+ custody controls.

**Requirement** Cadence Atlas shall publish a new version containing the bytes of an eligible historical version.

**Authority** Custodian requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Review and approval rules apply to the new version. Historical signatures remain attached to their original versions.

Related contract or decision · ATLA-ADR-703.

```gherkin
Feature: Restore historical version
  Scenario: Authorized outcome
    Given a permitted custodian in the selected scope
    When the actor attempts to restore a readable superseded revision
    Then the new current revision has those bytes and the earlier history remains intact

  Scenario: Boundary condition
    Given the source version is unavailable or the expected current pointer changed
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-746 Route version for review

**Origin** [OBSERVED] + [RECOMMENDED STANDARD] · Configured review interactions and documented approval intent with version-bound TMF custody. Candidate conditions require deployment verification.

**Requirement** Cadence Atlas shall create one review for a submitted version under a policy that resolves an eligible reviewer.

**Authority** Contributor or review coordinator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Related contract or decision · ATLA-WF-705.

```gherkin
Feature: Route version for review
  Scenario: Authorized outcome
    Given a permitted contributor in the selected scope
    When the actor attempts to submit a version under an applicable review rule
    Then one pending request names that version, reviewer and policy

  Scenario: Boundary condition
    Given the rule has no eligible reviewer
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-747 Record review disposition

**Origin** [OBSERVED] + [RECOMMENDED STANDARD] · Configured review interactions and documented approval intent with version-bound TMF custody. Candidate conditions require deployment verification.

**Requirement** Cadence Atlas shall bind a guarded review decision to the exact version and expected review state.

**Authority** Reviewer requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Related contract or decision · ATLA-WF-705.

```gherkin
Feature: Record review disposition
  Scenario: Authorized outcome
    Given a permitted reviewer in the selected scope
    When the actor attempts to approve a pending version with required rationale
    Then the accepted decision identifies the version, reviewer and outcome

  Scenario: Boundary condition
    Given the state is stale, the actor is ineligible or the decision is disallowed
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-748 Read review history

**Origin** [OBSERVED] · Configured review interactions and documented approval intent with version-bound TMF custody.

**Requirement** Cadence Atlas shall return authorized review transitions with their recorded comments.

**Authority** Reviewer or custodian requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Read review history
  Scenario: Authorized outcome
    Given a permitted reviewer in the selected scope
    When the actor attempts to read history after one permitted decision
    Then the decision and comment are visible against their version

  Scenario: Boundary condition
    Given the caller lacks history authority
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-749 Apply timed review transition

**Origin** [OBSERVED] · Configured review interactions and documented approval intent with version-bound TMF custody.

**Requirement** Cadence Atlas shall advance an eligible review once when its configured time guard is met.

**Authority** Review service requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Related contract or decision · ATLA-AMB-711.

```gherkin
Feature: Apply timed review transition
  Scenario: Authorized outcome
    Given a permitted review service in the selected scope
    When the actor attempts to evaluate a pending review after the configured interval
    Then one timed transition is committed

  Scenario: Boundary condition
    Given a competing decision already changed the review state
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-750 Run configured review action

**Origin** [OBSERVED] · Configured review interactions and documented approval intent with version-bound TMF custody.

**Requirement** Cadence Atlas shall dispatch the applicable action for a committed transition using a stable logical effect identity.

**Authority** Review service requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Related contract or decision · ATLA-AMB-711.

```gherkin
Feature: Run configured review action
  Scenario: Authorized outcome
    Given a permitted review service in the selected scope
    When the actor attempts to enter a state with a configured action
    Then the action is tracked against the transition

  Scenario: Boundary condition
    Given the triggering transition did not commit
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```
