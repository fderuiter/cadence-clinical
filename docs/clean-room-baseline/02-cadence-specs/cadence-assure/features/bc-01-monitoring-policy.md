# Monitoring policy

All interactions use the authorized tenant and applicable study, site or system scope. Apply the custody, revision, denial and replay rules in ASSU-WF-701 through ASSU-WF-710 as applicable. ASSU-NFR-701 governs disclosure and denied writes. Context confidence and unresolved controls appear in the ambiguity register.

## ASSU-FEAT-701 Define the qualifying measure

**Origin** [OBSERVED] configuration guide and event example.
**Actor** Risk manager. Scope is the requested study and, where applicable, the selected group. Tenant and blinded visibility require a deployment policy under ASSU-AMB-704.

The analyst shall be able to specify which supplied observations qualify for the indicator numerator.

The definition selects event counting or participant-level binary qualification. Repeated events can contribute multiple times to an event count. The criterion belongs to the indicator definition.

### Acceptance criteria

```gherkin
Feature: Define the qualifying measure
  Scenario: Documented outcome
    Given three supplied events of which two meet the configured criterion
    When the analyst evaluates the indicator
    Then the numerator is two
  Scenario: Alternative within the documented surface
    Given one eligible participant has two qualifying events
    When the analyst evaluates a binary measure
    Then the numerator includes that participant once
  Scenario: Denied scope
    Given the request uses an unauthorized study or configuration scope
    When the caller attempts the operation
    Then the request is denied without disclosing protected values or counts
    And no protected configuration or result changes
```

Boundary probe for review. When the criterion requires an unavailable attribute, qualification is unresolved under ASSU-AMB-706. Capture the returned outcome and any side effects before setting an acceptance expectation. Denied-actor verification is specified in ASSU-NFR-701.

## ASSU-FEAT-702 Select denominator and unit

**Origin** [OBSERVED] method guide and event example.
**Actor** Risk manager. Scope is the requested study and, where applicable, the selected group. Tenant and blinded visibility require a deployment policy under ASSU-AMB-704.

The analyst shall be able to select the denominator appropriate to the measure.

Counts use events or eligible participants as appropriate. Exposure rates use a defined time unit. A participant percentage uses eligible participants as its base. The selected unit accompanies interpretation of the estimate.

### Acceptance criteria

```gherkin
Feature: Select denominator and unit
  Scenario: Documented outcome
    Given an exposure rate with participant-days as the denominator unit
    When the analyst prepares the definition
    Then the measure has units of events per participant-day
  Scenario: Alternative within the documented surface
    Given an eligible participant population
    When the analyst configures a binary percentage
    Then the denominator is the count of eligible participants
  Scenario: Denied scope
    Given the request uses an unauthorized study or configuration scope
    When the caller attempts the operation
    Then the request is denied without disclosing protected values or counts
    And no protected configuration or result changes
```

Boundary probe for review. When exposure is given without a known unit, unit validation is unresolved under ASSU-AMB-706. Capture the returned outcome and any side effects before setting an acceptance expectation. Denied-actor verification is specified in ASSU-NFR-701.

## ASSU-FEAT-703 Select group and comparison method

**Origin** [OBSERVED] analysis guide and site and country examples.
**Actor** Analyst. Scope is the requested study and, where applicable, the selected group. Tenant and blinded visibility require a deployment policy under ASSU-AMB-704.

The analyst shall be able to select the analytical grouping for an evaluation.

Site and country are demonstrated grouping choices. The method guide describes standardized, count identity, exact binary and exposure-model comparisons. Study-level summaries appear in reporting. Method suitability depends on measure and group scope.

### Acceptance criteria

```gherkin
Feature: Select group and comparison method
  Scenario: Documented outcome
    Given a study with two sites in one country
    When the analyst selects country grouping
    Then evaluation uses a single country group
  Scenario: Alternative within the documented surface
    Given a study with two sites in one country
    When the analyst selects site grouping
    Then evaluation uses two site groups
  Scenario: Denied scope
    Given the request uses an unauthorized study or configuration scope
    When the caller attempts the operation
    Then the request is denied without disclosing protected values or counts
    And no protected configuration or result changes
```

Boundary probe for review. When a method is requested for an unsupported group and measure combination, compatibility handling is unresolved under ASSU-AMB-706. Capture the returned outcome and any side effects before setting an acceptance expectation. Denied-actor verification is specified in ASSU-NFR-701.

## ASSU-FEAT-704 Configure severity and minimum support

**Origin** [OBSERVED] configuration examples and statistical method guide.
**Actor** Risk manager. Scope is the requested study and, where applicable, the selected group. Tenant and blinded visibility require a deployment policy under ASSU-AMB-704.

The analyst shall be able to supply a minimum denominator for a supported classification method.

The method guide describes ordered warning and severe limits. Normal-approximation examples use dimensionless limits with both tails, exact binary comparison uses small probabilities, and identity uses event counts. Minimum support has denominator units. Study-level tolerance governance is open under ASSU-AMB-705.

### Acceptance criteria

```gherkin
Feature: Configure severity and minimum support
  Scenario: Documented outcome
    Given a site rate definition with minimum support of 30 participant-days
    When the analyst supplies severity limits in score units
    Then the evaluation configuration carries the severity limits and the minimum in their respective units
  Scenario: Alternative within the documented surface
    Given an exact binary comparison method
    When the analyst configures severity limits
    Then the configured limits can be expressed as probabilities
  Scenario: Denied scope
    Given the request uses an unauthorized study or configuration scope
    When the caller attempts the operation
    Then the request is denied without disclosing protected values or counts
    And no protected configuration or result changes
```

Boundary probe for review. When severity limits are out of order, rejection or normalization is unresolved under ASSU-AMB-701. Capture the returned outcome and any side effects before setting an acceptance expectation. Denied-actor verification is specified in ASSU-NFR-701.
