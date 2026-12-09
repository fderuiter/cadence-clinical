# Study releases

Apply the authority and disclosure controls in BEAC-NFR-701. Mutations use scoped operation identities and record applicable outcomes under BEAC-NFR-705. See the workflow and ambiguity registers for decision-dependent behavior.

## BEAC-FEAT-701 Study information draft

[OBSERVED] Evidence basis is study editing and release interactions. Actor and authority context is Study author.

Given an editable study draft and valid participant-facing details, Beacon shall return the updated information in the draft when the author saves those details.

```gherkin
Feature: Study information draft
  Scenario: Authorized outcome
    Given an editable study draft and valid participant-facing details
    When the author saves those details
    Then the draft returns the updated information
  Scenario: Boundary outcome
    Given a release is already effective
    When Beacon evaluates the operation or its status
    Then the effective entry information remains unchanged
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-702 Eligibility definition

[OBSERVED] Evidence basis is study editing and release interactions. Actor and authority context is Study author.

Given an editable study draft and valid eligibility prompts and criteria, Beacon shall return the configured screening definition in the draft when the author saves the screening definition.

```gherkin
Feature: Eligibility definition
  Scenario: Authorized outcome
    Given an editable study draft and valid eligibility prompts and criteria
    When the author saves the screening definition
    Then the draft returns the configured screening definition
  Scenario: Boundary outcome
    Given the study has no screening requirement
    When Beacon evaluates the operation or its status
    Then the draft can represent screening as absent
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-703 Consent definition

[OBSERVED] Evidence basis is study editing and release interactions. Actor and authority context is Study author.

Given an editable study draft and proposed consent material, Beacon shall expose the proposed material in the draft for review when the author saves the material.

```gherkin
Feature: Consent definition
  Scenario: Authorized outcome
    Given an editable study draft and proposed consent material
    When the author saves the material
    Then the draft exposes it for review
  Scenario: Boundary outcome
    Given a consent version has already been accepted
    When Beacon evaluates the operation or its status
    Then the accepted material remains retrievable by its original version
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-704 Questionnaire definition

[OBSERVED] Evidence basis is study editing and release interactions. Actor and authority context is Study author.

Given an editable study draft and a valid ordered set of typed items, Beacon shall return the draft items in their specified presentation order when the author saves the questionnaire.

```gherkin
Feature: Questionnaire definition
  Scenario: Authorized outcome
    Given an editable study draft and a valid ordered set of typed items
    When the author saves the questionnaire
    Then the draft returns the items in their specified presentation order
  Scenario: Boundary outcome
    Given an item has an unsupported value constraint
    When Beacon evaluates the operation or its status
    Then validation rejects the edit without replacing the existing definition
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-705 Schedule definition

[OBSERVED] Evidence basis is study editing and release interactions. Actor and authority context is Study author.

Given an editable draft and a questionnaire belonging to that draft, Beacon shall return the saved schedule for its draft questionnaire when the author saves its valid schedule.

```gherkin
Feature: Schedule definition
  Scenario: Authorized outcome
    Given an editable draft and a questionnaire belonging to that draft
    When the author saves its valid schedule
    Then the draft returns the schedule for that questionnaire
  Scenario: Boundary outcome
    Given a schedule references an unrelated questionnaire
    When Beacon evaluates the operation or its status
    Then validation rejects the association
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-706 Study resources

[OBSERVED] Evidence basis is study editing and release interactions. Actor and authority context is Study author.

Given an editable draft and a valid participant resource, Beacon shall list the resource in the draft when the author adds the resource.

```gherkin
Feature: Study resources
  Scenario: Authorized outcome
    Given an editable draft and a valid participant resource
    When the author adds the resource
    Then the draft lists the resource
  Scenario: Boundary outcome
    Given the resource is still in draft
    When Beacon evaluates the operation or its status
    Then the released study view omits it
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-707 Study publication

[OBSERVED] Evidence basis is study editing and release interactions. Actor and authority context is Study publisher.

Given a release candidate and delegated publication authority, Beacon shall serve participant content from the activated release when the publisher activates the candidate.

```gherkin
Feature: Study publication
  Scenario: Authorized outcome
    Given a release candidate and delegated publication authority
    When the publisher activates the candidate
    Then participant content resolves to the activated release
  Scenario: Boundary outcome
    Given another release is already effective
    When Beacon evaluates the operation or its status
    Then a reader receives content from one effective release
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-708 Published study entry

[OBSERVED] Evidence basis is study editing and release interactions. Actor and authority context is Visitor.

Given the selected study has an effective public entry definition, Beacon shall return the selected study's published entry information when the visitor opens study entry.

```gherkin
Feature: Published study entry
  Scenario: Authorized outcome
    Given the selected study has an effective public entry definition
    When the visitor opens study entry
    Then the visitor receives the selected study's published information
  Scenario: Boundary outcome
    Given the selected study has no published entry
    When Beacon evaluates the operation or its status
    Then entry is unavailable without presenting another study's material
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

