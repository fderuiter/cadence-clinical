# Accountability

Use synthetic verification inputs. Restrict case and derived content to the authorized actor and case scope. Role assignment, tenant and study policy remain open under VIGI-AMB-704. Durable event publication and delivery guarantees are open under VIGI-AMB-715.

## VIGI-FEAT-718 Gate access to case operations

[OBSERVED] Credential checks. Responsible actors include case processor or authorized service actor.

The case accountability boundary shall deny protected case operations without accepted credentials.

Shared identity, tenant enforcement, blinding and field permissions are open under VIGI-AMB-704.

```gherkin
Feature: VIGI-FEAT-718 Gate access to case operations
  Scenario: Primary outcome
    Given a case operation with no accepted credentials
    When the caller submits the request
    Then the boundary denies access without disclosing case content

  Scenario: Boundary condition
    Given the actor has accepted credentials and selected case authority
    When the corresponding operation is requested
    Then the requested case operation can proceed

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-719 Record attributable mutation activity

[OBSERVED] Mutation activity assertions. Responsible actors include case processor or authorized service actor.

The case accountability boundary shall record actor attribution and operation time for a successful case mutation.

Audit integrity, signatures, prior values and retention depend on VIGI-AMB-705.

```gherkin
Feature: VIGI-FEAT-719 Record attributable mutation activity
  Scenario: Primary outcome
    Given an authorized case mutation
    When the processor successfully changes the case
    Then the activity record identifies the actor and operation time

  Scenario: Boundary condition
    Given the processor only retrieves the case
    When the corresponding operation is requested
    Then no mutation entry is produced

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```
