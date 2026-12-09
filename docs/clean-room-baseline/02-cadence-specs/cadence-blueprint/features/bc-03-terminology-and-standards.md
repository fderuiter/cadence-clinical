# Terminology and standards

The scenarios specify checks for an independent implementation. Observed origin refers to static evidence for the capability. Alternative, invalid-input and denied-access scenarios are verification conditions, with evidence gaps listed in the ambiguity register.

## BLUE-FEAT-722 Browse terminology catalogues

[OBSERVED] Static evidence includes the standards guide, release metadata and terminology selection assertions.

The design service shall distinguish packages by catalogue and release for an authorized request to browse package choices in an accessible catalogue.

**Authority and scope.** Standards steward, designer. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-722 Browse terminology catalogues
  Scenario: Complete the authorized operation
    Given an accessible catalogue with published packages
    When the authorized actor requests to browse package choices
    Then packages are distinguishable by catalogue and release

  Scenario: Exercise an alternative
    Given an accessible catalogue with published packages
    When the authorized actor attempts to browse a different catalogue
    Then its packages can be distinguished from the first

  Scenario: Check the invalid or restricted condition
    Given the actor lacks catalogue read access
    When the actor attempts to browse package choices
    Then no protected choices are displayed
```

## BLUE-FEAT-723 Ingest a terminology release

[INFERRED: Medium] Static evidence includes the standards guide, release metadata and terminology selection assertions. Operator ingestion is documented. Duplicate package handling, staged visibility and rollback remain open under BLUE-AMB-707.

The design service shall expose the identity of the ingested release in the target library for an authorized request to stage and ingest the release.

**Authority and scope.** Standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-723 Ingest a terminology release
  Scenario: Complete the authorized operation
    Given an authorized steward and an identified release package
    When the authorized actor requests to stage and ingest the release
    Then the imported release can be identified in the library

  Scenario: Exercise an alternative
    Given an authorized steward and an identified release package
    When the authorized actor attempts to ingest a later distinct release
    Then both release identities remain distinguishable

  Scenario: Check the invalid or restricted condition
    Given the actor lacks import authority
    When the actor attempts to stage and ingest the release
    Then no release is added
```

## BLUE-FEAT-724 Identify extension lineage

[OBSERVED] Static evidence includes the standards guide, release metadata and terminology selection assertions.

The design service shall display the base release of the selected terminology extension for an authorized request to select the extension and its base.

**Authority and scope.** Standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-724 Identify extension lineage
  Scenario: Complete the authorized operation
    Given a local extension and a compatible base CDISC package
    When the authorized actor requests to select the extension and its base
    Then the package lineage is visible

  Scenario: Exercise an alternative
    Given a local extension and a compatible base CDISC package
    When the authorized actor attempts to compare two extensions with different bases
    Then each identifies its own base release

  Scenario: Check the invalid or restricted condition
    Given a required base is absent
    When the actor attempts to select the extension and its base
    Then no valid lineage is claimed

  Scenario: Deny an unauthorized operation
    Given a local extension and a compatible base CDISC package
    And the actor lacks permission for the operation on the target
    When the actor attempts to select the extension and its base
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-725 Pin one release per catalogue

[OBSERVED] Static evidence includes the standards guide, release metadata and terminology selection assertions.

The design service shall show the selected available release as the sole explicit pin for its catalogue for an authorized request to select an available release.

**Authority and scope.** Designer, standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-725 Pin one release per catalogue
  Scenario: Complete the authorized operation
    Given an editable study without a pin for a catalogue
    When the authorized actor requests to select an available release
    Then the study shows that catalogue release

  Scenario: Exercise an alternative
    Given an editable study without a pin for a catalogue
    When the authorized actor attempts to pin a release for a different catalogue
    Then the separate catalogue selection is retained

  Scenario: Check the invalid or restricted condition
    Given a second simultaneous selection is submitted for the same catalogue
    When the actor attempts to select an available release
    Then the duplicate selection is rejected

  Scenario: Deny an unauthorized operation
    Given an editable study without a pin for a catalogue
    And the actor lacks permission for the operation on the target
    When the actor attempts to select an available release
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-726 Replace a terminology pin

[OBSERVED] Static evidence includes the standards guide, release metadata and terminology selection assertions.

The design service shall show the replacement as the sole explicit pin for its catalogue for an authorized request to replace it with another available release in an editable study.

**Authority and scope.** Designer, standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-726 Replace a terminology pin
  Scenario: Complete the authorized operation
    Given an editable study with a selected catalogue release
    When the authorized actor requests to replace it with another available release
    Then the replacement is the selected release

  Scenario: Exercise an alternative
    Given a draft whose selected release was replaced
    When the authorized actor attempts to inspect the change history
    Then the previous selection remains traceable

  Scenario: Check the invalid or restricted condition
    Given the study is locked
    When the actor attempts to replace it with another available release
    Then the stored pin is unchanged

  Scenario: Deny an unauthorized operation
    Given an editable study with a selected catalogue release
    And the actor lacks permission for the operation on the target
    When the actor attempts to replace it with another available release
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-727 Clear an explicit pin

