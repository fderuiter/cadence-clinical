# Observational cohort design


These authoring operations apply to observational design metadata within the authorized research scope. Enforce tenant, source and attribute permissions under BLUE-NFR-701. Read-only actions leave saved versions unchanged. Draft changes require write authority and follow the stale-write review in BLUE-AMB-701. Audit attribution follows BLUE-NFR-704 where applicable. Delivery of authoring events remains open under BLUE-AMB-715.

## BLUE-FEAT-784 Define index events

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall retain a selected initial event criterion in the editable definition.

**Contract boundary** See BLUE-AMB-725 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Define index events
  Scenario: Define index events for a permitted study designer
    Given an editable definition with an available event criterion
    When the study designer adds the criterion as an initial event
    Then the criterion appears in the initial event section

  Scenario: Exercise an alternative for define index events
    Given a saved definition with no initial event
    When the study designer opens generation controls
    Then generation is unavailable

  Scenario: Invalid or unavailable input
    Given a submitted index criterion refers to a missing concept-set version
    When the designer checks readiness
    Then the handoff reports the unresolved reference

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-785 Specify prior and subsequent observation

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall retain separately entered day requirements before and after an index event.

**Contract boundary** See BLUE-AMB-725 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Specify prior and subsequent observation
  Scenario: Specify prior and subsequent observation for a permitted study designer
    Given an initial event with observation requirements
    When the study designer enters 30 days before and 7 days after
    Then the two values appear on their respective sides of the event

  Scenario: Exercise an alternative for specify prior and subsequent observation
    Given an initial event with editable observation requirements
    When the study designer enters zero days before the event
    Then the prior observation requirement shows zero days

  Scenario: Invalid or unavailable input
    Given the designer supplies a negative minimum observation duration
    When the designer checks the criterion
    Then the invalid duration is reported for the affected side

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-786 Compose nested eligibility groups

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall retain the selected match operator and parent relationship for a nested eligibility group.

**Contract boundary** See BLUE-AMB-725 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Compose nested eligibility groups
  Scenario: Compose nested eligibility groups for a permitted study designer
    Given a parent group and two synthetic criteria
    When the study designer adds a nested group with an any-match operator
    Then the child group and operator appear within the parent

  Scenario: Exercise an alternative for compose nested eligibility groups
    Given a parent and nested group with different operators
    When the study designer changes the nested operator
    Then the parent operator stays as configured

  Scenario: Invalid or unavailable input
    Given a proposed parent relationship would make a group its own ancestor
    When the designer submits that relationship
    Then the invalid hierarchy is reported without advancing the saved version

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-787 Author inclusion rules

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall represent each added inclusion rule as a separately editable criterion group.

**Contract boundary** See BLUE-AMB-725 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Author inclusion rules
  Scenario: Author inclusion rules for a permitted study designer
    Given a draft with one inclusion rule
    When the study designer adds another named inclusion rule
    Then both rules are individually visible for editing

  Scenario: Exercise an alternative for author inclusion rules
    Given a draft containing two named rules
    When the study designer renames the second rule
    Then the first rule retains its name

  Scenario: Invalid or unavailable input
    Given a proposed rule references a missing criterion group
    When the designer checks the rule
    Then the dangling reference is reported for that rule

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-788 Represent absence of qualifying events

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall represent an at-most-zero occurrence test when the designer selects absence using an occurrence threshold.

**Contract boundary** See BLUE-AMB-725 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Represent absence of qualifying events
  Scenario: Represent absence of qualifying events for a permitted study designer
    Given a draft criterion for a synthetic event
    When the study designer sets the maximum occurrence count to zero
    Then the criterion displays an upper bound of zero

  Scenario: Exercise an alternative for represent absence of qualifying events
    Given a criterion with a maximum of zero occurrences
    When the study designer changes the maximum to one
    Then the displayed maximum is one

  Scenario: Invalid or unavailable input
    Given a submitted absence rule has a negative occurrence maximum
    When the designer checks validity
    Then the invalid maximum is reported

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-789 Specify occurrence counting

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall retain the selected occurrence threshold and distinct-count setting together on a criterion.

