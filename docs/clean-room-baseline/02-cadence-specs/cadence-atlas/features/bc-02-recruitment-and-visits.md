# Recruitment and visits

The scope, authority, consistency and audit rules in the [interaction contract](../04-workflows-and-contracts.md) apply to each feature.

## ATLA-FEAT-711 Find screening candidates

**Origin** [OBSERVED] · Screening and recruitment transitions with ICH E6 and ALCOA+ for corrections.

**Requirement** Cadence Atlas shall return authorized candidates matching the supplied lookup criteria.

**Authority** Recruiter requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Find screening candidates
  Scenario: Authorized outcome
    Given a permitted recruiter in the selected scope
    When the actor attempts to search for an eligible synthetic candidate
    Then the response contains the matching permitted candidate

  Scenario: Boundary condition
    Given the query scope is inaccessible
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-712 Record screening answer

**Origin** [OBSERVED] · Screening and recruitment transitions with ICH E6 and ALCOA+ for corrections.

**Requirement** Cadence Atlas shall accept a screening answer only if it satisfies the applicable item type and constraints.

**Authority** Recruiter requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Record screening answer
  Scenario: Authorized outcome
    Given a permitted recruiter in the selected scope
    When the actor attempts to submit a permitted coded answer for Cedar
    Then the candidate's Cedar screening record shows the answer

  Scenario: Boundary condition
    Given the answer has the wrong type or the item is inapplicable
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-713 Associate candidate with study

**Origin** [OBSERVED] · Screening and recruitment transitions with ICH E6 and ALCOA+ for corrections.

**Requirement** Cadence Atlas shall create participation only with valid study-local references.

**Authority** Recruiter requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Associate candidate with study
  Scenario: Authorized outcome
    Given a permitted recruiter in the selected scope
    When the actor attempts to associate an eligible candidate with Cedar and its group
    Then the candidate has a Cedar participation record

  Scenario: Boundary condition
    Given the selected group belongs to another study
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-714 Advance recruitment state

**Origin** [OBSERVED] · Screening and recruitment transitions with ICH E6 and ALCOA+ for corrections.

**Requirement** Cadence Atlas shall accept a recruitment transition only when both the successor and its required decision reason satisfy policy.

**Authority** Recruiter requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Keep the decision instant, actor, predecessor, successor and required rationale. Corrections use ATLA-FEAT-716.

```gherkin
Feature: Advance recruitment state
  Scenario: Authorized outcome
    Given a permitted recruiter in the selected scope
    When the actor attempts to record a permitted decision with its required reason
    Then history identifies the new state, actor and reason

  Scenario: Boundary condition
    Given the edge is prohibited or a required reason is absent
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-715 Read recruitment history

**Origin** [OBSERVED] · Screening and recruitment transitions with ICH E6 and ALCOA+ for corrections.

**Requirement** Cadence Atlas shall return the authorized ordered decisions for a participation.

**Authority** Monitor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Read recruitment history
  Scenario: Authorized outcome
    Given a permitted monitor in the selected scope
    When the actor attempts to open history after two decisions
    Then both permitted entries are returned in decision order

  Scenario: Boundary condition
    Given the requested participation is outside the grant
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-716 Correct recruitment decision

**Origin** [RECOMMENDED STANDARD] · Screening and recruitment transitions with ICH E6 and ALCOA+ for corrections. Candidate conditions require deployment verification.

**Requirement** Cadence Atlas shall preserve the prior decision when committing an authorized correction.

**Authority** Recruitment supervisor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Correct recruitment decision
  Scenario: Authorized outcome
    Given a permitted recruitment supervisor in the selected scope
    When the actor attempts to correct a synthetic enrollment with a reason
    Then history includes the original decision and an attributable correction

  Scenario: Boundary condition
    Given the correction edge is disallowed or its expected decision is stale
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-717 Maintain visit definitions

**Origin** [OBSERVED] · Scheduling interactions and interval guards.

**Requirement** Cadence Atlas shall save a valid visit definition within its owning study.

**Authority** Scheduler requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Maintain visit definitions
  Scenario: Authorized outcome
    Given a permitted scheduler in the selected scope
    When the actor attempts to save a definition with a permitted timing rule
    Then the definition is available in Cedar

  Scenario: Boundary condition
    Given the referenced group belongs to another study
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-718 Validate fixed visit windows

**Origin** [OBSERVED] · Scheduling interactions and interval guards.

**Requirement** Cadence Atlas shall require a fixed window end later than its start.

**Authority** Scheduler requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Validate fixed visit windows
  Scenario: Authorized outcome
    Given a permitted scheduler in the selected scope
    When the actor attempts to save a window from 09:00 to 10:00
    Then the saved interval retains both endpoints

  Scenario: Boundary condition
    Given both endpoints are 09:00
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-719 Resolve relative visit windows

**Origin** [OBSERVED] · Scheduling interactions and interval guards.

**Requirement** Cadence Atlas shall resolve a participant-relative window from the policy-selected anchor and offset with a positive duration.

**Authority** Scheduler requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

For resolved anchor \(a\), signed offset \(o\) and positive duration \(d\), use \(s=a+o, e=s+d\) under the selected calendar and timezone rules.

Related contract or decision · ATLA-WF-703.

```gherkin
Feature: Resolve relative visit windows
  Scenario: Authorized outcome
    Given a permitted scheduler in the selected scope
    When the actor attempts to apply a one-hour offset and a 30-minute duration to 09:00
    Then the resolved window is 10:00 to 10:30

  Scenario: Boundary condition
    Given the anchor cannot be resolved or duration is nonpositive
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-720 Inspect visit conflicts

