# Intended use and process risk

All interactions use the authorized tenant and applicable study, site or system scope. Apply the custody, revision, denial and replay rules in ASSU-WF-701 through ASSU-WF-710 as applicable. ASSU-NFR-701 governs disclosure and denied writes. Context confidence and unresolved controls appear in the ambiguity register.

## ASSU-FEAT-748 Register system scope

[OBSERVED] Typed inventory and planning material identify a system and its uses.

**Actors.** System owner.

**Inputs.** System reference, version, owner and scope.

**Requirement.** The assessment service shall return the declared uses within the registered system scope.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-748 Register system scope
  Scenario: Register system scope
    Given an authorized actor and a valid assessed system scope
    When an owner registers a scoped system with two uses
    Then the inventory lists both uses under that system version

  Scenario: Handle an exception
    Given the system version is missing
    When the authorized actor attempts the operation
    Then the service shall identify the missing version and withhold reviewable status

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to register system scope
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-749 Classify intended use

[OBSERVED] The classification view groups direct and supporting uses.

**Actors.** System owner.

**Inputs.** Use description and declared classification.

**Requirement.** The assessment service shall group each use by its declared use type.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-749 Classify intended use
  Scenario: Classify intended use
    Given an authorized actor and a valid assessed system scope
    When the owner views lot disposition and workload counts
    Then lot disposition appears under Direct and workload counts under Supporting

  Scenario: Handle an exception
    Given a use type is unrecognized
    When the authorized actor attempts the operation
    Then the service shall flag invalid classification before baseline review

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to classify intended use
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-750 Record quality impact

[OBSERVED] The inventory independently represents safety and integrity impact.

**Actors.** System owner, risk assessor.

**Inputs.** Use, patient safety impact and data integrity impact.

**Requirement.** The assessment service shall include a use in the quality-impact subset when either indicator is affirmative.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-750 Record quality impact
  Scenario: Record quality impact
    Given an authorized actor and a valid assessed system scope
    When an assessor retrieves the subset containing a safety-only and an integrity-only use
    Then each use appears once with its separate indicators

  Scenario: Handle an exception
    Given one indicator is undetermined
    When the authorized actor attempts the operation
    Then the service shall show the unknown indicator and flag the use for review

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to record quality impact
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-751 Baseline intended-use revisions

[RECOMMENDED STANDARD] ISO 13485 software assurance informs this candidate. Version-bound inventory baselines are unverified.

**Actors.** System owner.

**Inputs.** Prior baseline, successor use and rationale.

**Requirement.** The assessment service shall preserve the prior accepted use revision when a successor is submitted.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-751 Baseline intended-use revisions
  Scenario: Baseline intended-use revisions
    Given an authorized actor and a valid assessed system scope
    When the owner adds manual override in revision B
    Then revision A remains retrievable and B shows its change rationale

  Scenario: Handle an exception
    Given a concurrent submission names a superseded baseline as current
    When the authorized actor attempts the operation
    Then the service shall reject the stale submission without changing either revision

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to baseline intended-use revisions
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-752 Describe process failure impact

[INFERRED: Medium] Assessment templates and inventory indicators support documenting process impact. Complete hazard lineage is unverified.

**Actors.** Risk assessor.

**Inputs.** Use revision, failure condition, affected process and consequence.

**Requirement.** The assessment service shall record the evaluated failure consequence against the use revision.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-752 Describe process failure impact
  Scenario: Describe process failure impact
    Given an authorized actor and a valid assessed system scope
    When the assessor enters unauthorized lot disposition as a potential failure
    Then the use assessment shows that failure and its stated quality consequence

  Scenario: Handle an exception
    Given the consequence is absent
    When the authorized actor attempts the operation
    Then the service shall keep the assessment in draft and identify the gap

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to describe process failure impact
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-753 Classify policy-scored risk

[OBSERVED] Scoring behavior and static assertions support bounded inputs and inclusive thresholds.

**Actors.** Risk assessor.

**Inputs.** Named scoring policy and ordinal severity, occurrence and detection difficulty.

**Requirement.** The assessment service shall return the risk class determined by the selected policy.

For the observed policy shape, $P=S \times O \times D$ and $\mathrm{High}\iff S\ge s_c\lor P\ge p_c$. Larger $D$ denotes more difficult detection. Use integer scales $S\in[1,6]$ and $O,D\in[1,5]$ with $s_c=5$ and $p_c=40$ for the synthetic test. The scales and cutoffs are local policy parameters.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-753 Classify policy-scored risk
  Scenario: Classify policy-scored risk
    Given an authorized actor and a valid assessed system scope
    When the assessor submits scores (5,1,1), (4,5,2) and (4,3,3) under the synthetic policy below
    Then the classes in order are High, High and Not High

  Scenario: Handle an exception
    Given detection difficulty exceeds the selected scale
    When the authorized actor attempts the operation
    Then the service shall reject the scores without returning a decision

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to classify policy-scored risk
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-754 Explain the risk decision

[OBSERVED] Scoring output shows component values, composite and classification grounds.

**Actors.** Risk assessor, verification reviewer.

**Inputs.** Scored assessment and policy reference.

**Requirement.** The assessment service shall show the threshold conditions that produced the classification.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-754 Explain the risk decision
  Scenario: Explain the risk decision
    Given an authorized actor and a valid assessed system scope
    When severity is 5 and the composite is 50 under the synthetic policy
    Then the rationale identifies both threshold conditions and the scored inputs

  Scenario: Handle an exception
    Given neither cutoff is met
    When the authorized actor attempts the operation
    Then the service shall show that neither cutoff was met

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to explain the risk decision
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-755 Flag below-threshold direct use

[OBSERVED] Static assertions show a review warning on below-threshold direct use.

**Actors.** Risk assessor, verification reviewer.

**Inputs.** Use classification and scored decision.

**Requirement.** The assessment service shall flag a Not High direct use for review.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-755 Flag below-threshold direct use
  Scenario: Flag below-threshold direct use
    Given an authorized actor and a valid assessed system scope
    When a direct use scores below both thresholds
    Then the decision stays Not High and displays a review flag

  Scenario: Handle an exception
    Given the use is supporting at the same scores
    When the authorized actor attempts the operation
    Then the service shall show Not High without the direct-use flag

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to flag below-threshold direct use
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-756 Identify reassessment scope

[RECOMMENDED STANDARD] Automated change regression is represented. FDA CSA and controlled change inform the proposed revision assessment.

**Actors.** Risk assessor, system owner.

**Inputs.** Prior and successor baselines, policy revision and affected decisions.

**Requirement.** The assessment service shall flag each impacted earlier decision as requiring reassessment for the successor baseline.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-756 Identify reassessment scope
  Scenario: Identify reassessment scope
    Given an authorized actor and a valid assessed system scope
    When the assessor compares revision B adding lot override with revision A
    Then revision B lot disposition requires reassessment and unchanged workload counts are evaluated separately

  Scenario: Handle an exception
    Given the change comparison is unavailable
    When the authorized actor attempts the operation
    Then the service shall hold reuse of prior decisions for the affected scope

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to identify reassessment scope
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```
