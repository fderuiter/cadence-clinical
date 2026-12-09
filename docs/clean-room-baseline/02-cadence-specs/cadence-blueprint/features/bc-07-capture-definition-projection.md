# Capture definition projection


Apply study and artifact authority, tenant isolation and blinded projections under BLUE-NFR-701. The exchange workflow binds each request to a fixed set of input revisions. Retry and publication controls are in BLUE-WF-705 and BLUE-WF-706.

## BLUE-FEAT-766 Resolve form inputs

[OBSERVED] Prototype form selection combines form metadata and collection specializations. 

**Actor and inputs** · Standards steward with study permission supplies a form revision and the selected collection specialization revisions.

**Requirement** · The study metadata service shall report a resolution outcome for every requested concept binding for the authorized request.

**Outcome** · On success, each requested binding identifies its selected collection definition. On invalid input, the unknown concept receives its own outcome and the result cannot be marked complete.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-766 Resolve form inputs
  Scenario: Authorized request
    Given an authorized standards steward supplies a form revision and the selected collection specialization revisions
    When the actor requests resolve form inputs
    Then each requested binding identifies its selected collection definition
  Scenario: Alternative case
    Given a known concept has no collection specialization
    When an authorized actor requests resolve form inputs
    Then the known concept receives a missing collection mapping outcome
  Scenario: Failure case
    Given one requested concept identifier is unknown
    When an authorized actor requests resolve form inputs
    Then the unknown concept receives its own outcome and the result cannot be marked complete
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests resolve form inputs
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```

## BLUE-FEAT-767 Project capture items and response codes

[OBSERVED] Prototype outputs represent item order, required fields and coded responses. 

**Actor and inputs** · Standards steward with study permission supplies an ordered collection definition with required items and coded responses.

**Requirement** · The study metadata service shall preserve supported collection semantics in the capture definition for the authorized request.

**Outcome** · On success, the items retain order, requiredness, code meanings, and declared units. On invalid input, the projection reports the affected item and code as a blocking loss.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-767 Project capture items and response codes
  Scenario: Authorized request
    Given an authorized standards steward supplies an ordered collection definition with required items and coded responses
    When the actor requests project capture items and response codes
    Then the items retain order, requiredness, code meanings, and declared units
  Scenario: Alternative case
    Given a definition includes an optional item without a code list
    When an authorized actor requests project capture items and response codes
    Then the item remains optional and unbound to a code list
  Scenario: Failure case
    Given a required code cannot be represented in the selected profile
    When an authorized actor requests project capture items and response codes
    Then the projection reports the affected item and code as a blocking loss
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests project capture items and response codes
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```

## BLUE-FEAT-768 Export structured and annotated forms

[OBSERVED] Separate prototype branches emit edition-specific structured and annotated form definitions. 

**Actor and inputs** · Standards steward with study permission supplies a capture definition and a selected ODM edition.

**Requirement** · The study metadata service shall export the structured definition and its annotated rendition from the same capture revision for the authorized request.

**Outcome** · On success, both outputs identify the same capture revision and their item references resolve. On invalid input, export reports the unsupported edition and yields no published bundle.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-768 Export structured and annotated forms
  Scenario: Authorized request
    Given an authorized standards steward supplies a capture definition and a selected ODM edition
    When the actor requests export structured and annotated forms
    Then both outputs identify the same capture revision and their item references resolve
  Scenario: Alternative case
    Given an authorized reader selects the other supported ODM edition
    When an authorized actor requests export structured and annotated forms
    Then the output identifies the newly selected edition
  Scenario: Failure case
    Given the requested edition is unsupported
    When an authorized actor requests export structured and annotated forms
    Then export reports the unsupported edition and yields no published bundle
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests export structured and annotated forms
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```
