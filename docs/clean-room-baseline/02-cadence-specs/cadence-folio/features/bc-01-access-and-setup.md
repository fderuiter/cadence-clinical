# Access and setup

## FOLI-FEAT-701 Bind local capture configuration

[RECOMMENDED STANDARD] An authorized Folio study administrator configures local collection for an existing Cadence Atlas-owned study site.

Folio shall bind local capture configuration to the Cadence Atlas site identity, active greenlight, exact effective Blueprint release and current site grant. The configuration has its own identity and expected revision. Cadence Atlas alone creates and changes authoritative site identity and activation. A valid Folio configuration confers no authority to enroll or accept data without current admission evidence under FOLI-WF-701 and the master trial journey.

### Acceptance criteria

```gherkin
Scenario: Configure an activated site
  Given a Folio administrator is delegated to East and Cadence Atlas has greenlit East for Blueprint revision 8
  When the administrator binds the local form configuration to East and revision 8
  Then Folio commits one local configuration and the Cadence Atlas site revision is unchanged

Scenario: Reject a stale release
  Given East is greenlit for revision 9 and the draft configuration names revision 8
  When the administrator submits the draft
  Then Folio rejects the stale binding without changing either record

Scenario: Revoked duties
  Given the grant to configure East is withdrawn before a queued mutation commits
  When the mutation reaches its commitment boundary
  Then Folio denies it and the current configuration remains unchanged

Scenario: Cross-site identity is denied
  Given an East-only administrator submits an otherwise valid West site reference
  When Folio evaluates the binding
  Then Folio reveals no West site details and makes no configuration change

Scenario: Concurrent local changes
  Given two administrators submit different changes against local revision 3
  When both requests are processed
  Then one successor commits and the other receives a revision conflict
```

## FOLI-FEAT-702 Grant scoped clinical authority

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study administrator or delegated clinical user. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a delegate with grant authority assigns an account a permitted role at a study or site, Folio shall make only the granted operations available within that scope.

**Boundary.** When the proposed scope exceeds the delegate's authority, Folio shall deny the grant without expanding membership.

```gherkin
Feature: FOLI-FEAT-702 Grant scoped clinical authority
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a delegate with grant authority assigns an account a permitted role at a study or site
    Then Folio makes only the granted operations available within that scope

  Scenario: Boundary case
    Given the relevant study policy is active
    When the proposed scope exceeds the delegate's authority
    Then Folio denies the grant without expanding membership

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-703 Select a working scope

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study administrator or delegated clinical user. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a user with memberships in two sites selects the second site for site-scoped work, Folio shall limit subsequent site-scoped operations to the selected authorized site.

**Boundary.** When the selected membership has been revoked, Folio shall deny scope selection without disclosing records.

```gherkin
Feature: FOLI-FEAT-703 Select a working scope
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a user with memberships in two sites selects the second site for site-scoped work
    Then Folio limits subsequent site-scoped operations to the selected authorized site

  Scenario: Boundary case
    Given the relevant study policy is active
    When the selected membership has been revoked
    Then Folio denies scope selection without disclosing records

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-704 Enforce clinical record scope

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study administrator or delegated clinical user. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a user requests records or derived data through a permitted operation, Folio shall return only records and attributes covered by the effective tenant, study, site, form and blinding grants.

**Boundary.** When a read, mutation, count, history, notice or export targets a sibling site without a grant, Folio shall expose zero restricted attributes, counts or records and commit zero clinical changes.

```gherkin
Feature: FOLI-FEAT-704 Enforce clinical record scope
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a user requests records or derived data through a permitted operation
    Then Folio returns only records and attributes covered by the effective tenant, study, site, form and blinding grants

  Scenario: Boundary case
    Given the relevant study policy is active
    When a read, mutation, count, history, notice or export targets a sibling site without a grant
    Then Folio exposes zero restricted attributes, counts or records and commit zero clinical changes

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-705 Support monitor oversight

[INFERRED: Medium] Role and history evidence supports scoped oversight with incomplete cross-surface verification.

**Authority.** Study administrator or delegated clinical user. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a monitor opens an in-scope record with read and history authority, Folio shall return the permitted data and history under the monitor grant.

**Boundary.** When the monitor lacks clinical write authority, Folio shall deny a clinical data edit while retaining independently granted review operations.

```gherkin
Feature: FOLI-FEAT-705 Support monitor oversight
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a monitor opens an in-scope record with read and history authority
    Then Folio returns the permitted data and history under the monitor grant

  Scenario: Boundary case
    Given the relevant study policy is active
    When the monitor lacks clinical write authority
    Then Folio denies a clinical data edit while retaining independently granted review operations

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-706 Establish connected scope

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study administrator or delegated clinical user. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized provisioning actor initializes a new connected study environment, Folio shall bind the clinical environment to its intended identity and study scope.

