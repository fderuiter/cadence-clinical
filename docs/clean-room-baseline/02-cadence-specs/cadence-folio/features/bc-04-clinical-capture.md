# Clinical capture

## FOLI-FEAT-730 Retrieve occurrence-specific capture

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff open a form on a selected visit occurrence, Folio shall return only the form instance and values belonging to that occurrence and repeat identity.

**Boundary.** When two occurrences share the same kind and date, Folio shall distinguish the occurrences in capture and retrieval.

```gherkin
Feature: FOLI-FEAT-730 Retrieve occurrence-specific capture
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff open a form on a selected visit occurrence
    Then Folio returns only the form instance and values belonging to that occurrence and repeat identity

  Scenario: Boundary case
    Given the relevant study policy is active
    When two occurrences share the same kind and date
    Then Folio distinguishes the occurrences in capture and retrieval

  Scenario: Ambiguous repeat selection
    Given two occurrences of the same visit kind on the same date
    When site staff submit a change using only the visit kind and date
    Then Folio rejects the ambiguous target and changes neither occurrence

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-731 Save incomplete data

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff save an incomplete form with admissible entered values, Folio shall make the saved draft available for resumption without promoting it to submitted.

**Boundary.** When an empty required item remains, Folio shall show the form as incomplete while preserving eligible entered values.

```gherkin
Feature: FOLI-FEAT-731 Save incomplete data
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff save an incomplete form with admissible entered values
    Then Folio makes the saved draft available for resumption without promoting it to submitted

  Scenario: Boundary case
    Given the relevant study policy is active
    When an empty required item remains
    Then Folio shows the form as incomplete while preserving eligible entered values

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-732 Validate a response

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an entry or import presents a value for an item with configured type and value rules, Folio shall return a result identifying the item and any violated rule.

**Boundary.** When the value has the wrong type or fails a blocking range check, Folio shall reject the affected submission unit without a clinical commit for that unit.

```gherkin
Feature: FOLI-FEAT-732 Validate a response
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an entry or import presents a value for an item with configured type and value rules
    Then Folio returns a result identifying the item and any violated rule

  Scenario: Boundary case
    Given the relevant study policy is active
    When the value has the wrong type or fails a blocking range check
    Then Folio rejects the affected submission unit without a clinical commit for that unit

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-733 Record an allowed value exception

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized worker submits an otherwise admissible value outside an exception-enabled range with a reason, Folio shall associate the reason with the value on the same accepted item version.

**Boundary.** When the reason is absent or the rule is blocking, Folio shall reject the proposed value without a detached accepted exception.

```gherkin
Feature: FOLI-FEAT-733 Record an allowed value exception
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized worker submits an otherwise admissible value outside an exception-enabled range with a reason
    Then Folio associates the reason with the value on the same accepted item version

  Scenario: Boundary case
    Given the relevant study policy is active
    When the reason is absent or the rule is blocking
    Then Folio rejects the proposed value without a detached accepted exception

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-734 Submit a form

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff submit an occurrence-bound draft that passes submission checks, Folio shall record an accepted submitted version under the selected occurrence.

**Boundary.** When a currently applicable mandatory answer is missing, Folio shall leave the existing accepted state unchanged and identify the unmet obligation.

```gherkin
Feature: FOLI-FEAT-734 Submit a form
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff submit an occurrence-bound draft that passes submission checks
    Then Folio records an accepted submitted version under the selected occurrence

  Scenario: Boundary case
    Given the relevant study policy is active
    When a currently applicable mandatory answer is missing
    Then Folio leaves the existing accepted state unchanged and identify the unmet obligation

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-735 Record missing-form disposition

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff give the required justification for an unsubmitted mandatory form, Folio shall record the missing disposition against the specific obligation.

**Boundary.** When a missing disposition is recorded without any clinical answers, Folio shall leave the submitted-answer count unchanged.

```gherkin
Feature: FOLI-FEAT-735 Record missing-form disposition
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff give the required justification for an unsubmitted mandatory form
    Then Folio records the missing disposition against the specific obligation

  Scenario: Boundary case
    Given the relevant study policy is active
    When a missing disposition is recorded without any clinical answers
    Then Folio leaves the submitted-answer count unchanged

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-736 Evaluate visit completeness

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized user views an occurrence with submitted, outstanding and justified-missing obligations, Folio shall report the three states separately under the applicable obligation policy.

**Boundary.** When there are no required forms or requirements have changed, Folio shall expose the policy outcome and retain all earlier submissions.

```gherkin
Feature: FOLI-FEAT-736 Evaluate visit completeness
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized user views an occurrence with submitted, outstanding and justified-missing obligations
    Then Folio reports the three states separately under the applicable obligation policy

  Scenario: Boundary case
    Given the relevant study policy is active
    When there are no required forms or requirements have changed
    Then Folio exposes the policy outcome and retain all earlier submissions

  Scenario: Completeness by disposition
    Given three applicable required forms with one submitted, one outstanding and one justified missing
    When site staff view the occurrence status
    Then the three categories each have count one

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-737 Remove a repeated row

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized editor removes one identified row under the current protection and version guards, Folio shall exclude only that row from the current version.

**Boundary.** When the row has already been removed or another row has identical values, Folio shall preserve all other rows and their identifiers.

```gherkin
Feature: FOLI-FEAT-737 Remove a repeated row
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized editor removes one identified row under the current protection and version guards
    Then Folio excludes only that row from the current version

  Scenario: Boundary case
    Given the relevant study policy is active
    When the row has already been removed or another row has identical values
    Then Folio preserves all other rows and their identifiers

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-738 Support configured second entry

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a form assignment requires independent second entry and the first stage is complete, Folio shall present the second entry stage to eligible staff.

**Boundary.** When the entries disagree, Folio shall preserve both submissions and expose the disagreement for disposition.

**Applicability.** An accepted initial submission exposes second entry as pending only when the effective assignment requires comparison. An eligible matching comparison completes the configured second-entry obligation. A blocking mismatch leaves the obligation pending. FOLI-AMB-719 owns operator independence and mismatch disposition.

```gherkin
Feature: FOLI-FEAT-738 Support configured second entry
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a form assignment requires independent second entry and the first stage is complete
    Then Folio presents the second entry stage to eligible staff

  Scenario: Boundary case
    Given the relevant study policy is active
    When the entries disagree
    Then Folio preserves both submissions and expose the disagreement for disposition

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

