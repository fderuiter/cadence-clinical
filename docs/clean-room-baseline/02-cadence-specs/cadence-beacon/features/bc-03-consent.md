# Consent

Apply the authority and disclosure controls in BEAC-NFR-701. Mutations use scoped operation identities and record applicable outcomes under BEAC-NFR-705. See the workflow and ambiguity registers for decision-dependent behavior.

## BEAC-FEAT-723 Applicable consent presentation

[OBSERVED] Evidence basis is versioned consent interactions. Actor and authority context is Candidate or participant.

Given a released study and an enrollment or amendment context, Beacon shall present the effective consent material for the study and context when the person opens consent.

```gherkin
Feature: Applicable consent presentation
  Scenario: Authorized outcome
    Given a released study and an enrollment or amendment context
    When the person opens consent
    Then Beacon presents the effective consent material for that study and context
  Scenario: Boundary outcome
    Given the material cannot be resolved
    When Beacon evaluates the operation or its status
    Then the operation reports unavailable without substituting another document
  Scenario: Additional boundary
    Given the study has a newer effective version during enrollment
    When the candidate opens consent
    Then Beacon identifies the exact version presented
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-724 Consent decision recording

[OBSERVED] Evidence basis is versioned consent interactions. Actor and authority context is Candidate or participant.

Given required steps are satisfied and the participant decides on presented versioned material, Beacon shall record the decision against the person, study and exact presented version when Beacon records the decision.

```gherkin
Feature: Consent decision recording
  Scenario: Authorized outcome
    Given required steps are satisfied and the participant decides on presented versioned material
    When Beacon records the decision
    Then the decision is bound to the person, study and exact presented version
  Scenario: Boundary outcome
    Given a permitted optional choice is declined
    When Beacon evaluates the operation or its status
    Then the record preserves the decline independently of required choices
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-725 Participant consent copy

[INFERRED: Medium] Evidence basis is versioned consent interactions. Actor and authority context is Participant.

Given the participant has authority to read a retained consent record, Beacon shall return the recorded consent copy for the authorized study and version when the participant requests its copy.

```gherkin
Feature: Participant consent copy
  Scenario: Authorized outcome
    Given the participant has authority to read a retained consent record
    When the participant requests its copy
    Then Beacon returns the recorded document for the authorized study and version
  Scenario: Boundary outcome
    Given a later version is effective
    When Beacon evaluates the operation or its status
    Then the copy still reflects the earlier decision and material
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-726 Consent amendment indication

[OBSERVED] Evidence basis is versioned consent interactions. Actor and authority context is Participant.

Given the recorded acceptance differs from the effective consent version, Beacon shall indicate that the effective consent version differs from the accepted version when the participant checks consent status.

```gherkin
Feature: Consent amendment indication
  Scenario: Authorized outcome
    Given the recorded acceptance differs from the effective consent version
    When the participant checks consent status
    Then Beacon indicates that new consent material applies
  Scenario: Boundary outcome
    Given the accepted version is already current
    When Beacon evaluates the operation or its status
    Then no amendment is indicated
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-727 Scoped consent history

[OBSERVED] Evidence basis is versioned consent interactions. Actor and authority context is Consent reviewer.

Given the reviewer holds consent-read authority for the study and participant site, Beacon shall return only retained consent decisions within the review grant when the reviewer requests decision history.

```gherkin
Feature: Scoped consent history
  Scenario: Authorized outcome
    Given the reviewer holds consent-read authority for the study and participant site
    When the reviewer requests decision history
    Then Beacon returns retained consent records within that scope
  Scenario: Boundary outcome
    Given the reviewer has roster-only authority
    When Beacon evaluates the operation or its status
    Then no consent records or counts are disclosed
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

