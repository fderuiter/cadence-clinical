# Study design

## FOLI-FEAT-710 Define the study capture structure

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study designer. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized designer releases a valid study capture definition, Folio shall make its identified visit kinds and ordered form and group compositions available to capture.

**Boundary.** When the proposed definition contains an unresolved reference, Folio shall reject release without changing the active definition.

```gherkin
Feature: FOLI-FEAT-710 Define the study capture structure
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized designer releases a valid study capture definition
    Then Folio makes its identified visit kinds and ordered form and group compositions available to capture

  Scenario: Boundary case
    Given the relevant study policy is active
    When the proposed definition contains an unresolved reference
    Then Folio rejects release without changing the active definition

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-711 Configure visit repeatability

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study designer. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a designer releases a visit kind with a repetition policy, Folio shall apply that policy to new occurrences of the visit kind.

**Boundary.** When a second occurrence is requested for a singleton kind, Folio shall reject creation without replacing the first occurrence.

```gherkin
Feature: FOLI-FEAT-711 Configure visit repeatability
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a designer releases a visit kind with a repetition policy
    Then Folio applies that policy to new occurrences of the visit kind

  Scenario: Boundary case
    Given the relevant study policy is active
    When a second occurrence is requested for a singleton kind
    Then Folio rejects creation without replacing the first occurrence

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-712 Bind forms to visit kinds

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study designer. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a site worker opens an occurrence against its effective definition, Folio shall offer its assigned site-visible forms with the eligible default version for new instances.

**Boundary.** When a new default is published after capture has begun, Folio shall retain existing instance version bindings.

**Applicability.** The default applies on new instance creation when no eligible version is explicitly selected under FOLI-FEAT-763.

```gherkin
Feature: FOLI-FEAT-712 Bind forms to visit kinds
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a site worker opens an occurrence against its effective definition
    Then Folio offers its assigned site-visible forms with the eligible default version for new instances

  Scenario: Boundary case
    Given the relevant study policy is active
    When a new default is published after capture has begun
    Then Folio retains existing instance version bindings

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-713 Configure completion and verification expectations

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study designer. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a designer sets assignment-level completion and source verification rules, Folio shall expose each expectation independently for its assigned capture context.

**Boundary.** When verification is required for an optional form that was submitted, Folio shall apply review eligibility without counting the form as required for capture.

```gherkin
Feature: FOLI-FEAT-713 Configure completion and verification expectations
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a designer sets assignment-level completion and source verification rules
    Then Folio exposes each expectation independently for its assigned capture context

  Scenario: Boundary case
    Given the relevant study policy is active
    When verification is required for an optional form that was submitted
    Then Folio applies review eligibility without counting the form as required for capture

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-714 Define coded and typed items

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study designer. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a designer releases a typed item with permitted choices, units and value constraints, Folio shall present its approved labels while retaining the corresponding codes and constraints.

**Boundary.** When a permitted code has no label for the requested locale, Folio shall use the configured fallback label without changing the code.

```gherkin
Feature: FOLI-FEAT-714 Define coded and typed items
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a designer releases a typed item with permitted choices, units and value constraints
    Then Folio presents its approved labels while retaining the corresponding codes and constraints

  Scenario: Boundary case
    Given the relevant study policy is active
    When a permitted code has no label for the requested locale
    Then Folio uses the configured fallback label without changing the code

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-715 Configure repeating groups

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study designer. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a designer releases a repeatable item group, Folio shall allow the capture context to hold individually identified rows of that group.

**Boundary.** When two rows contain identical clinical values, Folio shall keep their row identities distinct.

**Applicability.** Reopening an instance returns each accepted row with its own values, even when two rows contain identical values.

```gherkin
Feature: FOLI-FEAT-715 Configure repeating groups
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a designer releases a repeatable item group
    Then Folio allows the capture context to hold individually identified rows of that group

  Scenario: Boundary case
    Given the relevant study policy is active
    When two rows contain identical clinical values
    Then Folio keeps their row identities distinct

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-716 Evaluate conditional collection

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study designer. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an accepted input changes a versioned visibility or requiredness predicate, Folio shall update the applicable item visibility or form obligation for the affected occurrence.

**Boundary.** When a condition becomes false after dependent data was accepted, Folio shall retain the accepted data in authorized history.

```gherkin
Feature: FOLI-FEAT-716 Evaluate conditional collection
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an accepted input changes a versioned visibility or requiredness predicate
    Then Folio updates the applicable item visibility or form obligation for the affected occurrence

  Scenario: Boundary case
    Given the relevant study policy is active
    When a condition becomes false after dependent data was accepted
    Then Folio retains the accepted data in authorized history

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-717 Evaluate calculated responses

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study designer. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a configured calculation has sufficient inputs under its bound definition, Folio shall present the result according to the definition's units and precision.

**Boundary.** When a required calculation input is missing or unusable, Folio shall present the result as unevaluable without inventing a value.

```gherkin
Feature: FOLI-FEAT-717 Evaluate calculated responses
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a configured calculation has sufficient inputs under its bound definition
    Then Folio presents the result according to the definition's units and precision

  Scenario: Boundary case
    Given the relevant study policy is active
    When a required calculation input is missing or unusable
    Then Folio presents the result as unevaluable without inventing a value

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-718 Surface definition change

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study designer. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a connected user works against a definition for which a newer release is available, Folio shall identify the newer release without rebinding the current draft.

**Boundary.** When the newer version removes or retypes an item in a pending edit, Folio shall retain the pending edit and expose the version conflict.

```gherkin
Feature: FOLI-FEAT-718 Surface definition change
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a connected user works against a definition for which a newer release is available
    Then Folio identifies the newer release without rebinding the current draft

  Scenario: Boundary case
    Given the relevant study policy is active
    When the newer version removes or retypes an item in a pending edit
    Then Folio retains the pending edit and expose the version conflict

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```


## FOLI-FEAT-762 Register a distinct form version

**Origin.** [OBSERVED] Form definition and version selection.

**Authority.** Study designer. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When a designer with version registration authority submits a valid new version of an existing form, Folio shall make the new version separately identifiable from prior versions.

**Qualification.** Verify under FOLI-AMB-719 and the shared interaction rules for clinical operations. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-762 Register a distinct form version
  Scenario: Authorized outcome
    Given a designer with version registration authority submits a valid new version of an existing form
    When Folio processes the request
    Then Folio must make the new version separately identifiable from prior versions

  Scenario: Boundary outcome
    Given an instance already uses the prior version
    When the new version is registered
    Then the existing instance keeps its version binding

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```

## FOLI-FEAT-763 Select an eligible form version

**Origin.** [OBSERVED] Form version selection and capture.

**Authority.** Site capture staff. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When an authorized worker opens a new instance with an eligible version explicitly selected, Folio shall render the fields of that selected version.

**Qualification.** Verify under FOLI-AMB-719 and the shared interaction rules for clinical operations. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-763 Select an eligible form version
  Scenario: Authorized outcome
    Given an authorized worker opens a new instance with an eligible version explicitly selected
    When Folio processes the request
    Then Folio must render the fields of that selected version

  Scenario: Boundary outcome
    Given a worker selects a version unavailable at the site
    When they attempt to create the form instance
    Then no instance is bound to that version

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```
