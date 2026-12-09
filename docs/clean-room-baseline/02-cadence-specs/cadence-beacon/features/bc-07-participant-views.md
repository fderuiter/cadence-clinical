# Participant views

Apply the authority and disclosure controls in BEAC-NFR-701. Mutations use scoped operation identities and record applicable outcomes under BEAC-NFR-705. See the workflow and ambiguity registers for decision-dependent behavior.

## BEAC-FEAT-755 Delegated connection and status

[OBSERVED] Evidence basis is delegation and participant-view descriptions. Actor and authority context is Participant.

Given the capability is enabled and the participant has a verified study session, Beacon shall show the participant-scoped connection status confirmed by the authorized provider when the provider confirms delegated authorization and returns status.

```gherkin
Feature: Delegated connection and status
  Scenario: Authorized outcome
    Given the capability is enabled and the participant has a verified study session
    When the provider confirms delegated authorization and returns status
    Then Beacon shows the authorized participant's connection status
  Scenario: Boundary outcome
    Given provider authorization has expired
    When Beacon evaluates the operation or its status
    Then the view reports unavailable without exposing protected connection data
  Scenario: Additional boundary
    Given the participant declines delegated authorization
    When the participant checks the connection
    Then Beacon does not show an active connection
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-756 Configured participant views

[INFERRED: Low] Evidence basis is delegation and participant-view descriptions. Actor and authority context is Participant and study configuration owner.

Given the study enables a selected set of participant capabilities, Beacon shall present entry points for the enabled capabilities when the participant opens the configured experience.

```gherkin
Feature: Configured participant views
  Scenario: Authorized outcome
    Given the study enables a selected set of participant capabilities
    When the participant opens the configured experience
    Then Beacon offers entry to the enabled views
  Scenario: Boundary outcome
    Given a view is disabled or its provider is unavailable
    When Beacon evaluates the operation or its status
    Then direct entry is unavailable without an unauthorized fallback
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

