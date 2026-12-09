# Telemetry capture and delivery

Lens applies current scope and disclosure policy under LENS-FEAT-750 to this context. The named roles describe eligible actors subject to record and operation grants.

## LENS-FEAT-742 Bind telemetry to enrollment

**Origin and applicability.** [OBSERVED] Telemetry capture and delivery interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Participant or authorized source. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a participant authenticates with an eligible enrollment and accepts all required disclosures, the telemetry capture service shall associate subsequent eligible observations with the active study participant reference.

**Boundary outcome.** When the participant declines or required permission is denied, the telemetry capture service shall withhold capture for the affected source.

**Interaction details.** Active study association comes from the authenticated enrollment context. Device permission, source availability and affirmative disclosure are independently evaluated when applicable.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Bind telemetry to enrollment
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a participant authenticates with an eligible enrollment and accepts all required disclosures
    Then the service shall associate subsequent eligible observations with the active study participant reference

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the participant declines or required permission is denied
    Then the service shall withhold capture for the affected source

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-743 Preserve telemetry source identity

**Origin and applicability.** [OBSERVED] Telemetry capture and delivery interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Participant or authorized source. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an enrolled participant replaces a registered source, the telemetry capture service shall preserve the original source association on observations captured before replacement.

**Boundary outcome.** When the source is disconnected or unavailable, the telemetry capture service shall report status for that source separately from prior upload results.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Preserve telemetry source identity
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an enrolled participant replaces a registered source
    Then the service shall preserve the original source association on observations captured before replacement

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the source is disconnected or unavailable
    Then the service shall report status for that source separately from prior upload results

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-744 Send pending telemetry

**Origin and applicability.** [OBSERVED] Telemetry capture and delivery interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Participant or authorized source. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When eligible connectivity resumes with authorized observations pending, the telemetry capture service shall offer the pending observations in batches bounded by the active configured limit.

**Boundary outcome.** When the network or collection authority no longer satisfies policy, the telemetry capture service shall withhold a new send for the affected scope.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Send pending telemetry
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When eligible connectivity resumes with authorized observations pending
    Then the service shall offer the pending observations in batches bounded by the active configured limit

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the network or collection authority no longer satisfies policy
    Then the service shall withhold a new send for the affected scope

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-745 Expose reported telemetry delivery

**Origin and applicability.** [OBSERVED] Telemetry capture and delivery interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Participant or authorized source. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When the sender receives a reported submission outcome, the telemetry capture service shall display that outcome independently of current connection status.

**Boundary outcome.** When durable intake evidence is missing, the telemetry capture service shall keep receiver commitment unconfirmed.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Expose reported telemetry delivery
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When the sender receives a reported submission outcome
    Then the service shall display that outcome independently of current connection status

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When durable intake evidence is missing
    Then the service shall keep receiver commitment unconfirmed

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```
