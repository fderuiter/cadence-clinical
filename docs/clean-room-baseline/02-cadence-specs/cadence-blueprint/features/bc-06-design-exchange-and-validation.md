# Design exchange and validation

The scenarios specify checks for an independent implementation. Observed origin refers to static evidence for the capability. Alternative, invalid-input and denied-access scenarios are verification conditions, with evidence gaps listed in the ambiguity register.

## BLUE-FEAT-756 Retrieve a structured USDM design

[OBSERVED] Static evidence includes the consumer and authoring contracts, guide and exchange assertions.

The design service shall declare the USDM model edition of the structured artifact when an authorized consumer requests a supported structured design artifact.

**Authority and scope.** Publisher, integration consumer. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

[OBSERVED] A structured design can be selected for intake through a supplied artifact or authorized retrieval. BLUE-WF-705 binds projection to that exact design revision and declared profile. An unsupported profile or unavailable revision returns its own outcome without selecting another edition or a current draft.

```gherkin
Feature: BLUE-FEAT-756 Retrieve a structured USDM design
  Scenario: Complete the authorized operation
    Given a readable design eligible for the requested exchange profile
    When the authorized actor requests a structured design document
    Then the response declares its USDM model version

  Scenario: Exercise an alternative
    Given a readable design eligible for the requested exchange profile
    When the authorized actor attempts to download the document through the supported design view
    Then the structured artifact is available to the consumer

  Scenario: Check the invalid or restricted condition
    Given the actor lacks study access
    When the actor attempts to request a structured design document
    Then no design document is disclosed

  Scenario: Unsupported edition on intake
    Given the selected revision is provided with an unsupported USDM profile
    When the authorized actor selects it for design projection
    Then intake reports the unsupported profile and does not substitute an edition or a draft
```

## BLUE-FEAT-757 Export ODM form metadata

[OBSERVED] Static evidence includes the consumer and authoring contracts, guide and exchange assertions.

The design service shall declare ODM 1.3.2 in the XML form metadata export for an authorized request to export the metadata as ODM XML for readable collection metadata.

**Authority and scope.** Publisher, integration consumer. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-757 Export ODM form metadata
  Scenario: Complete the authorized operation
    Given readable collection metadata with a form and item
    When the authorized actor requests to export the metadata as ODM XML
    Then the document declares ODM 1.3.2

  Scenario: Exercise an alternative
    Given an exported ODM document with a form and an associated item
    When the authorized actor attempts to inspect the exported form
    Then its item relationship can be identified

  Scenario: Check the invalid or restricted condition
    Given the actor lacks export access
    When the actor attempts to export the metadata as ODM XML
    Then no protected form metadata is exposed
```

## BLUE-FEAT-758 Import ODM form metadata

[INFERRED: Medium] Static evidence includes the consumer and authoring contracts, guide and exchange assertions. Metadata imports and negative cases appear in historical test material. Active profiles and rejection boundaries are open under BLUE-AMB-708.

The design service shall make the successfully imported metadata inspectable in the target library when an authorized steward imports supported metadata.

**Authority and scope.** Standards steward. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Accepted import changes the authorized destination. Verify the durable result after success, interruption and retry. Replay and partial commit remain open under BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-758 Import ODM form metadata
  Scenario: Complete the authorized operation
    Given an authorized steward with a supported metadata document
    When the authorized actor requests to import the collection metadata
    Then the imported metadata can be inspected in the library

  Scenario: Exercise an alternative
    Given a library with successfully imported form metadata
    When the authorized actor attempts to inspect the imported form and item association
    Then the association is represented

  Scenario: Check the invalid or restricted condition
    Given the document refers to a missing item
    When the actor attempts to import the collection metadata
    Then the broken reference is not presented as a valid form association

  Scenario: Deny an unauthorized operation
    Given an authorized steward with a supported metadata document
    And the actor lacks permission for the operation on the target
    When the actor attempts to import the collection metadata
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-759 Browse CDASH implementation guidance

[OBSERVED] Static evidence includes the consumer and authoring contracts, guide and exchange assertions. Versioned guidance browsing is documented. Linkage from a guidance release to produced form metadata is open under BLUE-AMB-708.

The design service shall identify the selected installed CDASH release in the guidance response for an authorized request to query guidance by release.

**Authority and scope.** Integration consumer. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-759 Browse CDASH implementation guidance
  Scenario: Complete the authorized operation
    Given an authorized reporting consumer and installed versioned guidance
    When the authorized actor requests to query guidance by release
    Then the returned guidance identifies its selected release

  Scenario: Exercise an alternative
    Given an authorized reporting consumer and installed versioned guidance
    When the authorized actor attempts to select another installed release
    Then the returned edition can be distinguished

  Scenario: Check the invalid or restricted condition
    Given the actor lacks reporting access
    When the actor attempts to query guidance by release
    Then no protected results are exposed
```

## BLUE-FEAT-760 Hand off protocol design content

