# Schedule of activities

The scenarios specify checks for an independent implementation. Observed origin refers to static evidence for the capability. Alternative, invalid-input and denied-access scenarios are verification conditions, with evidence gaps listed in the ambiguity register.

## BLUE-FEAT-744 Classify visit occurrence

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall display the saved occurrence classification on the visit for an authorized request to add a scheduled visit in an editable study.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-744 Classify visit occurrence
  Scenario: Complete the authorized operation
    Given an editable study with visit planning enabled
    When the authorized actor requests to add a scheduled visit
    Then the visit is listed as scheduled

  Scenario: Exercise an alternative
    Given an editable study with visit planning enabled
    When the authorized actor attempts to add an unscheduled occurrence
    Then it carries no planned timing offset

  Scenario: Check the invalid or restricted condition
    Given the study is locked
    When the actor attempts to add a scheduled visit
    Then no occurrence is added

  Scenario: Deny an unauthorized operation
    Given an editable study with visit planning enabled
    And the actor lacks permission for the operation on the target
    When the actor attempts to add a scheduled visit
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-745 Set a global time origin

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall show zero offset for the designated global timing origin for an authorized request to designate the baseline as the global anchor.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-745 Set a global time origin
  Scenario: Complete the authorized operation
    Given an editable schedule without a global anchor
    When the authorized actor requests to designate the baseline as the global anchor
    Then baseline timing is zero

  Scenario: Exercise an alternative
    Given the schedule has a global origin and a planned visit before it
    When the authorized actor attempts to inspect a planned visit before baseline
    Then its offset can be negative

  Scenario: Check the invalid or restricted condition
    Given attempt to edit the anchor in a locked study
    When the actor attempts to designate the baseline as the global anchor
    Then the published anchor is unchanged

  Scenario: Deny an unauthorized operation
    Given an editable schedule without a global anchor
    And the actor lacks permission for the operation on the target
    When the actor attempts to designate the baseline as the global anchor
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-746 Apply one study timing unit

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall represent a valid visit offset in the selected study timing unit.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-746 Apply one study timing unit
  Scenario: Complete the authorized operation
    Given an editable schedule with days selected as the timing unit
    When the authorized actor requests to add an offset of 14
    Then the offset is represented as 14 days

  Scenario: Exercise an alternative
    Given an editable schedule with days selected as the timing unit
    When the authorized actor attempts to inspect another scheduled visit
    Then its timing uses the same study unit

  Scenario: Check the invalid or restricted condition
    Given the actor can only read the study
    When the actor attempts to add an offset of 14
    Then the unit is unchanged
```

## BLUE-FEAT-747 Anchor a visit to another visit

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall resolve an anchored visit's offset by adding the signed relative offset to the reference visit's offset in the common study unit.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-747 Anchor a visit to another visit
  Scenario: Complete the authorized operation
    Given a baseline at day 0 and a reference visit at day 14
    When the authorized actor requests to schedule a follow-up three days after the reference
    Then the follow-up resolves to day 17

  Scenario: Exercise an alternative
    Given a baseline at day 0 and a reference visit at day 14
    When the authorized actor attempts to use a negative two-day offset on a separate visit
    Then that visit resolves to day 12

  Scenario: Check the invalid or restricted condition
    Given the study is locked
    When the actor attempts to schedule a follow-up three days after the reference
    Then no reference timing changes

  Scenario: Deny an unauthorized operation
    Given a baseline at day 0 and a reference visit at day 14
    And the actor lacks permission for the operation on the target
    When the actor attempts to schedule a follow-up three days after the reference
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-748 Specify visit windows

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall display the saved timing window on the scheduled visit for an authorized request to save its permitted window.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-748 Specify visit windows
  Scenario: Complete the authorized operation
    Given an editable schedule and a planned visit
    When the authorized actor requests to save its permitted window
    Then the planned occurrence displays the saved bounds or offsets

  Scenario: Exercise an alternative
    Given a readable scheduled visit without optional window bounds
    When the authorized actor attempts to read a visit with no optional window defined
    Then the window is distinguishable from a specified one

  Scenario: Check the invalid or restricted condition
    Given the study is locked
    When the actor attempts to save its permitted window
    Then the saved window is unchanged

  Scenario: Deny an unauthorized operation
    Given an editable schedule and a planned visit
    And the actor lacks permission for the operation on the target
    When the actor attempts to save its permitted window
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-749 Specify repeating visits

[INFERRED: Medium] Static evidence includes the visit guide, activity schedule guide and schedule assertions. The series start is evidenced. Expansion, timing and assignment cardinality beyond covered cases remain open under BLUE-AMB-705.

The design service shall display the saved start timing for the repeating series for an authorized request to save the series in an editable schedule.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-749 Specify repeating visits
  Scenario: Complete the authorized operation
    Given an editable schedule with a valid repeating series definition
    When the authorized actor requests to save the series
    Then the schedule shows the series start timing

  Scenario: Exercise an alternative
    Given an editable schedule with a valid repeating series definition
    When the authorized actor attempts to inspect the series relative to its selected anchor
    Then the declared start is relative to that anchor

  Scenario: Check the invalid or restricted condition
    Given the actor lacks study write authority
    When the actor attempts to save the series
    Then no series is saved
```

