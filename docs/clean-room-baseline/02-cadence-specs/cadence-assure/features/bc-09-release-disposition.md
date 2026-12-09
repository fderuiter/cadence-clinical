# Release disposition

All interactions use the authorized tenant and applicable study, site or system scope. Apply the custody, revision, denial and replay rules in ASSU-WF-701 through ASSU-WF-710 as applicable. ASSU-NFR-701 governs disclosure and denied writes. Context confidence and unresolved controls appear in the ambiguity register.

## ASSU-FEAT-768 Record residual-risk disposition

[RECOMMENDED STANDARD] Review templates motivate version-bound process risk disposition. ISO 14971 informs device-risk linkage where applicable.

**Actors.** QA lead, risk assessor.

**Inputs.** Use revision, remaining risk, control evidence and rationale.

**Requirement.** The assessment service shall bind the authorized residual-risk disposition to the reviewed risk and use revision.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-768 Record residual-risk disposition
  Scenario: Record residual-risk disposition
    Given an authorized actor and a valid assessed system scope
    When QA accepts documented remaining risk following verified correction
    Then the decision shows the scoped risk, rationale and approver

  Scenario: Handle an exception
    Given control evidence is missing
    When the authorized actor attempts the operation
    Then the service shall keep acceptance pending and record the missing basis

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to record residual-risk disposition
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-769 Determine release or reassessment status

[RECOMMENDED STANDARD] The per-use gate is a proposed control informed by FDA CSA and controlled change.

**Actors.** QA lead.

**Inputs.** Use revision, coverage, blocking issues and residual-risk disposition.

**Requirement.** The assessment service shall withhold release approval for a high-risk use with an unsatisfied required activity.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-769 Determine release or reassessment status
  Scenario: Determine release or reassessment status
    Given an authorized actor and a valid assessed system scope
    When authorized QA approves a fully assured revision with accepted residual risk and no blocking issue
    Then a release approval is recorded for that revision

  Scenario: Handle an exception
    Given a required check is failed, skipped, missing or disputed
    When the authorized actor attempts the operation
    Then the service shall hold that revision and preserve the separate administrative-use outcome

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to determine release or reassessment status
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```