**Contract boundary** See BLUE-AMB-725 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Specify occurrence counting
  Scenario: Specify occurrence counting for a permitted study designer
    Given a criterion configured to require two occurrences
    When the study designer enables the available distinct-count option
    Then the criterion shows the threshold and the distinct-count choice

  Scenario: Exercise an alternative for specify occurrence counting
    Given a criterion with a threshold of two and distinct-count selected
    When the study designer disables distinct counting
    Then the threshold remains two and ordinary counting is selected

  Scenario: Invalid or unavailable input
    Given a submitted threshold is negative
    When the designer checks the occurrence criterion
    Then the invalid threshold is reported

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-790 Configure relative day windows

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall display each selected endpoint anchor with its signed day offset.

**Contract boundary** See BLUE-AMB-725 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Configure relative day windows
  Scenario: Configure relative day windows for a permitted study designer
    Given a criterion with a window from seven days before to seven days after the reference
    When the study designer changes the reference from the index start to the index end for one bound
    Then the revised anchor and signed offset are displayed for that bound

  Scenario: Exercise an alternative for configure relative day windows
    Given an editor with a lower bound of −7 and an upper bound of +7
    When the study designer opens the window configuration
    Then both boundary offsets and their anchors are visible
```

[RECOMMENDED STANDARD] Boundary assurance target for the declared research scope. Verify authority independently at the service boundary under ASVS 5.0.0 where the interaction is protected.

```gherkin
Feature: Boundary assurance
  Scenario: Protect failure or denial handling
    Given a draft with an invalid relative window
    When the designer requests generation
    Then generation is unavailable if the definition validity check fails

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-791 Choose an end strategy

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall represent the selected cohort end strategy in the definition under edit.

**Contract boundary** See BLUE-AMB-725 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Choose an end strategy
  Scenario: Choose an end strategy for a permitted study designer
    Given a draft with a selectable end strategy
    When the study designer changes the strategy
    Then the definition displays the chosen strategy

  Scenario: Exercise an alternative for choose an end strategy
    Given a draft using the second of two available end strategies
    When the study designer selects the first strategy
    Then the first strategy is shown

  Scenario: Invalid or unavailable input
    Given an end strategy refers to an absent event definition
    When the designer checks the saved candidate
    Then the missing event reference is reported before handoff

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-792 Specify censoring criteria

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall retain a selected censoring criterion separately from initial criteria.

**Contract boundary** See BLUE-AMB-725 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Specify censoring criteria
  Scenario: Specify censoring criteria for a permitted study designer
    Given a draft with an index event
    When the study designer adds an event as a censoring criterion
    Then the event is shown in the censoring section

  Scenario: Exercise an alternative for specify censoring criteria
    Given a draft with an index event and a censoring criterion
    When the study designer removes the censoring criterion
    Then the index event remains visible

  Scenario: Invalid or unavailable input
    Given a censoring criterion refers to an absent definition
    When the designer checks readiness
    Then the unresolved censoring reference is reported without replacing the index criterion

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-793 Save and inspect definition versions

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall display the selected saved definition in the version preview.

**Contract boundary** See BLUE-AMB-724 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Save and inspect definition versions
  Scenario: Save and inspect definition versions for a permitted study designer
    Given two saved versions with different eligibility rules
    When the study designer opens the first saved version
    Then the preview displays the earlier rule

  Scenario: Exercise an alternative for save and inspect definition versions
    Given two saved versions with different eligibility rules
    When the study designer opens the latest version
    Then the modified rule appears in the preview

  Scenario: Invalid or unavailable input
    Given the requested saved cohort version is missing
    When the designer opens the preview
    Then the preview reports it as unavailable without returning a different revision

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-794 Exchange cohort definitions

[OBSERVED] Evidence comes from structured cohort authoring and version previews.

The observational design service shall offer a structured definition export for the selected cohort.

**Contract boundary** See BLUE-AMB-727 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Exchange cohort definitions
  Scenario: Exchange cohort definitions for a permitted study designer
    Given a permitted stored cohort with an initial event and a relative window
    When the study designer exports the definition
    Then the export represents the initial event and the window

  Scenario: Exercise an alternative for exchange cohort definitions
    Given a supported structured definition containing a relative day window
    When the study designer imports the definition
    Then the window is visible in the imported definition

  Scenario: Invalid or unavailable input
    Given an import contains an unknown mandatory window anchor
    When the designer imports the definition
    Then the import identifies the invalid anchor and preserves the previous saved version

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```
