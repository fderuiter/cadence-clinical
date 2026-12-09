# Record synchronization

## FOLI-FEAT-749 Retain local capture

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff or authorized synchronization service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized worker saves a form while disconnected in an approved deployment, Folio shall make the local revision available under its retained scope as pending synchronization.

**Boundary.** When the shared service has not acknowledged it, Folio shall show it as local without presenting it as shared acceptance.

```gherkin
Feature: FOLI-FEAT-749 Retain local capture
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized worker saves a form while disconnected in an approved deployment
    Then Folio makes the local revision available under its retained scope as pending synchronization

  Scenario: Boundary case
    Given the relevant study policy is active
    When the shared service has not acknowledged it
    Then Folio shows it as local without presenting it as shared acceptance

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-750 Discover shared revisions

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff or authorized synchronization service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized connected client detects a change to shared clinical data, Folio shall refresh its authorized revision view.

**Boundary.** When a new shared revision conflicts with a pending local edit, Folio shall preserve and distinguish both revisions.

```gherkin
Feature: FOLI-FEAT-750 Discover shared revisions
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized connected client detects a change to shared clinical data
    Then Folio refreshes its authorized revision view

  Scenario: Boundary case
    Given the relevant study policy is active
    When a new shared revision conflicts with a pending local edit
    Then Folio preserves and distinguish both revisions

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-751 Reconcile reconnect replay

[RECOMMENDED STANDARD] The Cadence integrity baseline applies to attributable versions, controlled writes and recoverable outcomes.

**Authority.** Site capture staff or authorized synchronization service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a pending authorized write reconnects with the same operation identity and payload, Folio shall recover the original accepted outcome or submit the pending request once.

**Boundary.** When the operation identity is reused with a different payload, Folio shall return a conflict without changing accepted data.

```gherkin
Feature: FOLI-FEAT-751 Reconcile reconnect replay
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a pending authorized write reconnects with the same operation identity and payload
    Then Folio recovers the original accepted outcome or submit the pending request once

  Scenario: Boundary case
    Given the relevant study policy is active
    When the operation identity is reused with a different payload
    Then Folio returns a conflict without changing accepted data

  Scenario: Lost acknowledgement
    Given a committed change whose acknowledgement was lost
    When the client resubmits the original operation identity and unchanged content
    Then the acknowledgement identifies the original accepted version and history contains one committed change

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-752 Report authoritative acceptance

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff or authorized synchronization service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized submission reaches durable acceptance, Folio shall return an acknowledgement identifying the accepted version.

**Boundary.** When the response is lost or storage rejects the submission, Folio shall preserve the last accepted version and expose uncertainty or rejection until reconciled.

```gherkin
Feature: FOLI-FEAT-752 Report authoritative acceptance
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized submission reaches durable acceptance
    Then Folio returns an acknowledgement identifying the accepted version

  Scenario: Boundary case
    Given the relevant study policy is active
    When the response is lost or storage rejects the submission
    Then Folio preserves the last accepted version and expose uncertainty or rejection until reconciled

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-753 Expose competing revisions

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site capture staff or authorized synchronization service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When distinct proposals based on a common clinical revision arrive in competing order, Folio shall expose retained authorized proposals and the accepted base without silent replacement.

**Boundary.** When their client timestamps and arrival order disagree, Folio shall avoid treating either clock or arrival order alone as authority.

```gherkin
Feature: FOLI-FEAT-753 Expose competing revisions
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When distinct proposals based on a common clinical revision arrive in competing order
    Then Folio exposes retained authorized proposals and the accepted base without silent replacement

  Scenario: Boundary case
    Given the relevant study policy is active
    When their client timestamps and arrival order disagree
    Then Folio avoids treating either clock or arrival order alone as authority

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

