# Validation and terminology

Use synthetic verification inputs. Restrict case and derived content to the authorized actor and case scope. Role assignment, tenant and study policy remain open under VIGI-AMB-704. Durable event publication and delivery guarantees are open under VIGI-AMB-715.

## VIGI-FEAT-706 Preserve explicit missingness

[OBSERVED] Field value contract. Responsible actors include processor, reviewer or reference operator.

The validation and terminology surface shall retain the supplied missingness reason when allowed by the field.

Permitted reasons depend on profile and field under VIGI-AMB-701.

```gherkin
Feature: VIGI-FEAT-706 Preserve explicit missingness
  Scenario: Primary outcome
    Given a field permitting a specified missingness reason
    When the processor validates the report
    Then the field retains that reason as missingness

  Scenario: Boundary condition
    Given the field disallows the supplied reason
    When the corresponding operation is requested
    Then validation rejects the field value

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-707 Detect repeated product and reaction links

[OBSERVED] Relationship assertions. Responsible actors include processor, reviewer or reference operator.

The validation and terminology surface shall flag a repeated association between the same product and reaction during explicit validation.

The association and its endpoints are scoped to a case.

```gherkin
Feature: VIGI-FEAT-707 Detect repeated product and reaction links
  Scenario: Primary outcome
    Given a report containing the same product and reaction association twice
    When the processor validates the report
    Then validation reports the repeated association

  Scenario: Boundary condition
    Given the otherwise valid report has one such association
    When the corresponding operation is requested
    Then validation succeeds

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-708 Locate structural rejection

[OBSERVED] Parsing assertions. Responsible actors include processor, reviewer or reference operator.

The validation and terminology surface shall identify the field location when a structural error rejects a value.

Complete business rule coverage and diagnostic aggregation are open under VIGI-AMB-707.

```gherkin
Feature: VIGI-FEAT-708 Locate structural rejection
  Scenario: Primary outcome
    Given a report with an ill-formed nested value
    When the processor validates the report
    Then the diagnostic identifies its field location

  Scenario: Boundary condition
    Given the field is structurally valid
    When the corresponding operation is requested
    Then the response contains no parsing failure for that field

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-709 Resolve terms within a release

[OBSERVED] Terminology query and hierarchy assertions. Responsible actors include processor, reviewer or reference operator.

The validation and terminology surface shall restrict lookup matches to the selected supported release.

A term code, label, release and language carry separate meanings. Case-level enforcement is open under VIGI-AMB-702.

```gherkin
Feature: VIGI-FEAT-709 Resolve terms within a release
  Scenario: Primary outcome
    Given a loaded release and supported language
    When the processor queries that release
    Then the service returns matches drawn from the selected release

  Scenario: Boundary condition
    Given the release contains no eligible match
    When the corresponding operation is requested
    Then the result is empty

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-710 Load supported reference data

[OBSERVED] Reference intake assertions. Responsible actors include processor, reviewer or reference operator.

The validation and terminology surface shall report successful loading upon accepting a supported reference file.

Publication authority, partial load, competing loads and activation are open under VIGI-AMB-708.

```gherkin
Feature: VIGI-FEAT-710 Load supported reference data
  Scenario: Primary outcome
    Given a supported reference file
    When the reference operator submits the file
    Then the reference service reports successful loading on acceptance

  Scenario: Boundary condition
    Given the request contains no file
    When the corresponding operation is requested
    Then the service returns a missing-input error

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```
