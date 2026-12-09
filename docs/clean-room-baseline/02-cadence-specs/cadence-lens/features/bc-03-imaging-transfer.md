# Imaging transfer

Lens applies current scope and disclosure policy under LENS-FEAT-750 to this context. The named roles describe eligible actors subject to record and operation grants.

## LENS-FEAT-719 Select native retrieval route

**Origin and applicability.** [OBSERVED] Imaging transfer interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Integration operator or admitted peer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an admitted peer submits an unambiguous supported retrieval with compatible roles, the imaging exchange service shall deliver the selected instances on the requesting association for C-GET or to the authorized configured destination for C-MOVE.

**Boundary outcome.** When the destination is unknown or selection ambiguous, the imaging exchange service shall reject the affected request without delivering instances.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Select native retrieval route
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an admitted peer submits an unambiguous supported retrieval with compatible roles
    Then the service shall deliver the selected instances on the requesting association for C-GET or to the authorized configured destination for C-MOVE

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the destination is unknown or selection ambiguous
    Then the service shall reject the affected request without delivering instances

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-720 Verify selected archive delivery

**Origin and applicability.** [RECOMMENDED STANDARD] Imaging transfer interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Integration operator or admitted peer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a reader redeems a current authorized selection, the imaging exchange service shall report completeness by comparing delivered item identities and digests with the authorized manifest.

**Boundary outcome.** When an item is missing, changed or no longer authorized, the imaging exchange service shall prevent a complete disposition and report only safe reconciliation details.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Verify selected archive delivery
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a reader redeems a current authorized selection
    Then the service shall report completeness by comparing delivered item identities and digests with the authorized manifest

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When an item is missing, changed or no longer authorized
    Then the service shall prevent a complete disposition and report only safe reconciliation details

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-721 Operate imaging transfers

**Origin and applicability.** [OBSERVED] Imaging transfer interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Integration operator or admitted peer. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an operator requests job status or an eligible pause, resume or cancellation, the imaging exchange service shall expose the job disposition with scoped item outcomes under a stable job reference.

**Boundary outcome.** When a job is interrupted after partial delivery, the imaging exchange service shall identify known and unresolved suboperations before further dispatch.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Operate imaging transfers
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an operator requests job status or an eligible pause, resume or cancellation
    Then the service shall expose the job disposition with scoped item outcomes under a stable job reference

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a job is interrupted after partial delivery
    Then the service shall identify known and unresolved suboperations before further dispatch

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```
