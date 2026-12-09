# Communications

Apply the authority and disclosure controls in BEAC-NFR-701. Mutations use scoped operation identities and record applicable outcomes under BEAC-NFR-705. See the workflow and ambiguity registers for decision-dependent behavior.

## BEAC-FEAT-750 Scheduled invitation dispatch

[INFERRED: Medium] Evidence basis is dispatch and reminder interactions. Actor and authority context is Enrollment staff and scheduler.

Given a valid invitation is queued for an authorized recipient and due time, Beacon shall request a delivery attempt for the intended recipient when its dispatch becomes due.

```gherkin
Feature: Scheduled invitation dispatch
  Scenario: Authorized outcome
    Given a valid invitation is queued for an authorized recipient and due time
    When its dispatch becomes due
    Then Beacon requests an attempt for that recipient
  Scenario: Boundary outcome
    Given the invitation became invalid before dispatch
    When Beacon evaluates the operation or its status
    Then the attempt is suppressed
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-751 Invitation resend

[OBSERVED] Evidence basis is dispatch and reminder interactions. Actor and authority context is Enrollment staff.

Given staff have resend authority and the invitation is still eligible, Beacon shall request a distinct delivery attempt for the authorized resend when the staff member requests a resend.

```gherkin
Feature: Invitation resend
  Scenario: Authorized outcome
    Given staff have resend authority and the invitation is still eligible
    When the staff member requests a resend
    Then Beacon requests a distinct delivery attempt
  Scenario: Boundary outcome
    Given the staff operation is replayed after loss of acknowledgement
    When Beacon evaluates the operation or its status
    Then the same operation does not create a second resend
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-752 Study announcements

[INFERRED: Medium] Evidence basis is dispatch and reminder interactions. Actor and authority context is Study staff.

Given staff hold send authority and select a permitted study audience, Beacon shall request delivery to the authorized study audience when the staff member dispatches the announcement.

```gherkin
Feature: Study announcements
  Scenario: Authorized outcome
    Given staff hold send authority and select a permitted study audience
    When the staff member dispatches the announcement
    Then Beacon submits delivery for the scoped audience
  Scenario: Boundary outcome
    Given the selection includes unauthorized recipients
    When Beacon evaluates the operation or its status
    Then no message is delivered to those recipients
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-753 Assignment reminder

[OBSERVED] Evidence basis is dispatch and reminder interactions. Actor and authority context is Participant and scheduler.

Given reminders are enabled and an eligible assigned occurrence is due for a reminder, Beacon shall request a reminder attempt for the due occurrence when the configured reminder time arrives.

```gherkin
Feature: Assignment reminder
  Scenario: Authorized outcome
    Given reminders are enabled and an eligible assigned occurrence is due for a reminder
    When the configured reminder time arrives
    Then Beacon requests a reminder for that occurrence
  Scenario: Boundary outcome
    Given the assignment is ineligible at dispatch
    When Beacon evaluates the operation or its status
    Then Beacon suppresses the reminder
  Scenario: Additional boundary
    Given the participant misses an otherwise valid reminder
    When the participant opens the eligible assignment
    Then reminder delivery status has no effect on assignment eligibility
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-754 Reminder authority selection

[OBSERVED] Evidence basis is dispatch and reminder interactions. Actor and authority context is Scheduler.

Given the study selects a reminder source for eligible assignments, Beacon shall use the configured reminder source when Beacon resolves due reminders.

```gherkin
Feature: Reminder authority selection
  Scenario: Authorized outcome
    Given the study selects a reminder source for eligible assignments
    When Beacon resolves due reminders
    Then Beacon uses that configured source
  Scenario: Boundary outcome
    Given the configured source is unavailable
    When Beacon evaluates the operation or its status
    Then an unapproved source does not silently take over
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

