# Reusable design definitions

The scenarios specify checks for an independent implementation. Observed origin refers to static evidence for the capability. Alternative, invalid-input and denied-access scenarios are verification conditions, with evidence gaps listed in the ambiguity register.

## BLUE-FEAT-732 Browse reusable definitions

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall distinguish the available reusable definitions in the authorized library view for an authorized request to browse the library in an accessible library.

**Authority and scope.** Standards steward, designer. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-732 Browse reusable definitions
  Scenario: Complete the authorized operation
    Given an accessible library with approved definitions
    When the authorized actor requests to browse the library
    Then the available definitions can be distinguished

  Scenario: Exercise an alternative
    Given an accessible library with approved definitions
    When the authorized actor attempts to select a definition of another category
    Then its category remains visible

  Scenario: Check the invalid or restricted condition
    Given the actor lacks library read access
    When the actor attempts to browse the library
    Then no protected definitions are exposed
```

## BLUE-FEAT-733 Select a syntax template

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall show the selected wording template on the editable study entry for an authorized request to select the template for study wording.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-733 Select a syntax template
  Scenario: Complete the authorized operation
    Given an editable study and an available template
    When the authorized actor requests to select the template for study wording
    Then the study entry reflects the selected template

  Scenario: Exercise an alternative
    Given an editable study and an available template
    When the authorized actor attempts to use another eligible template
    Then the wording reflects that selection

  Scenario: Check the invalid or restricted condition
    Given the actor can only read the study
    When the actor attempts to select the template for study wording
    Then no template is adopted
```

## BLUE-FEAT-734 Define activity grouping

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall display the activity under the assigned library grouping for an authorized request to add an activity under a valid grouping.

**Authority and scope.** Standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-734 Define activity grouping
  Scenario: Complete the authorized operation
    Given an editable library and a valid grouping hierarchy
    When the authorized actor requests to add an activity under a valid grouping
    Then the activity is displayed with that grouping

  Scenario: Exercise an alternative
    Given an editable library and a valid grouping hierarchy
    When the authorized actor attempts to inspect a second valid group
    Then its membership is distinguishable

  Scenario: Check the invalid or restricted condition
    Given a nonexistent group is supplied
    When the actor attempts to add an activity under a valid grouping
    Then no activity is created under that reference

  Scenario: Deny an unauthorized operation
    Given an editable library and a valid grouping hierarchy
    And the actor lacks permission for the operation on the target
    When the actor attempts to add an activity under a valid grouping
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-735 Create an activity definition

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall make the saved draft activity definition retrievable for an authorized request to save the definition.

**Authority and scope.** Standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-735 Create an activity definition
  Scenario: Complete the authorized operation
    Given an editable library and a valid unused activity name
    When the authorized actor requests to save the definition
    Then the draft activity can be retrieved

  Scenario: Exercise an alternative
    Given an editable library with one draft activity already present
    When the authorized actor attempts to create a second activity with a distinct name
    Then the definitions are distinguishable

  Scenario: Check the invalid or restricted condition
    Given the submitted name duplicates an existing activity where uniqueness is enforced
    When the actor attempts to save the definition
    Then no duplicate activity is created

  Scenario: Deny an unauthorized operation
    Given an editable library and a valid unused activity name
    And the actor lacks permission for the operation on the target
    When the actor attempts to save the definition
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-736 Define an activity instance

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall associate the new collection instance with its parent activity definition for an authorized request to create an instance describing its implementation for collection.

**Authority and scope.** Standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-736 Define an activity instance
  Scenario: Complete the authorized operation
    Given an editable library and an eligible activity
    When the authorized actor requests to create an instance describing its implementation for collection
    Then the instance is associated with the activity

  Scenario: Exercise an alternative
    Given an editable library and an eligible activity
    When the authorized actor attempts to inspect two instances for that activity
    Then each instance can be distinguished

  Scenario: Check the invalid or restricted condition
    Given the actor lacks library write authority
    When the actor attempts to create an instance describing its implementation for collection
    Then no instance is added
```

## BLUE-FEAT-737 Maintain activity instructions

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall display the revised instructions on the editable definition for an authorized request to revise the instructions on an editable definition.

**Authority and scope.** Standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-737 Maintain activity instructions
  Scenario: Complete the authorized operation
    Given an editable definition with procedural instructions
    When the authorized actor requests to revise the instructions
    Then the editable definition shows the revised instructions

  Scenario: Exercise an alternative
    Given an editable definition with procedural instructions
    When the authorized actor attempts to inspect a distinct activity
    Then its instructions are unaffected

  Scenario: Check the invalid or restricted condition
    Given the actor has read-only library access
    When the actor attempts to revise the instructions
    Then the instructions are unchanged
```

## BLUE-FEAT-738 Approve a library draft

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall make the approved definition revision available in the library for an authorized request to approve the draft.

**Authority and scope.** Standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-738 Approve a library draft
  Scenario: Complete the authorized operation
    Given a valid draft definition and an authorized steward
    When the authorized actor requests to approve the draft
    Then the approved definition is available in the library

  Scenario: Exercise an alternative
    Given an approved revision has just been created from the draft
    When the authorized actor attempts to inspect the approved revision
    Then its status is distinguishable from draft

  Scenario: Check the invalid or restricted condition
    Given approval is requested for an already approved revision
    When the actor attempts to approve the draft
    Then no second approval transition occurs

  Scenario: Deny an unauthorized operation
    Given a valid draft definition and an authorized steward
    And the actor lacks permission for the operation on the target
    When the actor attempts to approve the draft
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-739 Retire a library definition

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall display the selected definition as retired for an authorized request to retire it.

