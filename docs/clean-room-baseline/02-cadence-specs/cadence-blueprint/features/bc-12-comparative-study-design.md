# Comparative study design


These authoring operations apply to observational design metadata within the authorized research scope. Enforce tenant, source and attribute permissions under BLUE-NFR-701. Read-only actions leave saved versions unchanged. Draft changes require write authority and follow the stale-write review in BLUE-AMB-701. Audit attribution follows BLUE-NFR-704 where applicable. Delivery of authoring events remains open under BLUE-AMB-715.

## BLUE-FEAT-795 Select a target cohort

[OBSERVED] Evidence comes from saved comparison controls and role selectors.

The observational design service shall display the selected cohort in the target role.

**Contract boundary** See BLUE-AMB-724 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Select a target cohort
  Scenario: Select a target cohort for a permitted study designer
    Given a permitted comparison draft and two selectable cohort definitions
    When the study designer assigns the first cohort as target
    Then the first cohort appears as target

  Scenario: Exercise an alternative for select a target cohort
    Given a design with both target and comparator selections
    When the study designer replaces the target
    Then the comparator selection stays as configured

  Scenario: Invalid or unavailable input
    Given the selected target definition has been withdrawn from the permitted selection
    When the designer checks readiness
    Then the target role is reported as unresolved

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-796 Select a comparator cohort

[OBSERVED] Evidence comes from saved comparison controls and role selectors.

The observational design service shall display the selected cohort in the comparator role.

**Contract boundary** See BLUE-AMB-724 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Select a comparator cohort
  Scenario: Select a comparator cohort for a permitted study designer
    Given a draft with a target and an available comparator
    When the study designer assigns the comparator
    Then the comparator appears in its own role

  Scenario: Exercise an alternative for select a comparator cohort
    Given a design with both target and comparator selections
    When the study designer replaces the comparator
    Then the target selection stays as configured

  Scenario: Invalid or unavailable input
    Given the comparator reference cannot be resolved
    When the designer checks readiness
    Then the comparator is reported separately from the target

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-797 Select outcome cohorts

[OBSERVED] Evidence comes from saved comparison controls and role selectors.

The observational design service shall represent the selected outcome cohorts separately from the target and comparator.

**Contract boundary** See BLUE-AMB-724 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Select outcome cohorts
  Scenario: Select outcome cohorts for a permitted study designer
    Given a comparison draft with a target and comparator
    When the study designer selects an available outcome cohort
    Then the outcome appears in the outcome selection

  Scenario: Exercise an alternative for select outcome cohorts
    Given a design with target, comparator and outcome selections
    When the study designer replaces an outcome
    Then both the target and comparator stay as configured

  Scenario: Invalid or unavailable input
    Given one selected outcome reference cannot be resolved
    When the designer checks readiness
    Then the affected outcome is identified without changing the other roles

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-798 Save a comparison design

[OBSERVED] Evidence comes from saved comparison controls and role selectors.

The observational design service shall present the stored cohort selections when reopening a saved design.

**Contract boundary** See BLUE-AMB-724 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Save a comparison design
  Scenario: Save a comparison design for a permitted study designer
    Given a permitted draft with target, comparator and outcome selections
    When the study designer saves and reopens the design
    Then each selection appears in its saved role

  Scenario: Exercise an alternative for save a comparison design
    Given a saved comparison design with a modified outcome selection
    When the study designer saves and reopens the design
    Then the modified outcome appears in its saved role

  Scenario: Invalid or unavailable input
    Given a candidate has an unresolved required cohort reference
    When the designer attempts to advance the saved design for handoff
    Then the reference is reported and the prior eligible version remains available

  Scenario: Denied access
    Given a principal lacks authority over the requested design or vocabulary scope
    When the principal attempts the operation
    Then no protected object, attribute, or count is disclosed
    And no saved design or draft is changed
```

## BLUE-FEAT-799 Gate observational handoff on saved design

[OBSERVED] Evidence comes from saved comparison controls and role selectors.

The observational design service shall disable handoff while a comparison design has unsaved edits.

**Contract boundary** See BLUE-AMB-724 for the unverified service obligations relevant to this interaction.

```gherkin
Feature: Gate observational handoff on saved design
  Scenario: Gate observational handoff on saved design for a permitted study designer
    Given a saved design otherwise eligible for handoff
    When the study designer makes an unsaved change to an outcome
    Then handoff becomes unavailable

  Scenario: Exercise an alternative for gate execution on saved design
    Given an otherwise ready design that has an unsaved outcome change
    When the study designer saves the change successfully
    Then the dirty-state restriction clears
```

[RECOMMENDED STANDARD] Boundary assurance target for the declared research scope. Verify authority independently at the service boundary under ASVS 5.0.0 where the interaction is protected.

```gherkin
Feature: Boundary assurance
  Scenario: Protect failure or denial handling
    Given a draft or source without the required handoff permission
    When the actor requests handoff
    Then the request is denied and no handoff is created
```
