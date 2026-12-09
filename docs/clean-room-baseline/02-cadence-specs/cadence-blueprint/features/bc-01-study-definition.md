# Study definition

The scenarios specify checks for an independent implementation. Observed origin refers to static evidence for the capability. Alternative, invalid-input and denied-access scenarios are verification conditions, with evidence gaps listed in the ambiguity register.

## BLUE-FEAT-701 Create study

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall create an editable study under the submitted unused identifier for an authorized request to create the study.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-701 Create study
  Scenario: Complete the authorized operation
    Given unused study identifier and core metadata
    When the authorized actor requests to create the study
    Then a new editable study is visible under that identifier

  Scenario: Exercise an alternative
    Given the study has been created under a unique identifier
    When the authorized actor attempts to search by the new identifier
    Then the new study is returned

  Scenario: Check the invalid or restricted condition
    Given a required identifier is omitted
    When the actor attempts to create the study
    Then no study is created

  Scenario: Deny an unauthorized operation
    Given unused study identifier and core metadata
    And the actor lacks permission for the operation on the target
    When the actor attempts to create the study
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-702 Clone study

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall create a separate editable study under the requested unused identifier for an authorized request to clone the study.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-702 Clone study
  Scenario: Complete the authorized operation
    Given a readable source study and an unused destination identifier
    When the authorized actor requests to clone the study
    Then a separate editable study is returned

  Scenario: Exercise an alternative
    Given a cloned study and its source are both readable
    When the authorized actor attempts to change the title of the clone
    Then the source title is preserved

  Scenario: Check the invalid or restricted condition
    Given the source study is inaccessible
    When the actor attempts to clone the study
    Then no clone is created

  Scenario: Deny an unauthorized operation
    Given a readable source study and an unused destination identifier
    And the actor lacks permission for the operation on the target
    When the actor attempts to clone the study
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-703 Maintain study identity

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall return the revised title under the existing study identity after an authorized designer saves the title to an editable draft.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-703 Maintain study identity
  Scenario: Complete the authorized operation
    Given an editable study and a revised title
    When the authorized actor requests to save the title
    Then the same study shows the revised title

  Scenario: Exercise an alternative
    Given an editable study and a revised title
    When the authorized actor attempts to read the study by identifier
    Then the identifier still resolves to the study

  Scenario: Check the invalid or restricted condition
    Given the selected study is locked
    When the actor attempts to save the title
    Then the title remains unchanged

  Scenario: Deny an unauthorized operation
    Given an editable study and a revised title
    And the actor lacks permission for the operation on the target
    When the actor attempts to save the title
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged

  Scenario: Keep the preceding review snapshot stable
    Given an editable draft with a previously released review snapshot
    When an authorized designer changes the draft title
    Then the previous snapshot still returns its earlier title
```

## BLUE-FEAT-704 Organize study parts

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall list the attached part under its selected parent for an authorized request to add the part.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-704 Organize study parts
  Scenario: Complete the authorized operation
    Given an editable parent and a proposed new part
    When the authorized actor requests to add the part
    Then the part is listed under the parent

  Scenario: Exercise an alternative
    Given an editable parent and a proposed new part
    When the authorized actor attempts to select the parent for overview
    Then the constituent parts are listed

  Scenario: Check the invalid or restricted condition
    Given the actor has read-only access
    When the actor attempts to add the part
    Then parent membership remains unchanged
```

