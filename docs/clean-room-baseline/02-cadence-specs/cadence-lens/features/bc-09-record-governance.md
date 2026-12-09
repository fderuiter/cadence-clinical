# Record governance

Lens applies current scope and disclosure policy under LENS-FEAT-750 to this context. The named roles describe eligible actors subject to record and operation grants.

## LENS-FEAT-750 Enforce protected scope

**Origin and applicability.** [OBSERVED] Record governance interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Scope administrator, auditor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a human or service principal requests a protected record, count, job, notification or transfer, the lens service shall apply current identity, operation, tenant, study, site and applicable blinding grants to the requested surface.

**Boundary outcome.** When the last applicable grant is revoked or the session ends, the lens service shall deny subsequent disclosure and mutations across direct and deferred surfaces.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Enforce protected scope
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a human or service principal requests a protected record, count, job, notification or transfer
    Then the service shall apply current identity, operation, tenant, study, site and applicable blinding grants to the requested surface

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the last applicable grant is revoked or the session ends
    Then the service shall deny subsequent disclosure and mutations across direct and deferred surfaces

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-751 Control privileged access

**Origin and applicability.** [OBSERVED] Record governance interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Scope administrator, auditor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized administrator changes a scoped membership, grants an operation or admits an integration peer, the lens service shall record the attributable scoped change under separate administrative authority.

**Boundary outcome.** When an untrusted peer or out-of-scope administrator requests access, the lens service shall deny admission or change without exposing clinical content.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Control privileged access
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized administrator changes a scoped membership, grants an operation or admits an integration peer
    Then the service shall record the attributable scoped change under separate administrative authority

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When an untrusted peer or out-of-scope administrator requests access
    Then the service shall deny admission or change without exposing clinical content

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-752 Reconstruct record custody

**Origin and applicability.** [OBSERVED] Record governance interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Scope administrator, auditor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized auditor requests the evidence for a selected record version, the lens service shall return ordered attributable transitions with links to preceding versions, applicable signatures and related delivery outcomes.

**Boundary outcome.** When the requested scope is restricted or the record is under hold, the lens service shall prevent unauthorized disclosure or disposition as applicable.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Reconstruct record custody
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized auditor requests the evidence for a selected record version
    Then the service shall return ordered attributable transitions with links to preceding versions, applicable signatures and related delivery outcomes

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the requested scope is restricted or the record is under hold
    Then the service shall prevent unauthorized disclosure or disposition as applicable

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-753 Track notification state

**Origin and applicability.** [OBSERVED] Record governance interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Scope administrator, auditor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized recipient reads a notice for an event or marks it read, the lens service shall retain recipient-specific read state under the current grant.

**Boundary outcome.** When the notice refers to a record that is no longer accessible, the lens service shall withhold clinical content and restricted existence cues.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Track notification state
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized recipient reads a notice for an event or marks it read
    Then the service shall retain recipient-specific read state under the current grant

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the notice refers to a record that is no longer accessible
    Then the service shall withhold clinical content and restricted existence cues

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-754 Activate event subscriptions

**Origin and applicability.** [OBSERVED] Record governance interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Scope administrator, auditor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized operator enables a supported subscription within a scope, the lens service shall expose the enabled state for that scope.

**Boundary outcome.** When delivery is duplicate, delayed or evaluated after scope revocation, the lens service shall prevent unauthorized or repeated clinical mutation through current authority and event correlation.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Activate event subscriptions
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized operator enables a supported subscription within a scope
    Then the service shall expose the enabled state for that scope

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When delivery is duplicate, delayed or evaluated after scope revocation
    Then the service shall prevent unauthorized or repeated clinical mutation through current authority and event correlation

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-755 Reconcile repeated operations

**Origin and applicability.** [OBSERVED] Record governance interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Scope administrator, auditor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized caller repeats an operation with the same scoped key and equivalent intent, the lens service shall return the known prior disposition within the supported reconciliation window.

**Boundary outcome.** When the key binds different content or prior remote state is unknown, the lens service shall reject conflicting reuse or report unknown completion for reconciliation.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Reconcile repeated operations
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized caller repeats an operation with the same scoped key and equivalent intent
    Then the service shall return the known prior disposition within the supported reconciliation window

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the key binds different content or prior remote state is unknown
    Then the service shall reject conflicting reuse or report unknown completion for reconciliation

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```