[INFERRED: Medium] Static evidence includes the consumer and authoring contracts, guide and exchange assertions. Document integration is documented. Version checks, replay and receiver acknowledgement remain open under BLUE-AMB-707.

The design service shall return the applicable protocol design content of the selected version when an authorized consumer requests protocol content for a readable study version.

**Authority and scope.** Publisher, integration consumer. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-760 Hand off protocol design content
  Scenario: Complete the authorized operation
    Given a readable study version with a protocol schedule
    When the authorized actor requests its protocol content for document preparation
    Then the handoff exposes the applicable design content

  Scenario: Exercise an alternative
    Given an authorized consumer with access to another supported version
    When the authorized actor attempts to select another supported version
    Then the received content can be associated with that version

  Scenario: Check the invalid or restricted condition
    Given the actor lacks study access
    When the actor attempts to request its protocol content for document preparation
    Then no protocol content is disclosed
```

## BLUE-FEAT-761 Export a study transfer package

[INFERRED: Medium] Static evidence includes the consumer and authoring contracts, guide and exchange assertions. Operator export is documented. Package and retry guarantees remain open under BLUE-AMB-707.

The design service shall make a transfer package available for the selected eligible study when an authorized transfer operator requests an export.

**Authority and scope.** Transfer operator. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-761 Export a study transfer package
  Scenario: Complete the authorized operation
    Given an authorized transfer operator and an eligible study
    When the authorized actor requests a study transfer export
    Then a package becomes available for downstream transfer

  Scenario: Exercise an alternative
    Given an authorized transfer operator and an eligible study
    When the authorized actor attempts to select another eligible study
    Then its package can be distinguished from the first

  Scenario: Check the invalid or restricted condition
    Given the actor lacks transfer authority
    When the actor attempts to request a study transfer export
    Then no package is released
```

## BLUE-FEAT-762 Import a study transfer package

[INFERRED: Medium] Static evidence includes the consumer and authoring contracts, guide and exchange assertions. Operator import is documented. Identity collisions, duplicate replay and failure atomicity remain open under BLUE-AMB-707.

The design service shall make the successfully imported design inspectable at the authorized destination for an authorized request to submit the package for transfer.

**Authority and scope.** Transfer operator. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Accepted import changes the authorized destination. Verify the durable result after success, interruption and retry. Replay and partial commit remain open under BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-762 Import a study transfer package
  Scenario: Complete the authorized operation
    Given an authorized transfer operator and a supported study package
    When the authorized actor requests to submit the package for transfer
    Then the imported study can be inspected

  Scenario: Exercise an alternative
    Given an authorized operator and a successfully imported design package
    When the authorized actor attempts to inspect the imported study identity
    Then it can be correlated to the submitted package

  Scenario: Check the invalid or restricted condition
    Given the package cannot be parsed
    When the actor attempts to submit the package for transfer
    Then the package is not reported as successfully imported

  Scenario: Deny an unauthorized operation
    Given an authorized transfer operator and a supported study package
    And the actor lacks permission for the operation on the target
    When the actor attempts to submit the package for transfer
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-763 Prevalidate a template

[INFERRED: Medium] Static evidence includes the consumer and authoring contracts, guide and exchange assertions. The pre-validation interaction is advertised. Ruleset selection, result scope and CORE integration remain open under BLUE-AMB-709.

The design service shall return a validation outcome for the submitted template candidate when an authorized designer submits a supported candidate for pre-validation.

**Authority and scope.** Designer. Require read or export authority on the selected resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Read the selected resource without creating a design revision. Repeat a named-version read where supported. Access-event retention is unverified.

```gherkin
Feature: BLUE-FEAT-763 Prevalidate a template
  Scenario: Complete the authorized operation
    Given an authorized designer with a supported template candidate
    When the authorized actor requests template pre-validation
    Then a validation outcome is returned for the submitted candidate

  Scenario: Exercise an alternative
    Given an authorized designer with a supported template candidate
    When the authorized actor attempts to submit a candidate with a known violated rule
    Then the outcome reports the failure

  Scenario: Check the invalid or restricted condition
    Given the actor lacks validation access
    When the actor attempts to request template pre-validation
    Then no restricted validation result is returned
```

## BLUE-FEAT-764 Report item errors for batch edits

[OBSERVED] Static evidence includes the consumer and authoring contracts, guide and exchange assertions. Item-level errors are evidenced. Inspect stored results separately because a mixed response does not establish batch atomicity. See BLUE-AMB-705.

The design service shall identify the invalid item in the response to a supported batch edit when an authorized designer submits the batch.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-764 Report item errors for batch edits
  Scenario: Complete the authorized operation
    Given an authorized designer with a supported batch containing an invalid item
    When the authorized actor requests to submit the batch edit
    Then the result identifies the failed item

  Scenario: Exercise an alternative
    Given an editable schedule with a batch containing only valid and distinct edits
    When the authorized actor attempts to submit a batch containing only valid items
    Then no item-level validation error is returned

  Scenario: Check the invalid or restricted condition
    Given the actor lacks write authority
    When the actor attempts to submit the batch edit
    Then no study edits are made
```