## BLUE-FEAT-705 Define treatment arms

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall list the saved treatment arm in the editable study for an authorized request to add an arm.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-705 Define treatment arms
  Scenario: Complete the authorized operation
    Given an editable study and all required arm details
    When the authorized actor requests to add an arm
    Then the arm is listed in the design

  Scenario: Exercise an alternative
    Given an editable study and all required arm details
    When the authorized actor attempts to use a second distinct arm
    Then the two arms can be distinguished

  Scenario: Check the invalid or restricted condition
    Given a required arm detail is missing
    When the actor attempts to add an arm
    Then no incomplete arm is added

  Scenario: Deny an unauthorized operation
    Given an editable study and all required arm details
    And the actor lacks permission for the operation on the target
    When the actor attempts to add an arm
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-706 Define cohorts and branches

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall display the saved cohort-to-arm placement in the editable study for an authorized request to associate the cohort with the arm in an editable study.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-706 Define cohorts and branches
  Scenario: Complete the authorized operation
    Given an editable study with an arm and a defined cohort
    When the authorized actor requests to associate the cohort with the arm
    Then the cohort placement is visible in the design

  Scenario: Exercise an alternative
    Given a readable study with alternative branches
    When the authorized actor attempts to inspect a design with alternative branches
    Then the branch designations are visible

  Scenario: Check the invalid or restricted condition
    Given a planned cohort size is submitted without the required arm association
    When the actor attempts to save the cohort size without an arm
    Then the unassociated size is rejected

  Scenario: Deny an unauthorized operation
    Given an editable study with an arm and a defined cohort
    And the actor lacks permission for the operation on the target
    When the actor attempts to associate the cohort with the arm
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-707 Order study epochs

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall list the saved epoch in the ordered design phases when an authorized designer adds an epoch with a compatible type to an editable design.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-707 Order study epochs
  Scenario: Complete the authorized operation
    Given an editable design and an epoch type with a compatible subtype
    When the authorized actor requests to add the epoch
    Then the epoch appears in the design phases

  Scenario: Exercise an alternative
    Given an editable design and an epoch type with a compatible subtype
    When the authorized actor attempts to inspect the structural design
    Then the phase sequence is visible

  Scenario: Check the invalid or restricted condition
    Given a treatment subtype is selected for a pre-treatment phase
    When the actor attempts to add the epoch
    Then the incompatible combination is rejected

  Scenario: Deny an unauthorized operation
    Given an editable design and an epoch type with a compatible subtype
    And the actor lacks permission for the operation on the target
    When the actor attempts to add the epoch
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-708 Place study design elements

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall display the saved element at its designated arm and epoch intersection for an authorized request to place the element at the arm and epoch intersection in an editable design.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-708 Place study design elements
  Scenario: Complete the authorized operation
    Given an editable design with an arm, an epoch and an element
    When the authorized actor requests to place the element at the arm and epoch intersection
    Then the design matrix displays the placement

  Scenario: Exercise an alternative
    Given an editable design with an arm, an epoch and an element
    When the authorized actor attempts to inspect an unassigned intersection
    Then no element placement is shown there

  Scenario: Check the invalid or restricted condition
    Given the actor has read-only access
    When the actor attempts to place the element at the arm and epoch intersection
    Then no placement changes
```

## BLUE-FEAT-709 Specify planned population

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall return the saved planned population details on a subsequent authorized read for an authorized request to save the study population specification.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-709 Specify planned population
  Scenario: Complete the authorized operation
    Given an editable study and planned population details
    When the authorized actor requests to save the study population specification
    Then the details are available in the design

  Scenario: Exercise an alternative
    Given a design with a saved planned population and no recruitment data
    When the authorized actor attempts to read the design before recruitment
    Then the details describe planned participation

  Scenario: Check the invalid or restricted condition
    Given the study is locked
    When the actor attempts to save the study population specification
    Then the stored design is unchanged

  Scenario: Deny an unauthorized operation
    Given an editable study and planned population details
    And the actor lacks permission for the operation on the target
    When the actor attempts to save the study population specification
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-710 Specify interventions

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall return the saved intervention on a subsequent authorized read for an authorized request to record the intervention.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-710 Specify interventions
  Scenario: Complete the authorized operation
    Given an editable study and a planned intervention description
    When the authorized actor requests to record the intervention
    Then the intervention is available in the design

  Scenario: Exercise an alternative
    Given a readable study with two recorded interventions
    When the authorized actor attempts to view the design with two interventions
    Then both intervention descriptions are distinguishable

  Scenario: Check the invalid or restricted condition
    Given the actor has read-only access
    When the actor attempts to record the intervention
    Then no intervention is added
```

## BLUE-FEAT-711 Associate objectives and endpoints

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall display the saved endpoint-to-objective association for an authorized request to associate the endpoint with the objective in an editable study.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-711 Associate objectives and endpoints
  Scenario: Complete the authorized operation
    Given an editable study with an objective and endpoint definition
    When the authorized actor requests to associate the endpoint with the objective
    Then the relationship is available in the design

  Scenario: Exercise an alternative
    Given a saved design with two objectives and distinct endpoint associations
    When the authorized actor attempts to inspect a design with two objectives
    Then each endpoint can be traced to its selected objective

  Scenario: Check the invalid or restricted condition
    Given the actor has read-only access
    When the actor attempts to associate the endpoint with the objective
    Then the relationship is unchanged
```

## BLUE-FEAT-712 Specify eligibility criteria

[OBSERVED] Static evidence includes the study authoring guide and design views.

The design service shall list the saved criterion in the editable study specification for an authorized request to add the criterion.

**Authority and scope.** Designer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-712 Specify eligibility criteria
  Scenario: Complete the authorized operation
    Given an editable design and a selection criterion
    When the authorized actor requests to add the criterion
    Then the criterion is listed in the study specification

  Scenario: Exercise an alternative
    Given a readable design containing both types of eligibility criterion
    When the authorized actor attempts to inspect inclusion and exclusion criteria
    Then their respective purposes are distinguishable

  Scenario: Check the invalid or restricted condition
    Given the study is locked
    When the actor attempts to add the criterion
    Then no criterion changes

  Scenario: Deny an unauthorized operation
    Given an editable design and a selection criterion
    And the actor lacks permission for the operation on the target
    When the actor attempts to add the criterion
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```
