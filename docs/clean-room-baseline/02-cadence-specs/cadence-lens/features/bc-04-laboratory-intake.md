# Laboratory intake and bench work

Lens applies current scope and disclosure policy under LENS-FEAT-750 to this context. The named roles describe eligible actors subject to record and operation grants.

## LENS-FEAT-722 Register scoped orders

**Origin and applicability.** [OBSERVED] Laboratory intake and bench work interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake or bench worker. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized worker saves a valid manual or batch order with subject, requester and eligible tests, the laboratory service shall register the order with its selected specimens in the assigned unit.

**Boundary outcome.** When the proposed accession conflicts within its namespace, the laboratory service shall reject the conflicting registration without duplicating the order or leaving orphaned specimens.

**Interaction details.** Each explicitly saved valid batch entry has its own disposition. Registration preserves the subject and requester on a later save and removes an ineligible test selection if specimen type changes.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Register scoped orders
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized worker saves a valid manual or batch order with subject, requester and eligible tests
    Then the service shall register the order with its selected specimens in the assigned unit

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the proposed accession conflicts within its namespace
    Then the service shall reject the conflicting registration without duplicating the order or leaving orphaned specimens

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-723 Correlate electronic orders

**Origin and applicability.** [OBSERVED] Laboratory intake and bench work interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake or bench worker. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized partner submits a supported electronic order with resolvable references, the laboratory service shall expose the order with its external correlation identity under the selected intake contract.

**Boundary outcome.** When identity matching is ambiguous or a required entry is invalid, the laboratory service shall report the scoped rejection according to the declared transaction boundary.

**Interaction details.** A transaction profile can require all linked changes to commit as one unit. Staged partner intake may retain a pending order for clerk review. Test rollback and conditional identity matching independently under LENS-AMB-707.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Correlate electronic orders
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized partner submits a supported electronic order with resolvable references
    Then the service shall expose the order with its external correlation identity under the selected intake contract

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When identity matching is ambiguous or a required entry is invalid
    Then the service shall report the scoped rejection according to the declared transaction boundary

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-724 Produce specimen labels

**Origin and applicability.** [OBSERVED] Laboratory intake and bench work interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake or bench worker. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a worker requests labels for specific specimens of a registered order, the laboratory service shall return labels identifying only the selected authorized specimens.

**Boundary outcome.** When a requested specimen falls outside the grant, the laboratory service shall withhold restricted labels and identifying details.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Produce specimen labels
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a worker requests labels for specific specimens of a registered order
    Then the service shall return labels identifying only the selected authorized specimens

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a requested specimen falls outside the grant
    Then the service shall withhold restricted labels and identifying details

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-725 Record specimen custody

**Origin and applicability.** [OBSERVED] Laboratory intake and bench work interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake or bench worker. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a worker records collection or laboratory receipt for a known specimen, the laboratory service shall retain the applicable milestone independently with collection context where supplied.

**Boundary outcome.** When a derivative or partition is created with sufficient available quantity, the laboratory service shall retain a distinct child identity and link its quantity and custody to the parent.

**Interaction details.** Readback distinguishes collection time and receipt time. A configured coded collection site remains linked to its originating specimen.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Record specimen custody
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a worker records collection or laboratory receipt for a known specimen
    Then the service shall retain the applicable milestone independently with collection context where supplied

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a derivative or partition is created with sufficient available quantity
    Then the service shall retain a distinct child identity and link its quantity and custody to the parent

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-726 Record specimen disposition

**Origin and applicability.** [OBSERVED] Laboratory intake and bench work interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake or bench worker. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized worker rejects or removes an eligible specimen, the laboratory service shall record the affected disposition and reason with the applicable cancellation of linked work.

**Boundary outcome.** When unrelated sibling tests remain eligible, the laboratory service shall preserve their disposition and bench availability.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Record specimen disposition
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized worker rejects or removes an eligible specimen
    Then the service shall record the affected disposition and reason with the applicable cancellation of linked work

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When unrelated sibling tests remain eligible
    Then the service shall preserve their disposition and bench availability

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-727 Assign laboratory work

**Origin and applicability.** [OBSERVED] Laboratory intake and bench work interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake or bench worker. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a worker selects eligible tests for a worksheet, worker or device in an authorized unit, the laboratory service shall expose the current assignment to the authorized assignee.

**Boundary outcome.** When the selection includes a test outside the unit or permission, the laboratory service shall exclude the restricted test and its details.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Assign laboratory work
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a worker selects eligible tests for a worksheet, worker or device in an authorized unit
    Then the service shall expose the current assignment to the authorized assignee

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the selection includes a test outside the unit or permission
    Then the service shall exclude the restricted test and its details

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-728 Configure laboratory definitions

**Origin and applicability.** [OBSERVED] Laboratory intake and bench work interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake or bench worker. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized administrator activates test, panel, specimen or collection definitions, the laboratory service shall make the effective compatible definitions available for new work.

**Boundary outcome.** When an existing order used a prior definition, the laboratory service shall retain its historical association and reject unapproved reinterpretation.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Configure laboratory definitions
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized administrator activates test, panel, specimen or collection definitions
    Then the service shall make the effective compatible definitions available for new work

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When an existing order used a prior definition
    Then the service shall retain its historical association and reject unapproved reinterpretation

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```
