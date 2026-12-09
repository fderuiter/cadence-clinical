# Assignments

Apply the authority and disclosure controls in BEAC-NFR-701. Mutations use scoped operation identities and record applicable outcomes under BEAC-NFR-705. See the workflow and ambiguity registers for decision-dependent behavior.

## BEAC-FEAT-728 Assignment availability

[OBSERVED] Evidence basis is assignment and calendar interactions. Actor and authority context is Participant.

Given an eligible membership and an occurrence whose window is open, Beacon shall expose the open occurrence as available to start when the participant checks work.

```gherkin
Feature: Assignment availability
  Scenario: Authorized outcome
    Given an eligible membership and an occurrence whose window is open
    When the participant checks work
    Then Beacon exposes that occurrence as available to start
  Scenario: Boundary outcome
    Given the window has yet to open
    When Beacon evaluates the operation or its status
    Then the occurrence cannot be started
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-729 Reference-based recurring assignments

[INFERRED: Medium] Evidence basis is assignment and calendar interactions. Actor and authority context is Participant.

Given a configured recurring protocol and an authorized membership reference, Beacon shall expose each occurrence derived from the membership reference and recurring protocol with independent progress when Beacon resolves the participant schedule.

```gherkin
Feature: Reference-based recurring assignments
  Scenario: Authorized outcome
    Given a configured recurring protocol and an authorized membership reference
    When Beacon resolves the participant schedule
    Then each derived occurrence has independent progress
  Scenario: Boundary outcome
    Given two occurrences share a questionnaire revision on the same day
    When Beacon evaluates the operation or its status
    Then completion of either leaves the other occurrence unaffected
  Scenario: Additional boundary
    Given the authoritative enrollment reference is missing
    When Beacon resolves a reference-based schedule
    Then Beacon shows no assignment based on a substituted reference
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-730 Service-backed assignments

[OBSERVED] Evidence basis is assignment and calendar interactions. Actor and authority context is Participant.

Given the study delegates schedule authority to an assignment service, Beacon shall show the assignment authority's result for that membership when the participant refreshes the schedule.

```gherkin
Feature: Service-backed assignments
  Scenario: Authorized outcome
    Given the study delegates schedule authority to an assignment service
    When the participant refreshes the schedule
    Then Beacon displays the assignments returned for the membership
  Scenario: Boundary outcome
    Given the authority successfully returns no assignments
    When Beacon evaluates the operation or its status
    Then the fresh schedule is empty
  Scenario: Additional boundary
    Given the assignment provider returns a refresh error
    When the participant refreshes the task list
    Then Beacon does not label the schedule as freshly empty
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-731 Calendar window visibility

[OBSERVED] Evidence basis is assignment and calendar interactions. Actor and authority context is Participant.

Given an assignment overlaps two civil days in the displayed zone, Beacon shall include the assignment on each overlapping calendar day when the participant opens either day.

```gherkin
Feature: Calendar window visibility
  Scenario: Authorized outcome
    Given an assignment overlaps two civil days in the displayed zone
    When the participant opens either day
    Then that day's view includes the assignment
  Scenario: Boundary outcome
    Given the assignment ends exactly at the next day's start under half-open policy
    When Beacon evaluates the operation or its status
    Then the next day's view excludes it
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-732 Triggered and on-demand work

[OBSERVED] Evidence basis is assignment and calendar interactions. Actor and authority context is Participant.

Given the study enables a nonrecurring instrument and the membership is eligible, Beacon shall make the designated eligible instrument available when the authorized trigger occurs or the participant selects enabled on-demand work.

```gherkin
Feature: Triggered and on-demand work
  Scenario: Authorized outcome
    Given the study enables a nonrecurring instrument and the membership is eligible
    When the authorized trigger occurs or the participant selects enabled on-demand work
    Then Beacon makes the designated instrument available
  Scenario: Boundary outcome
    Given the study disables that work
    When Beacon evaluates the operation or its status
    Then the instrument cannot be opened through that path
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-733 Offset change reconciliation

[INFERRED: Medium] Evidence basis is assignment and calendar interactions. Actor and authority context is Participant.

Given a study-authorized schedule is displayed and the source offset changes, Beacon shall refresh time presentation and reevaluate reminder timing under the selected policy when the participant refreshes the schedule.

```gherkin
Feature: Offset change reconciliation
  Scenario: Authorized outcome
    Given a study-authorized schedule is displayed and the source offset changes
    When the participant refreshes the schedule
    Then Beacon refreshes time presentation and reevaluates reminder timing under the chosen policy
  Scenario: Boundary outcome
    Given an existing occurrence is still assigned
    When Beacon evaluates the operation or its status
    Then the refresh preserves its identity and progress
  Scenario: Additional boundary
    Given an earlier reminder is pending for an expired assignment
    When the schedule refreshes after an offset change
    Then the stale reminder is suppressed and the assignment identity is unchanged
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-734 Scoped cached schedule

[OBSERVED] Evidence basis is assignment and calendar interactions. Actor and authority context is Participant.

Given authorized cached tasks exist within the allowed age and refresh is unavailable, Beacon shall show eligible cached tasks labeled as stale when the participant opens tasks offline.

```gherkin
Feature: Scoped cached schedule
  Scenario: Authorized outcome
    Given authorized cached tasks exist within the allowed age and refresh is unavailable
    When the participant opens tasks offline
    Then Beacon identifies the cached schedule as stale
  Scenario: Boundary outcome
    Given a fresh authoritative schedule is empty
    When Beacon evaluates the operation or its status
    Then Beacon shows the fresh empty result
  Scenario: Additional boundary
    Given a different membership signs in during a service outage
    When the participant opens the offline schedule
    Then no tasks from the prior membership appear
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-735 Missed occurrence

[OBSERVED] Evidence basis is assignment and calendar interactions. Actor and authority context is Participant.

Given an occurrence closes with no recognized completion or unresolved eligible submission, Beacon shall show the occurrence as missed when the participant refreshes study progress.

```gherkin
Feature: Missed occurrence
  Scenario: Authorized outcome
    Given an occurrence closes with no recognized completion or unresolved eligible submission
    When the participant refreshes study progress
    Then Beacon shows the occurrence as missed
  Scenario: Boundary outcome
    Given a completion was already recognized
    When Beacon evaluates the operation or its status
    Then the occurrence remains completed
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