**Origin** [OBSERVED] · Scheduling interactions and interval guards.

**Requirement** Cadence Atlas shall identify overlapping assignments for a configured conflict subject in the authorized schedule.

**Authority** Scheduler requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Inspect visit conflicts
  Scenario: Authorized outcome
    Given a permitted scheduler in the selected scope
    When the actor attempts to inspect overlapping appointments for one participant
    Then the response identifies the conflicting appointments

  Scenario: Boundary condition
    Given the requested schedule is outside the caller's grant
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-721 Revise visit schedule

**Origin** [OBSERVED] · Scheduling interactions and interval guards.

**Requirement** Cadence Atlas shall accept a schedule revision only against its current revision and study-local visit definition.

**Authority** Scheduler requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Revise visit schedule
  Scenario: Authorized outcome
    Given a permitted scheduler in the selected scope
    When the actor attempts to reschedule a Cedar visit with the current revision token
    Then the new appointment is returned and the original revision remains traceable

  Scenario: Boundary condition
    Given the revision is stale or the visit definition belongs to another study
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-722 Export visit schedule

**Origin** [OBSERVED] · Scheduling interactions and interval guards.

**Requirement** Cadence Atlas shall return an authorized projection of the selected schedule.

**Authority** Scheduler requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Export visit schedule
  Scenario: Authorized outcome
    Given a permitted scheduler in the selected scope
    When the actor attempts to request a schedule for Cedar and select the permitted date fields
    Then the output contains the selected permitted appointments and fields

  Scenario: Boundary condition
    Given the caller has schedule read access but lacks export authority
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-723 Report recruitment totals

**Origin** [OBSERVED] · Operational reporting and disclosure surfaces.

**Requirement** Cadence Atlas shall compute recruitment totals for the authorized scope from one explicit cutoff and counting policy.

**Authority** Monitor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Related contract or decision · ATLA-AMB-702.

```gherkin
Feature: Report recruitment totals
  Scenario: Authorized outcome
    Given a permitted monitor in the selected scope
    When the actor attempts to request a Cedar report at a fixed cutoff
    Then all totals use that cutoff and policy

  Scenario: Boundary condition
    Given the requested scope is forbidden or no counting policy is defined
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-724 Export recruitment report

**Origin** [OBSERVED] · Operational reporting and disclosure surfaces.

**Requirement** Cadence Atlas shall omit disabled and unauthorized fields from operational recruitment export.

**Authority** Monitor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Export recruitment report
  Scenario: Authorized outcome
    Given a permitted monitor in the selected scope
    When the actor attempts to export a report with a sensitive field disabled
    Then the file retains permitted selected fields and excludes the disabled field

  Scenario: Boundary condition
    Given export permission was revoked before pickup
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```
