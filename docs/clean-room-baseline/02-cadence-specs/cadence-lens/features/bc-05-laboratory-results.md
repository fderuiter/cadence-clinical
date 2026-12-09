# Laboratory results and publication

Lens applies current scope and disclosure policy under LENS-FEAT-750 to this context. The named roles describe eligible actors subject to record and operation grants.

## LENS-FEAT-729 Capture laboratory results

**Origin and applicability.** [OBSERVED] Laboratory results and publication interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Bench worker, reviewer, supervisor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When a worker or assigned device supplies a valid result for an eligible current test, the laboratory result service shall retain the typed value and applicable unit, qualifier and precision.

**Boundary outcome.** When the value, code, device or unit violates the effective definition, the laboratory result service shall reject the input without recording a new result version.

**Interaction details.** Configured instrument import resolves a value to an eligible test before accepting it. Device polling exposes only work assigned to the authenticated device. Independently verify manual entry and instrument import.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Capture laboratory results
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When a worker or assigned device supplies a valid result for an eligible current test
    Then the service shall retain the typed value and applicable unit, qualifier and precision

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the value, code, device or unit violates the effective definition
    Then the service shall reject the input without recording a new result version

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-730 Evaluate result context

[RECOMMENDED STANDARD] A delegated laboratory reviewer shall obtain derived value and reference interpretation under the pinned result and range policy. Use versioned UCUM unit definitions. Admit a conversion only when quantity dimensions match and the exact approved linear or affine transformation applies to that analyte. Use full declared decimal precision for comparisons. For a nonexact result retain its precision and uncertainty. A missing, incompatible or unresolved conversion yields Unassessable and no fabricated value.

Resolve the interval for the analyte, specimen and method at the collection instant. Select only rules effective at that instant with matching recorded sex category and age window. Rank explicit sex matches before explicitly approved all-category fallback, then narrower age interval, then latest effective start. Reject equal-precedence conflicting intervals. Age windows are lower-inclusive and upper-exclusive. Reference values use closed bounds by default and explicit open endpoints only in the approved profile. Compare exact values before rounding. Display three decimal places, ties to even, unless the admitted profile fixes a different display precision.

DICOM intake and viewing are admitted imaging activities. A RECIST measurement or response classification claim requires an explicitly enabled edition and calibrated clinical oracle approved for intended use under LENS-NFR-712.

### Acceptance criteria

```gherkin
Scenario: Conversion precedes reference comparison
  Given a synthetic observation is 0.004 g/L and the approved interval in mg/L is [4,6]
  When the reviewer evaluates the result
  Then the exact converted value is 4 mg/L and is within the closed interval

Scenario: Incompatible unit is unassessable
  Given a mass concentration is paired with a unit of time
  When the reviewer requests context
  Then no derived value or normality flag is asserted

Scenario: Exact age boundary selects new bracket
  Given collection age is exactly 18 and qualified age intervals are [0,18) and [18,65)
  When the evaluator selects the range
  Then the later age bracket applies without overlap

Scenario: Open endpoint and rounded display
  Given an exact value is 1.0004 and the approved boundary is open at 1.0000
  When the result is compared and displayed to three decimals
  Then the exact comparison is above the boundary and display is 1.000

Scenario: Equal-priority ranges conflict
  Given two applicable policies have equal precedence with differing upper bounds
  When the reviewer evaluates the value
  Then the result remains unassessable until the policy conflict is resolved

Scenario: RECIST claim disabled
  Given only DICOM intake and viewing are admitted for the deployment
  When an authorized reviewer requests automated response classification
  Then no RECIST result or conformance label is returned
```

## LENS-FEAT-731 Submit or return result work

**Origin and applicability.** [OBSERVED] Laboratory results and publication interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Bench worker, reviewer, supervisor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized worker submits a complete result that requires review, the laboratory result service shall make the current version available to the appropriate review queue.

**Boundary outcome.** When an authorized reviewer requests retest or rejects an eligible individual test, the laboratory result service shall record the reasoned disposition and preserve unaffected assignments and prior result history.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Submit or return result work
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized worker submits a complete result that requires review
    Then the service shall make the current version available to the appropriate review queue

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When an authorized reviewer requests retest or rejects an eligible individual test
    Then the service shall record the reasoned disposition and preserve unaffected assignments and prior result history

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-732 Enforce review policy

**Origin and applicability.** [OBSERVED] Laboratory results and publication interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Bench worker, reviewer, supervisor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an eligible reviewer acts on the current result, the laboratory result service shall apply the effective stage order and any author independence and distinct reviewer requirements.

**Boundary outcome.** When a stage is skipped, a hold remains, or the result is stale, the laboratory result service shall refuse the transition without releasing the result.

