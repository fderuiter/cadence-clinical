# Telemetry intake and export

Lens applies current scope and disclosure policy under LENS-FEAT-750 to this context. The named roles describe eligible actors subject to record and operation grants.

## LENS-FEAT-746 Retrieve scoped telemetry batches

**Origin and applicability.** [OBSERVED] Telemetry intake and export interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Integration operator or data steward. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized run selects participants and observation streams, the telemetry processing service shall retrieve only the selected permitted inputs.

**Boundary outcome.** When retrieval stops partway through an artifact, the telemetry processing service shall exclude the incomplete artifact from completed input and expose the unresolved selection.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Retrieve scoped telemetry batches
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized run selects participants and observation streams
    Then the service shall retrieve only the selected permitted inputs

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When retrieval stops partway through an artifact
    Then the service shall exclude the incomplete artifact from completed input and expose the unresolved selection

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-747 Normalize telemetry observations

**Origin and applicability.** [OBSERVED] Telemetry intake and export interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Integration operator or data steward. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an input batch matches a supported declared schema, the telemetry processing service shall preserve typed observations, source attribution and distinct event and receiver times.

**Boundary outcome.** When the schema or run settings are unsupported, the telemetry processing service shall report validation failure or an explicitly permitted conversion with affected fields.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Normalize telemetry observations
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an input batch matches a supported declared schema
    Then the service shall preserve typed observations, source attribution and distinct event and receiver times

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the schema or run settings are unsupported
    Then the service shall report validation failure or an explicitly permitted conversion with affected fields

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-748 Select time-bounded observations

**Origin and applicability.** [OBSERVED] Telemetry intake and export interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Integration operator or data steward. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized steward selects a supported time basis and window, the telemetry processing service shall return records according to the declared endpoint convention for that basis.

**Boundary outcome.** When event time and receipt time yield different membership, the telemetry processing service shall expose the selected basis and preserve each original timestamp.

**Interaction details.** Event time is the proposed default when the caller omits the time basis. Time basis, endpoint convention and replay semantics remain subject to LENS-AMB-709.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Select time-bounded observations
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized steward selects a supported time basis and window
    Then the service shall return records according to the declared endpoint convention for that basis

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When event time and receipt time yield different membership
    Then the service shall expose the selected basis and preserve each original timestamp

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-749 Publish telemetry datasets

**Origin and applicability.** [OBSERVED] Telemetry intake and export interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Integration operator or data steward. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized run completes normalization with a supported tabular export and manifest, the telemetry processing service shall publish a readable scoped output linked to its input dispositions.

**Boundary outcome.** When a selected input has an unresolved failure, the telemetry processing service shall mark the result incomplete without implying that all requested observations arrived.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Publish telemetry datasets
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized run completes normalization with a supported tabular export and manifest
    Then the service shall publish a readable scoped output linked to its input dispositions

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a selected input has an unresolved failure
    Then the service shall mark the result incomplete without implying that all requested observations arrived

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```
