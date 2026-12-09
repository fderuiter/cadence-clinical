# Tabulation metadata


Apply study and artifact authority, tenant isolation and blinded projections under BLUE-NFR-701. The exchange workflow binds each request to a fixed set of input revisions. Retry and publication controls are in BLUE-WF-705 and BLUE-WF-706.

## BLUE-FEAT-769 Project trial design definitions

[OBSERVED] Demonstration steps produce trial design definitions from study design metadata. 

**Actor and inputs** · Standards steward with study permission supplies a design revision and a selected trial design mapping profile.

**Requirement** · The study metadata service shall project the supported design relationships to trial design definitions for the authorized request.

**Outcome** · On success, the output identifies the design revision and represents the supported relationships. On invalid input, the affected relationship is identified in the mapping outcome.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-769 Project trial design definitions
  Scenario: Authorized request
    Given an authorized standards steward supplies a design revision and a selected trial design mapping profile
    When the actor requests project trial design definitions
    Then the output identifies the design revision and represents the supported relationships
  Scenario: Alternative case
    Given a schedule contains repeated uses of an activity
    When an authorized actor requests project trial design definitions
    Then the output accounts for each occurrence within the profile scope
  Scenario: Failure case
    Given a required relationship has no supported projection
    When an authorized actor requests project trial design definitions
    Then the affected relationship is identified in the mapping outcome
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests project trial design definitions
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```

## BLUE-FEAT-770 Produce variable metadata and dataset shells

[OBSERVED] Demonstration steps use Define-XML metadata to generate dataset shells. 

**Actor and inputs** · Standards steward with study permission supplies versioned dataset and variable definitions with declared terminology.

**Requirement** · The study metadata service shall produce a dataset shell that agrees with its variable metadata for the authorized request.

**Outcome** · On success, variable identities, order, types and code-list bindings agree between the two representations. On invalid input, the outcome identifies the unresolved reference and no complete shell is published.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-770 Produce variable metadata and dataset shells
  Scenario: Authorized request
    Given an authorized standards steward supplies versioned dataset and variable definitions with declared terminology
    When the actor requests produce variable metadata and dataset shells
    Then variable identities, order, types and code-list bindings agree between the two representations
  Scenario: Alternative case
    Given a declared variable has no code list
    When an authorized actor requests produce variable metadata and dataset shells
    Then the shell includes that variable without a coded binding
  Scenario: Failure case
    Given a template references an undefined variable
    When an authorized actor requests produce variable metadata and dataset shells
    Then the outcome identifies the unresolved reference and no complete shell is published
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests produce variable metadata and dataset shells
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```

## BLUE-FEAT-771 Apply supported capture-to-tabulation mappings

[OBSERVED] A findings demonstration uses separately supplied mapping and terminology inputs. 

**Actor and inputs** · Standards steward with study permission supplies a capture element, a mapping profile and a terminology release.

**Requirement** · The study metadata service shall return the declared mapping result for each capture element in scope for the authorized request.

**Outcome** · On success, the mapped variable references the source element and retains its declared unit. On invalid input, the outcome reports the unsupported code without assigning a substitute.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-771 Apply supported capture-to-tabulation mappings
  Scenario: Authorized request
    Given an authorized standards steward supplies a capture element, a mapping profile and a terminology release
    When the actor requests apply supported capture-to-tabulation mappings
    Then the mapped variable references the source element and retains its declared unit
  Scenario: Alternative case
    Given the mapping profile covers the domain but has no rule for one element
    When an authorized actor requests apply supported capture-to-tabulation mappings
    Then the outcome identifies that element as unmapped
  Scenario: Failure case
    Given the source code is absent from the pinned terminology
    When an authorized actor requests apply supported capture-to-tabulation mappings
    Then the outcome reports the unsupported code without assigning a substitute
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests apply supported capture-to-tabulation mappings
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```