**Interaction details.** An intermediate approval leaves the result pending when further approval is required. A specimen aggregate is verified only when its effective guard for all required tests is satisfied.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Enforce review policy
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an eligible reviewer acts on the current result
    Then the service shall apply the effective stage order and any author independence and distinct reviewer requirements

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a stage is skipped, a hold remains, or the result is stale
    Then the service shall refuse the transition without releasing the result

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-733 Separate result approval from publication

**Origin and applicability.** [OBSERVED] Laboratory results and publication interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Bench worker, reviewer, supervisor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When the current eligible result completes all required review steps, the laboratory result service shall make the intended verified version eligible for the authorized publication transition.

**Boundary outcome.** When the active unit policy permits automatic release, the laboratory result service shall record its effective policy basis and apply the same current-version eligibility and hold checks.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Separate result approval from publication
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When the current eligible result completes all required review steps
    Then the service shall make the intended verified version eligible for the authorized publication transition

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When the active unit policy permits automatic release
    Then the service shall record its effective policy basis and apply the same current-version eligibility and hold checks

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-734 Bind release signatures

**Origin and applicability.** [OBSERVED] Laboratory results and publication interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Bench worker, reviewer, supervisor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized actor completes a release step requiring signature, the laboratory result service shall bind signer, instant and meaning to the exact result or report version.

**Boundary outcome.** When signing fails or the version changes before commitment, the laboratory result service shall leave the signature-dependent transition unapplied.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Bind release signatures
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized actor completes a release step requiring signature
    Then the service shall bind signer, instant and meaning to the exact result or report version

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When signing fails or the version changes before commitment
    Then the service shall leave the signature-dependent transition unapplied

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-735 Issue laboratory reports

**Origin and applicability.** [OBSERVED] Laboratory results and publication interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Bench worker, reviewer, supervisor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized publisher issues a verified single or grouped selection, the laboratory result service shall make the issued artifact available to authorized recipients with its exact included result versions.

**Boundary outcome.** When a generated artifact is stored but required approval fails, the laboratory result service shall retain its separate storage status and withhold it from issued access.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Issue laboratory reports
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized publisher issues a verified single or grouped selection
    Then the service shall make the issued artifact available to authorized recipients with its exact included result versions

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When a generated artifact is stored but required approval fails
    Then the service shall retain its separate storage status and withhold it from issued access

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-736 Publish a laboratory correction

**Origin and applicability.** [OBSERVED] Laboratory results and publication interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Bench worker, reviewer, supervisor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized supervisor opens a reasoned amendment of an issued report, the laboratory result service shall retain the original issue as current while the linked correction remains a draft.

**Boundary outcome.** When an eligible reviewer publishes the current approved correction, the laboratory result service shall expose a new current issue with original and corrected versions available to authorized history users.

**Interaction details.** Show authorized oversight users the reason, prior and current value, actor and publication times for each amendment. A returned or retracted test can open linked replacement work without overwriting issued history.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Publish a laboratory correction
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized supervisor opens a reasoned amendment of an issued report
    Then the service shall retain the original issue as current while the linked correction remains a draft

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When an eligible reviewer publishes the current approved correction
    Then the service shall expose a new current issue with original and corrected versions available to authorized history users

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```

## LENS-FEAT-737 Track report dispatch

**Origin and applicability.** [OBSERVED] Laboratory results and publication interactions and associated outcome assertions inform this capability. Applies when the interaction and its policy are enabled.

**Authority and inputs.** Bench worker, reviewer, supervisor or authorized recipient. Resolve references within tenant, study and site scope before acting. Apply the record's blinding policy to content and indirect disclosures.

**Requirement.** When an authorized publisher initiates delivery of an issued version to an eligible recipient, the laboratory result service shall record the version and recipient in scoped dispatch history.

**Boundary outcome.** When transport acceptance is unavailable or indeterminate, the laboratory result service shall report that state without implying confirmed receipt.

**Consistency and evidence.** Evaluate applicable authority and record version at execution. A denied mutation leaves the clinical state unchanged. Record successful controlled transitions with actor, scope, outcome and affected version. Apply the retry and reconciliation rules in the workflow contract to state-changing requests.

```gherkin
Feature: Track report dispatch
  Scenario: Authorized operation
    Given the actor is authorized in the target scope and applicable policy is active
    When an authorized publisher initiates delivery of an issued version to an eligible recipient
    Then the service shall record the version and recipient in scoped dispatch history

  Scenario: Boundary condition
    Given the operation is evaluated under the active policy
    When transport acceptance is unavailable or indeterminate
    Then the service shall report that state without implying confirmed receipt

  Scenario: Scope denial
    Given the actor lacks the required operation grant for the target scope
    When the actor attempts this operation
    Then the restricted operation is denied
    And zero restricted records, attributes or counts are disclosed
    And no restricted clinical state changes
```
