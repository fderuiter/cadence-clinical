# Imaging discovery and review

Lens applies current scope and disclosure policy under LENS-FEAT-750 to this context. The named roles describe eligible actors subject to record and operation grants.

## LENS-FEAT-710 Search and open imaging studies

**Origin and applicability.** [OBSERVED] Imaging discovery and review interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Imaging reviewer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a reviewer searches an authorized source with a supported filter and order, the imaging review service shall return a bounded ordered worklist whose rows open the identified study.

**Boundary outcome.** When a supplied launch reference falls outside the grant, the imaging review service shall deny launch without revealing existence or previews.

**Interaction details.** The worklist supports permitted metadata filters such as modality where declared. Identifiers supplied at launch resolve against the active source. An explicit source change cannot reuse authority from the previous source.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Search and open imaging studies
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a reviewer searches an authorized source with a supported filter and order
    Then the service shall return a bounded ordered worklist whose rows open the identified study

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a supplied launch reference falls outside the grant
    Then the service shall deny launch without revealing existence or previews

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-711 Retrieve an addressed image

**Origin and applicability.** [OBSERVED] Imaging discovery and review interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Imaging reviewer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a reviewer requests a valid study, series, instance and frame combination, the imaging review service shall present only the addressed frame.

**Boundary outcome.** When the frame or parent relationship is invalid, the imaging review service shall return a scoped failure without substituting another image.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Retrieve an addressed image
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a reviewer requests a valid study, series, instance and frame combination
    Then the service shall present only the addressed frame

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the frame or parent relationship is invalid
    Then the service shall return a scoped failure without substituting another image

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-712 Report series availability

**Origin and applicability.** [RECOMMENDED STANDARD] Imaging discovery and review interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Imaging reviewer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a study has usable initial content and outstanding series, the imaging review service shall permit review of usable content while showing each series as pending, ready or failed.

**Boundary outcome.** When the reviewer retries a failed series, the imaging review service shall retry under current authority without disrupting other ready series.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Report series availability
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a study has usable initial content and outstanding series
    Then the service shall permit review of usable content while showing each series as pending, ready or failed

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the reviewer retries a failed series
    Then the service shall retry under current authority without disrupting other ready series

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-713 Control image presentation

**Origin and applicability.** [OBSERVED] Imaging discovery and review interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Imaging reviewer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a reviewer selects a series, frame, layout or supported presentation action, the imaging review service shall apply the action to the intended viewport with permitted context overlays.

**Boundary outcome.** When a shortcut targets an unavailable action or disallowed context, the imaging review service shall leave the active image unchanged and expose an accessible status.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Control image presentation
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a reviewer selects a series, frame, layout or supported presentation action
    Then the service shall apply the action to the intended viewport with permitted context overlays

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a shortcut targets an unavailable action or disallowed context
    Then the service shall leave the active image unchanged and expose an accessible status

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-714 Maintain working measurements

**Origin and applicability.** [OBSERVED] Imaging discovery and review interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Imaging reviewer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a reviewer creates or edits a working measurement on a usable image, the imaging review service shall retain its source instance and frame reference across tracking, relabeling and navigation.

**Boundary outcome.** When a reviewer removes an eligible working measurement, the imaging review service shall remove it from the working set while preserving any issued report.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Maintain working measurements
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a reviewer creates or edits a working measurement on a usable image
    Then the service shall retain its source instance and frame reference across tracking, relabeling and navigation

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a reviewer removes an eligible working measurement
    Then the service shall remove it from the working set while preserving any issued report

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-715 Record measurement calibration

**Origin and applicability.** [RECOMMENDED STANDARD] Imaging discovery and review interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Imaging reviewer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a reviewer records a physical measurement from a calibrated image, the imaging review service shall associate the value and unit with its applicable calibration and source frame.

**Boundary outcome.** When physical calibration is unavailable, the imaging review service shall identify the measurement as uncalibrated without presenting it as a physical quantity.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Record measurement calibration
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a reviewer records a physical measurement from a calibrated image
    Then the service shall associate the value and unit with its applicable calibration and source frame

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When physical calibration is unavailable
    Then the service shall identify the measurement as uncalibrated without presenting it as a physical quantity

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-716 Exchange imaging review outputs

**Origin and applicability.** [OBSERVED] Imaging discovery and review interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Imaging reviewer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a reviewer requests a supported DICOM Structured Report or measurement table, the imaging review service shall produce the selected output with authorized source references and units.

**Boundary outcome.** When the storage outcome is unknown or rejected, the imaging review service shall report that outcome distinctly from local generation and reconcile before claiming remote acceptance.

**Interaction details.** Conformance testing covers both the structured image-linked report and the delimited measurement table. Compare source associations, field escaping, units and restricted attributes independently.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Exchange imaging review outputs
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a reviewer requests a supported DICOM Structured Report or measurement table
    Then the service shall produce the selected output with authorized source references and units

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the storage outcome is unknown or rejected
    Then the service shall report that outcome distinctly from local generation and reconcile before claiming remote acceptance

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-717 Reopen an imaging report

**Origin and applicability.** [OBSERVED] Imaging discovery and review interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Imaging reviewer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a reviewer opens an authorized report with supported image references, the imaging review service shall present measurements with the original frame associations.

**Boundary outcome.** When a referenced image is unavailable, the imaging review service shall identify the missing source without substituting another frame.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Reopen an imaging report
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a reviewer opens an authorized report with supported image references
    Then the service shall present measurements with the original frame associations

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a referenced image is unavailable
    Then the service shall identify the missing source without substituting another frame

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-718 Mediated imaging sharing

**Origin and applicability.** [INFERRED: High] Imaging discovery and review interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Imaging reviewer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an eligible record is shared under approved authority to another study within the tenant, the imaging review service shall expose the record under that explicit grant while preserving original custody.

**Boundary outcome.** When the share or reviewer grant is revoked, the imaging review service shall deny subsequent protected actions and suppress restricted content and late responses.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Mediated imaging sharing
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an eligible record is shared under approved authority to another study within the tenant
    Then the service shall expose the record under that explicit grant while preserving original custody

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the share or reviewer grant is revoked
    Then the service shall deny subsequent protected actions and suppress restricted content and late responses

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```
