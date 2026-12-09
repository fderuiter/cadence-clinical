# Case records

Use synthetic verification inputs. Restrict case and derived content to the authorized actor and case scope. Role assignment, tenant and study policy remain open under VIGI-AMB-704. Durable event publication and delivery guarantees are open under VIGI-AMB-715.

## VIGI-FEAT-701 Register a report

[OBSERVED] Case maintenance assertions. Responsible actors include processor.

The case workspace shall expose one additional retrievable case after a structurally accepted creation.

Duplicate identity and retry behavior are open under VIGI-AMB-706.

```gherkin
Feature: VIGI-FEAT-701 Register a report
  Scenario: Primary outcome
    Given a structurally acceptable new report
    When the processor saves it
    Then one additional case is retrievable within the authorized scope

  Scenario: Boundary condition
    Given the report is structurally invalid
    When the corresponding operation is requested
    Then the list remains unchanged

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-702 Update a selected case

[OBSERVED] Case maintenance assertions. Responsible actors include processor.

The case workspace shall return the updated narrative under the original case selection after accepting an edit.

Revision guards and concurrent writes are open under VIGI-AMB-703.

```gherkin
Feature: VIGI-FEAT-702 Update a selected case
  Scenario: Primary outcome
    Given a stored case
    When the processor saves an accepted narrative change
    Then the amended narrative is retrievable using the same case selection

  Scenario: Boundary condition
    Given the replacement is structurally invalid
    When the corresponding operation is requested
    Then the prior content remains available

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-703 Preserve repeated entries

[OBSERVED] Collection persistence assertions. Responsible actors include processor.

The case workspace shall preserve every supplied primary source entry under the case after accepting a save.

Case-scoped collections include sources, reactions, tests, products and exposures.

```gherkin
Feature: VIGI-FEAT-703 Preserve repeated entries
  Scenario: Primary outcome
    Given a report with two distinct sources
    When the processor saves the report
    Then both sources are associated with the selected case

  Scenario: Boundary condition
    Given one source is removed in an otherwise accepted update
    When the corresponding operation is requested
    Then only the remaining source is returned

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-704 Retain report identity metadata

[OBSERVED] Structured report contract. Responsible actors include processor.

The case workspace shall preserve supplied report identifiers and correction metadata on retrieval after an accepted save.

Initial receipt, latest information and prior-case references have distinct semantics. Version continuity is open under VIGI-AMB-703.

```gherkin
Feature: VIGI-FEAT-704 Retain report identity metadata
  Scenario: Primary outcome
    Given a report with sender and worldwide identifiers and a correction designation and reason
    When the processor saves the report
    Then retrieval preserves the supplied identity and correction metadata

  Scenario: Boundary condition
    Given an initial report omits correction metadata
    When the corresponding operation is requested
    Then retrieval preserves the absence of a correction designation

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-705 Remove a case from active retrieval

[OBSERVED] Removal assertions. Responsible actors include processor.

The case workspace shall exclude the selected case from active retrieval following authorized successful removal.

Retention, legal hold, restoration and repeat requests are open under VIGI-AMB-705.

```gherkin
Feature: VIGI-FEAT-705 Remove a case from active retrieval
  Scenario: Primary outcome
    Given two active cases
    When the processor successfully removes the selected case
    Then active retrieval excludes only the selected case

  Scenario: Boundary condition
    Given the request targets a case outside the actor’s scope
    When the corresponding operation is requested
    Then the other case remains unchanged

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```