[OBSERVED] Static evidence includes the standards guide, release metadata and terminology selection assertions.

The design service shall remove the explicit pin for the selected catalogue for an authorized request to remove the explicit selection in an editable study.

**Authority and scope.** Designer, standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-727 Clear an explicit pin
  Scenario: Complete the authorized operation
    Given an editable study with a selected catalogue release
    When the authorized actor requests to remove the explicit selection
    Then the study no longer displays that explicit pin

  Scenario: Exercise an alternative
    Given an editable study with a selected catalogue release
    When the authorized actor attempts to read a prior snapshot with a recorded pin
    Then its effective release remains identifiable

  Scenario: Check the invalid or restricted condition
    Given the actor has read-only access
    When the actor attempts to remove the explicit selection
    Then the selection remains present
```

## BLUE-FEAT-728 Report missing terminology

[OBSERVED] Static evidence includes the standards guide, release metadata and terminology selection assertions.

The design service shall warn when the candidate release lacks a term selected in the study for an authorized request to inspect the change to that release.

**Authority and scope.** Designer, standards steward. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-728 Report missing terminology
  Scenario: Complete the authorized operation
    Given an editable study using a term absent from a candidate release
    When the authorized actor requests to inspect the change to that release
    Then the missing term produces a warning

  Scenario: Exercise an alternative
    Given an editable study using a term absent from a candidate release
    When the authorized actor attempts to inspect a term present in both releases
    Then that term is not reported missing solely because the release changed

  Scenario: Check the invalid or restricted condition
    Given the actor lacks study access
    When the actor attempts to inspect the change to that release
    Then no study term usage is exposed
```

## BLUE-FEAT-729 Review terminology change history

[OBSERVED] Static evidence includes the standards guide, release metadata and terminology selection assertions.

The design service shall display the actor and time of the terminology pin change for an authorized request to retrieve selection history.

**Authority and scope.** Designer, standards steward. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-729 Review terminology change history
  Scenario: Complete the authorized operation
    Given an editable study whose pin was changed
    When the authorized actor requests to retrieve selection history
    Then the change shows its actor and time

  Scenario: Exercise an alternative
    Given an editable study whose pin was changed
    When the authorized actor attempts to retrieve the history for one selection
    Then the selection-specific history is available

  Scenario: Check the invalid or restricted condition
    Given the actor lacks study access
    When the actor attempts to retrieve selection history
    Then no selection history is exposed
```

## BLUE-FEAT-730 Resolve an unpinned snapshot release

[OBSERVED] Static evidence includes the standards guide, release metadata and terminology selection assertions.

The design service shall identify the automatically resolved release on the resulting snapshot for catalogues that support default resolution when an authorized actor releases an eligible study with no explicit pin for that catalogue.

**Authority and scope.** Designer, standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-730 Resolve an unpinned snapshot release
  Scenario: Complete the authorized operation
    Given an eligible study with no explicit catalogue pin and an available package
    When the authorized actor requests to release the study
    Then the snapshot exposes its automatically selected release

  Scenario: Exercise an alternative
    Given an eligible study with no explicit catalogue pin and an available package
    When the authorized actor attempts to read the following editable draft
    Then the automatic snapshot pin is absent from that draft

  Scenario: Check the invalid or restricted condition
    Given the actor lacks release authority
    When the actor attempts to release the study
    Then no snapshot or automatic pin is created
```

## BLUE-FEAT-731 Inspect historical vocabulary

[OBSERVED] Static evidence includes the standards guide, release metadata and terminology selection assertions.

The design service shall return the effective release of the named snapshot when an authorized actor reads that snapshot’s standards selection.

**Authority and scope.** Designer, standards steward. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-731 Inspect historical vocabulary
  Scenario: Complete the authorized operation
    Given a readable snapshot with an effective release and a draft using a later release
    When the authorized actor requests to read the snapshot standards selection
    Then the snapshot displays its effective release

  Scenario: Exercise an alternative
    Given a readable snapshot with an effective release and a draft using a later release
    When the authorized actor attempts to read the draft selection
    Then the draft displays its own release

  Scenario: Check the invalid or restricted condition
    Given the requested snapshot is absent
    When the actor attempts to read the snapshot standards selection
    Then no draft pin is reported as the historical selection

  Scenario: Deny an unauthorized operation
    Given a readable snapshot with an effective release and a draft using a later release
    And the actor lacks permission for the operation on the target
    When the actor attempts to read the snapshot standards selection
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```
