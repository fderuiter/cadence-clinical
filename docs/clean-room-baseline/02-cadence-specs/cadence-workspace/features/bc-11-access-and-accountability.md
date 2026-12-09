# Access and accountability

These obligations apply when the corresponding interaction is admitted for the deployment and exposed through Workspace. The authoritative service owns the decision and state. Workspace presents the authorized result in the current effective scope. Tenant, study, site and blinding controls require verification under WORK-NFR-701. Verify direct and derivative disclosure as specified in WORK-AMB-716. Timing, retries and concurrent behavior require boundary-specific verification where the feature provides no guarantee. Account administration requires approval of the authority boundary in WORK-AMB-721. Attribution of a clinical change is distinct from the regulated history and signature controls in WORK-NFR-709 and WORK-NFR-710.

## WORK-FEAT-767 Gate protected operations

[OBSERVED] Evidence includes service permission and denial assertions.

The authoritative service shall deny a protected operation when its required grant is absent.

**Actors and authority** — Clinical staff, Integration consumer. The operation requires the applicable grant or configured worker authority.

Authentication and operation authority are separate checks. Boundary-specific denial representations remain open.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-767 Gate protected operations
  Scenario: Authorized operation
    Given a caller with the grant to retrieve a role by reference
    When the caller requests an existing role
    Then the role is returned

  Scenario: Boundary case
    Given an authenticated caller with only the single-role read grant
    When the caller requests the separate role listing
    Then the listing is denied

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no restricted result is disclosed
```

## WORK-FEAT-768 Constrain delegated role assignment

[OBSERVED] Evidence includes delegated account creation assertions.

The authoritative service shall reject an account creation request that would grant a privilege beyond the administrator's delegation authority.

**Actors and authority** — Access administrator. The operation requires the applicable grant or configured worker authority.

Evaluate effective role grants. Special authority for highly privileged roles requires an explicit check.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-768 Constrain delegated role assignment
  Scenario: Authorized operation
    Given a permitted administrator and a valid new account with a delegable role
    When the administrator submits account creation
    Then the account has the assigned role

  Scenario: Boundary case
    Given a valid proposed account with a role carrying a privilege the administrator cannot grant
    When the administrator submits account creation
    Then the request fails and the account is absent

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```

## WORK-FEAT-769 Evaluate a timed account lockout

[OBSERVED] Evidence includes account lock state assertions.

The authoritative service shall report an active timed lockout during its configured waiting window.

**Actors and authority** — Access administrator. The operation requires the applicable grant or configured worker authority.

Lockout state is account-scoped. Session invalidation and multi-node convergence need separate evidence.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-769 Evaluate a timed account lockout
  Scenario: Authorized operation
    Given a valid lockout marker within the configured window
    When an authorized operator checks lockout state
    Then the account is reported locked

  Scenario: Boundary case
    Given the same marker after the window has elapsed
    When an authorized operator checks lockout state
    Then the account is reported unlocked

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no restricted result is disclosed
```

## WORK-FEAT-770 Clear account lockout with delegated authority

[OBSERVED] Evidence includes unlock and stored role assertions.

The authoritative service shall clear the lockout and failed-attempt state when an administrator authorized for the stored account requests an unlock.

**Actors and authority** — Access administrator. The operation requires the applicable grant or configured worker authority.

The stored role governs authority. Repeated clears and overlapping sign-in attempts require deployment verification.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-770 Clear account lockout with delegated authority
  Scenario: Authorized operation
    Given a locked account with failed attempts and an operator authorized to unlock it
    When the operator unlocks the account
    Then the lockout is cleared and the failed-attempt count is reset

  Scenario: Boundary case
    Given a locked privileged account and an editor lacking authority over its stored role
    When the editor submits an unlock with an altered role description
    Then the request is denied and the account stays locked

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```

## WORK-FEAT-771 Guard account security state updates

[OBSERVED] Evidence includes conditional security state and authorization assertions.

The authoritative service shall apply a conditional account security state update only when the expected value matches stored state.

**Actors and authority** — Access administrator, Authorized security component. The operation requires the applicable grant or configured worker authority.

The explicit service authority is required even for a generally privileged caller. The expected value is a concurrency precondition.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-771 Guard account security state updates
  Scenario: Authorized operation
    Given an explicitly authorized component and a stored counter equal to its expected value
    When the component submits a conditional replacement
    Then the stored value becomes the replacement

  Scenario: Boundary case
    Given the same component and a stale expected value
    When the component retries the conditional replacement
    Then the newer stored value is retained

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```

## WORK-FEAT-772 Attribute audited record changes

[OBSERVED] Evidence includes auditable record creation and change assertions.

The authoritative service shall record the modifying actor and modification time on a changed record of an audited type.

**Actors and authority** — Clinical staff, Record steward. The operation requires the applicable grant or configured worker authority.

Record attribution supplies accountability context. Retained audit history, signature linkage and tamper evidence require separate verification.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-772 Attribute audited record changes
  Scenario: Authorized operation
    Given an authenticated authorized editor and an existing audited record
    When the editor commits a substantive change
    Then the record reflects that actor and modification time

  Scenario: Boundary case
    Given a new record of an audited type without attribution
    When the caller creates the record
    Then creation actor and time are populated

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```