**Authority and scope.** Standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-739 Retire a library definition
  Scenario: Complete the authorized operation
    Given an approved definition eligible for retirement
    When the authorized actor requests to retire it
    Then its retired status can be identified

  Scenario: Exercise an alternative
    Given an approved definition eligible for retirement
    When the authorized actor attempts to inspect a separate approved definition
    Then the other definition retains its status

  Scenario: Check the invalid or restricted condition
    Given the actor lacks library write authority
    When the actor attempts to retire it
    Then the definition remains approved
```

## BLUE-FEAT-740 Request a study activity

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall display the provisional study activity in the requested state for an authorized request to add a placeholder request.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-740 Request a study activity
  Scenario: Complete the authorized operation
    Given an editable study requiring a definition absent from the library
    When the authorized actor requests to add a placeholder request
    Then the study shows the placeholder as requested

  Scenario: Exercise an alternative
    Given an editable study with an unsubmitted placeholder request
    When the authorized actor attempts to edit the unsubmitted request
    Then its proposed details change

  Scenario: Check the invalid or restricted condition
    Given the requested activity already exists in the library
    When the actor attempts to add a placeholder request
    Then a duplicate request is not submitted

  Scenario: Deny an unauthorized operation
    Given an editable study requiring a definition absent from the library
    And the actor lacks permission for the operation on the target
    When the actor attempts to add a placeholder request
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-741 Submit an activity request

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall display the eligible activity request in the submitted state for an authorized request to submit the request for stewardship.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-741 Submit an activity request
  Scenario: Complete the authorized operation
    Given a valid unsubmitted study activity request
    When the authorized actor requests to submit the request for stewardship
    Then the request enters the submitted lifecycle

  Scenario: Exercise an alternative
    Given a study with a submitted request
    When the authorized actor attempts to inspect the submitted request
    Then its submitted details remain available

  Scenario: Check the invalid or restricted condition
    Given attempt to edit a submitted request through the draft operation
    When the actor attempts to submit the request for stewardship
    Then the submitted details are unchanged

  Scenario: Deny an unauthorized operation
    Given a valid unsubmitted study activity request
    And the actor lacks permission for the operation on the target
    When the actor attempts to submit the request for stewardship
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-742 Adopt a revised reusable definition

[INFERRED: Medium] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions. Version acceptance is evidenced for selected study definitions. The rule across definition kinds and retired revisions is open under BLUE-AMB-702.

The design service shall show the accepted definition revision on the study selection for an authorized request to accept the newer revision.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-742 Adopt a revised reusable definition
  Scenario: Complete the authorized operation
    Given an editable study using an earlier definition and an eligible newer revision
    When the authorized actor requests to accept the newer revision
    Then the study selection reflects the accepted revision

  Scenario: Exercise an alternative
    Given an editable study using an earlier definition and an eligible newer revision
    When the authorized actor attempts to inspect the study before explicit acceptance
    Then the earlier selection remains identifiable

  Scenario: Check the invalid or restricted condition
    Given the actor lacks study write authority
    When the actor attempts to accept the newer revision
    Then the study selection remains unchanged
```

## BLUE-FEAT-743 Inspect library revision history

[OBSERVED] Static evidence includes the library and activity guides, lifecycle scenarios and negative assertions.

The design service shall distinguish accessible revisions of the definition when an authorized steward queries the definition history.

**Authority and scope.** Standards steward. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-743 Inspect library revision history
  Scenario: Complete the authorized operation
    Given a definition with multiple readable revisions
    When the authorized actor requests to inspect library history
    Then the revisions can be distinguished

  Scenario: Exercise an alternative
    Given a definition with multiple readable revisions
    When the authorized actor attempts to read an earlier revision where available
    Then the prior content is identifiable

  Scenario: Check the invalid or restricted condition
    Given the actor lacks history read access
    When the actor attempts to inspect library history
    Then no library history is exposed
```

## BLUE-FEAT-765 Resolve biomedical concept references

[OBSERVED] Structured design references show distinct activities sharing a concept. 

**Actor and inputs** · Study designer with study permission supplies two activities referring to the same concept revision.

**Requirement** · The study metadata service shall preserve the shared concept identity across both references for the authorized request.

**Outcome** · On success, both activities resolve to one concept revision. On invalid input, the affected activity receives an unresolved reference outcome.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-765 Resolve biomedical concept references
  Scenario: Authorized request
    Given an authorized study designer supplies two activities referring to the same concept revision
    When the actor requests resolve biomedical concept references
    Then both activities resolve to one concept revision
  Scenario: Alternative case
    Given two concepts have the same display label
    When an authorized actor requests resolve biomedical concept references
    Then their distinct identifiers remain distinct
  Scenario: Failure case
    Given an activity references an unknown concept
    When an authorized actor requests resolve biomedical concept references
    Then the affected activity receives an unresolved reference outcome
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests resolve biomedical concept references
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```
