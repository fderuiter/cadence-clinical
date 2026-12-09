# Laboratory exchange

Lens applies current scope and disclosure policy under LENS-FEAT-750 to this context. The named roles describe eligible actors subject to record and operation grants.

## LENS-FEAT-738 Read scoped laboratory records

**Origin and applicability.** [OBSERVED] Laboratory exchange interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Authorized partner or integration operator. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized partner requests supported specimen, device work, observation or report data under a pinned profile, the laboratory exchange service shall return permitted resources and only authorized inclusions with their clinical associations.

**Boundary outcome.** When the grant does not cover a linked record or preliminary result, the laboratory exchange service shall omit its restricted attributes and counts or deny the scoped interaction according to profile.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Read scoped laboratory records
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized partner requests supported specimen, device work, observation or report data under a pinned profile
    Then the service shall return permitted resources and only authorized inclusions with their clinical associations

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the grant does not cover a linked record or preliminary result
    Then the service shall omit its restricted attributes and counts or deny the scoped interaction according to profile

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-739 Map laboratory exchange content

**Origin and applicability.** [OBSERVED] Laboratory exchange interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Authorized partner or integration operator. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an eligible result and order are mapped to an enabled FHIR or HL7 v2 profile, the laboratory exchange service shall carry the result, unit and applicable report and request references under the declared binding.

**Boundary outcome.** When an element cannot be represented, the laboratory exchange service shall record the semantic loss and block a complete disposition where the loss is disallowed.

**Interaction details.** For a supported result transaction, preserve the association among observation, report and request. For a supported HL7 v2 result message, preserve the configured coded unit and clinical meaning. Profile enablement is pending LENS-AMB-707.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Map laboratory exchange content
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an eligible result and order are mapped to an enabled FHIR or HL7 v2 profile
    Then the service shall carry the result, unit and applicable report and request references under the declared binding

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When an element cannot be represented
    Then the service shall record the semantic loss and block a complete disposition where the loss is disallowed

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-740 Evaluate exchange acknowledgements

**Origin and applicability.** [OBSERVED] Laboratory exchange interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Authorized partner or integration operator. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a receiver supplies an envelope response with entry outcomes, the laboratory exchange service shall report the profile-defined transaction outcome and each required entry disposition.

**Boundary outcome.** When the response is lost or an entry fails, the laboratory exchange service shall distinguish unknown completion from explicit rejection and reconcile against stable exchange identity.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Evaluate exchange acknowledgements
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a receiver supplies an envelope response with entry outcomes
    Then the service shall report the profile-defined transaction outcome and each required entry disposition

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the response is lost or an entry fails
    Then the service shall distinguish unknown completion from explicit rejection and reconcile against stable exchange identity

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-741 Replay selected laboratory exchange

**Origin and applicability.** [OBSERVED] Laboratory exchange interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Authorized partner or integration operator. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an operator retries an eligible selected exchange version, the laboratory exchange service shall reuse its scoped exchange identity and preserved mapping version.

**Boundary outcome.** When the receiver already accepted the same version, the laboratory exchange service shall return the reconciled outcome without creating another clinical result.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Replay selected laboratory exchange
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an operator retries an eligible selected exchange version
    Then the service shall reuse its scoped exchange identity and preserved mapping version

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the receiver already accepted the same version
    Then the service shall return the reconciled outcome without creating another clinical result

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```