## BLUE-FEAT-750 Assign an activity to a visit

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall increase the logical assignment count by one when an authorized designer adds an eligible unassigned activity and visit pair.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

[OBSERVED] Structured design examples retain occurrence identity independently of the reusable activity. When two visits reference one activity revision, inspection and exchange retain two occurrence identities and one shared activity reference. A dangling visit reference identifies the affected occurrence during validation.

```gherkin
Feature: BLUE-FEAT-750 Assign an activity to a visit
  Scenario: Complete the authorized operation
    Given an editable schedule and an eligible activity and visit with no assignment
    When the authorized actor requests to add the assignment
    Then the returned assignment count increases by one

  Scenario: Exercise an alternative
    Given an editable schedule with a newly saved assignment
    When the authorized actor attempts to remove that assignment
    Then the count returns to its initial value

  Scenario: Check the invalid or restricted condition
    Given the selected activity does not exist
    When the actor attempts to add the assignment
    Then no assignment to that activity exists

  Scenario: Deny an unauthorized operation
    Given an editable schedule and an eligible activity and visit with no assignment
    And the actor lacks permission for the operation on the target
    When the actor attempts to add the assignment
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged

  Scenario: Preserve distinct occurrences of one activity
    Given two authorized visits reference the same activity revision
    When an authorized consumer inspects the schedule
    Then it contains two distinct occurrence identities with one shared activity revision
```

## BLUE-FEAT-751 Edit activity assignments in bulk

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall change the logical assignment count by the number of distinct valid additions less the number of distinct existing removals for an authorized all-valid batch.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-751 Edit activity assignments in bulk
  Scenario: Complete the authorized operation
    Given an editable schedule and two valid unused activity and visit pairs
    When the authorized actor requests to add both pairs in one request
    Then the returned assignment count increases by two

  Scenario: Exercise an alternative
    Given an editable schedule with two previously saved distinct assignments
    When the authorized actor attempts to remove both pairs in one valid request
    Then the count returns to its initial value

  Scenario: Check the invalid or restricted condition
    Given the actor lacks study write authority
    When the actor attempts to add both pairs in one request
    Then neither pair is changed
```

## BLUE-FEAT-752 Group schedule rows

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall display the scheduled activities under their assigned groups for an authorized request to view the grouped schedule.

**Authority and scope.** Designer, reviewer. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-752 Group schedule rows
  Scenario: Complete the authorized operation
    Given a readable design containing categorized activities
    When the authorized actor requests to view the grouped schedule
    Then the activities are presented under their respective groups

  Scenario: Exercise an alternative
    Given a readable design containing categorized activities
    When the authorized actor attempts to inspect a group with two activities
    Then both activities are visible in the group

  Scenario: Check the invalid or restricted condition
    Given the actor lacks access to the study
    When the actor attempts to view the grouped schedule
    Then no grouped rows are exposed
```

## BLUE-FEAT-753 Annotate the schedule

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall show a reference to the saved footnote in the schedule for an authorized request to add an explanatory footnote.

**Authority and scope.** Designer, reviewer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-753 Annotate the schedule
  Scenario: Complete the authorized operation
    Given an editable schedule and an eligible annotation target
    When the authorized actor requests to add an explanatory footnote
    Then the schedule references the corresponding footnote

  Scenario: Exercise an alternative
    Given a readable schedule with a saved footnote
    When the authorized actor attempts to inspect the annotated item in the preview
    Then the explanatory text can be located

  Scenario: Check the invalid or restricted condition
    Given the study is locked
    When the actor attempts to add an explanatory footnote
    Then no footnote is added

  Scenario: Deny an unauthorized operation
    Given an editable schedule and an eligible annotation target
    And the actor lacks permission for the operation on the target
    When the actor attempts to add an explanatory footnote
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-754 Preview protocol schedule

[OBSERVED] Static evidence includes the visit guide, activity schedule guide and schedule assertions.

The design service shall include the visits and activity assignments of the selected view in the protocol preview for an authorized request to open the protocol schedule preview for a readable study.

**Authority and scope.** Designer, reviewer. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-754 Preview protocol schedule
  Scenario: Complete the authorized operation
    Given a readable study with visits and activity assignments
    When the authorized actor requests to open the protocol schedule preview
    Then the projection shows the applicable visits and assignments

  Scenario: Exercise an alternative
    Given a readable study with visits and activity assignments
    When the authorized actor attempts to open a prior supported study version
    Then its preview uses that version's schedule

  Scenario: Check the invalid or restricted condition
    Given the actor lacks access to the study
    When the actor attempts to open the protocol schedule preview
    Then no schedule preview is exposed
```
