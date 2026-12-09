# Study operations

The scope, authority, consistency and audit rules in the [interaction contract](../04-workflows-and-contracts.md) apply to each feature.

## ATLA-FEAT-701 Register study

**Origin** [OBSERVED] · Study setup and scoped lookup interactions.

**Requirement** Cadence Atlas shall create a study in a policy-permitted initial state.

**Authority** Study administrator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Register study
  Scenario: Authorized outcome
    Given a permitted study administrator in the selected scope
    When the actor attempts to register Cedar as Draft under its owning organization
    Then Cedar is visible in Draft under that organization

  Scenario: Boundary condition
    Given the selected initial state is prohibited
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-702 Change study state

**Origin** [OBSERVED] · Study setup and scoped lookup interactions.

**Requirement** Cadence Atlas shall accept a state transition only from its permitted predecessor.

**Authority** Study administrator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Change study state
  Scenario: Authorized outcome
    Given a permitted study administrator in the selected scope
    When the actor attempts to advance Cedar along an allowed transition
    Then Cedar has the requested state and its previous state remains in history

  Scenario: Boundary condition
    Given the transition is prohibited or the expected state is stale
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-703 Assign organizational ownership

**Origin** [OBSERVED] · Study setup and scoped lookup interactions.

**Requirement** Cadence Atlas shall link a study to the selected eligible owning organization.

**Authority** Study administrator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Assign organizational ownership
  Scenario: Authorized outcome
    Given a permitted study administrator in the selected scope
    When the actor attempts to assign Cedar to an organization in its tenant
    Then the study identifies that organization as owner

  Scenario: Boundary condition
    Given the organization belongs to another tenant
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-704 Maintain study groups

**Origin** [OBSERVED] · Study setup and scoped lookup interactions.

**Requirement** Cadence Atlas shall scope each configured group to its owning study.

**Authority** Study administrator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Maintain study groups
  Scenario: Authorized outcome
    Given a permitted study administrator in the selected scope
    When the actor attempts to add a group to Cedar
    Then the group is available for Cedar assignments

  Scenario: Boundary condition
    Given a linked group belongs to another study
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-705 Find studies

**Origin** [OBSERVED] · Study setup and scoped lookup interactions.

**Requirement** Cadence Atlas shall return only matching studies within the caller's authorized scope.

**Authority** Coordinator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Find studies
  Scenario: Authorized outcome
    Given a permitted coordinator in the selected scope
    When the actor attempts to query Cedar alongside a matching restricted study
    Then only Cedar contributes rows and counts

  Scenario: Boundary condition
    Given the requested scope is outside the coordinator's grant
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-706 Assign study roles

**Origin** [OBSERVED] · Role, roster and notice interactions.

**Requirement** Cadence Atlas shall allow at most one membership for a staff identity, study and role.

**Authority** Study administrator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Assign study roles
  Scenario: Authorized outcome
    Given a permitted study administrator in the selected scope
    When the actor attempts to assign an eligible coordinator to Cedar
    Then one membership grants the selected role in Cedar

  Scenario: Boundary condition
    Given the same membership already exists under a distinct operation
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-707 Assign roster duty

**Origin** [OBSERVED] · Role, roster and notice interactions.

**Requirement** Cadence Atlas shall record the selected eligible staff member against a valid duty interval.

**Authority** Roster coordinator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

A duty interval is half-open. Collision warnings and blocking policy are independently configured.

```gherkin
Feature: Assign roster duty
  Scenario: Authorized outcome
    Given a permitted roster coordinator in the selected scope
    When the actor attempts to allocate a vacant duty from 09:00 to 10:00
    Then the interval identifies the selected assignee

  Scenario: Boundary condition
    Given the end is at or before the start
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-708 Claim roster duty

**Origin** [OBSERVED] · Role, roster and notice interactions.

**Requirement** Cadence Atlas shall award an open duty to at most one eligible claimant.

**Authority** Staff member requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Claim roster duty
  Scenario: Authorized outcome
    Given a permitted staff member in the selected scope
    When the actor attempts to submit two competing eligible claims
    Then one claimant becomes assignee and the other receives a conflict

  Scenario: Boundary condition
    Given the claimant fails the duty eligibility rule
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-709 Inspect roster conflicts

**Origin** [OBSERVED] · Role, roster and notice interactions.

**Requirement** Cadence Atlas shall identify conflicting authorized assignments by their interval and subject.

**Authority** Roster coordinator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Inspect roster conflicts
  Scenario: Authorized outcome
    Given a permitted roster coordinator in the selected scope
    When the actor attempts to inspect two overlapping duties for the same staff member
    Then the overlap is visible to the permitted coordinator

  Scenario: Boundary condition
    Given the roster belongs to an unauthorized study
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-710 Notify duty assignee

**Origin** [OBSERVED] · Role, roster and notice interactions.

**Requirement** Cadence Atlas shall address a committed assignment notice to its eligible assignee.

**Authority** Roster coordinator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Related contract or decision · ATLA-WF-701.

```gherkin
Feature: Notify duty assignee
  Scenario: Authorized outcome
    Given a permitted roster coordinator in the selected scope
    When the actor attempts to request notification for a saved assignment
    Then one logical notice is queued for the selected assignee

  Scenario: Boundary condition
    Given the assignment is absent or recipient eligibility has been revoked
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```