**Boundary.** When initialization has already succeeded, Folio shall refuse a second initial administrator without changing existing grants.

```gherkin
Feature: FOLI-FEAT-706 Establish connected scope
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized provisioning actor initializes a new connected study environment
    Then Folio binds the clinical environment to its intended identity and study scope

  Scenario: Boundary case
    Given the relevant study policy is active
    When initialization has already succeeded
    Then Folio refuses a second initial administrator without changing existing grants

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-707 Apply account lifecycle changes

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study administrator or delegated clinical user. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized administrator completes an approved account or access change, Folio shall apply the resulting identity and grant state to Folio operations.

**Boundary.** When a revoked principal retries a deferred operation, Folio shall deny the deferred operation at its next protected boundary.

```gherkin
Feature: FOLI-FEAT-707 Apply account lifecycle changes
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized administrator completes an approved account or access change
    Then Folio applies the resulting identity and grant state to Folio operations

  Scenario: Boundary case
    Given the relevant study policy is active
    When a revoked principal retries a deferred operation
    Then Folio denies the deferred operation at its next protected boundary

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-708 Expose connected readiness

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study administrator or delegated clinical user. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized operator queries connection readiness, Folio shall report the supported interaction version and readiness state.

**Boundary.** When setup is incomplete, Folio shall identify the incomplete state without revealing credentials or clinical records.

```gherkin
Feature: FOLI-FEAT-708 Expose connected readiness
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized operator queries connection readiness
    Then Folio reports the supported interaction version and readiness state

  Scenario: Boundary case
    Given the relevant study policy is active
    When setup is incomplete
    Then Folio identifies the incomplete state without revealing credentials or clinical records

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-709 Apply connected content protection

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Study administrator or delegated clinical user. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a connected write is permitted under an approved protection policy, Folio shall handle its clinical content under the selected policy across retention and retrieval.

**Boundary.** When the required protection is unavailable, Folio shall reject the connected write without disclosing content.

```gherkin
Feature: FOLI-FEAT-709 Apply connected content protection
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a connected write is permitted under an approved protection policy
    Then Folio handles its clinical content under the selected policy across retention and retrieval

  Scenario: Boundary case
    Given the relevant study policy is active
    When the required protection is unavailable
    Then Folio rejects the connected write without disclosing content

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```


## FOLI-FEAT-760 Register a study

**Origin.** [OBSERVED] Study administration and validation.

**Authority.** Study manager. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When an authorized study manager supplies valid study identification and required protocol details, Folio shall register one study in the authorized tenant.

**Qualification.** Verify under FOLI-AMB-718 and the shared interaction rules for clinical operations. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-760 Register a study
  Scenario: Authorized outcome
    Given an authorized study manager supplies valid study identification and required protocol details
    When Folio processes the request
    Then Folio must register one study in the authorized tenant

  Scenario: Boundary outcome
    Given a request is missing required protocol details
    When registration is attempted
    Then no study is created

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```

## FOLI-FEAT-761 Apply a study status transition

**Origin.** [OBSERVED] Study administration and status selection.

**Authority.** Study manager. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When an authorized manager requests a permitted transition from the current study status, Folio shall expose the resulting study status.

**Qualification.** Verify under FOLI-AMB-718 and the shared interaction rules for clinical operations. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-761 Apply a study status transition
  Scenario: Authorized outcome
    Given an authorized manager requests a permitted transition from the current study status
    When Folio processes the request
    Then Folio must expose the resulting study status

  Scenario: Boundary outcome
    Given the current status does not allow the requested transition
    When the manager requests it
    Then the prior status is retained

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```
