# Imaging intake

Lens applies current scope and disclosure policy under LENS-FEAT-750 to this context. The named roles describe eligible actors subject to record and operation grants.

## LENS-FEAT-701 Receive imaging objects

**Origin and applicability.** [OBSERVED] Imaging intake interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake operator or admitted modality. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an admitted sender submits a valid object through an enabled DICOM Storage or authorized upload interaction, the imaging service shall return its scoped receipt disposition under the negotiated class and representation.

**Boundary outcome.** When unsupported class, representation, or intake filter, the imaging service shall decline or exclude the object according to the declared interaction without exposing it in inventory.

**Interaction details.** The applicable exchange profile distinguishes native association admission from administrative upload. A successful receipt identifies the accepted object. An intake filter may exclude otherwise valid content.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Receive imaging objects
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an admitted sender submits a valid object through an enabled DICOM Storage or authorized upload interaction
    Then the service shall return its scoped receipt disposition under the negotiated class and representation

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When unsupported class, representation, or intake filter
    Then the service shall decline or exclude the object according to the declared interaction without exposing it in inventory

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-702 Maintain imaging hierarchy

**Origin and applicability.** [OBSERVED] Imaging intake interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake operator or admitted modality. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a received instance identifies a compatible study and series within the assigned scope, the imaging service shall associate the instance with its declared parents.

**Boundary outcome.** When an established instance identity names a different parent in the same scope, the imaging service shall reject the association without changing the existing hierarchy.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Maintain imaging hierarchy
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a received instance identifies a compatible study and series within the assigned scope
    Then the service shall associate the instance with its declared parents

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When an established instance identity names a different parent in the same scope
    Then the service shall reject the association without changing the existing hierarchy

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-703 Resolve staged routing

**Origin and applicability.** [OBSERVED] Imaging intake interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake operator or admitted modality. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a receipt has missing or contradictory study or participant hints, the imaging service shall place the candidate in a restricted resolution queue.

**Boundary outcome.** When a staged reviewer supplies a valid destination and participant, the imaging service shall move the candidate to the resolved scope under current authority before commitment.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Resolve staged routing
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a receipt has missing or contradictory study or participant hints
    Then the service shall place the candidate in a restricted resolution queue

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a staged reviewer supplies a valid destination and participant
    Then the service shall move the candidate to the resolved scope under current authority before commitment

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-704 Resolve duplicate content

**Origin and applicability.** [INFERRED: High] Imaging intake interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake operator or admitted modality. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized sender retransmits the same object identity and equivalent content, the imaging service shall return the existing scoped receipt outcome.

**Boundary outcome.** When the same identity carries conflicting content, the imaging service shall apply only the explicitly approved conflict policy and preserve the prior object if no such policy applies.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Resolve duplicate content
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized sender retransmits the same object identity and equivalent content
    Then the service shall return the existing scoped receipt outcome

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the same identity carries conflicting content
    Then the service shall apply only the explicitly approved conflict policy and preserve the prior object if no such policy applies

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-705 Commit an imaging candidate

**Origin and applicability.** [OBSERVED] Imaging intake interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake operator or admitted modality. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized reviewer commits a complete candidate to a resolved free destination, the imaging service shall make the committed session discoverable in that scope.

**Boundary outcome.** When the destination is occupied or receipt remains active, the imaging service shall withhold commitment unless an eligible append or replacement was explicitly selected under policy.

**Interaction details.** An authorized append preserves existing compatible resources. A replacement, where approved, creates controlled version history. A failed direct intake can retain material for authorized recovery without exposing it as committed.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Commit an imaging candidate
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized reviewer commits a complete candidate to a resolved free destination
    Then the service shall make the committed session discoverable in that scope

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the destination is occupied or receipt remains active
    Then the service shall withhold commitment unless an eligible append or replacement was explicitly selected under policy

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-706 Reconcile package intake

**Origin and applicability.** [OBSERVED] Imaging intake interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake operator or admitted modality. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When one candidate in a package commits while another fails, the imaging service shall report both outcomes with scoped recovery references.

**Boundary outcome.** When the operator discards an eligible staged candidate, the imaging service shall remove it from active staging under the disposition policy while retaining custody evidence.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Reconcile package intake
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When one candidate in a package commits while another fails
    Then the service shall report both outcomes with scoped recovery references

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the operator discards an eligible staged candidate
    Then the service shall remove it from active staging under the disposition policy while retaining custody evidence

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-707 Maintain imaging metadata

**Origin and applicability.** [OBSERVED] Imaging intake interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake operator or admitted modality. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized editor supplies a valid label, quality value or resource attachment for a selected entity, the imaging service shall associate the update with the selected entity and its current version.

**Boundary outcome.** When the update targets a changed version or different parent, the imaging service shall reject the update while preserving the existing association.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Maintain imaging metadata
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized editor supplies a valid label, quality value or resource attachment for a selected entity
    Then the service shall associate the update with the selected entity and its current version

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the update targets a changed version or different parent
    Then the service shall reject the update while preserving the existing association

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-708 Verify imaging confidentiality

**Origin and applicability.** [RECOMMENDED STANDARD] Imaging intake interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake operator or admitted modality. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an eligible import or derived output is subject to an approved confidentiality profile, the imaging service shall restrict release to objects that pass the profile verification.

**Boundary outcome.** When transformation or compensation fails, the imaging service shall isolate affected objects from ordinary retrieval and expose a scoped reconciliation status.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Verify imaging confidentiality
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an eligible import or derived output is subject to an approved confidentiality profile
    Then the service shall restrict release to objects that pass the profile verification

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When transformation or compensation fails
    Then the service shall isolate affected objects from ordinary retrieval and expose a scoped reconciliation status

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-709 Preserve imaging holds

**Origin and applicability.** [RECOMMENDED STANDARD] Imaging intake interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Intake operator or admitted modality. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a disposition request targets a version under active hold, the imaging service shall preserve that version.

**Boundary outcome.** When an incoming receipt exceeds capacity, the imaging service shall reject admission before violating retention or hold.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Preserve imaging holds
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a disposition request targets a version under active hold
    Then the service shall preserve that version

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When an incoming receipt exceeds capacity
    Then the service shall reject admission before violating retention or hold

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```
