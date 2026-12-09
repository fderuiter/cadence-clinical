# Observations and corrections

These obligations apply when the corresponding interaction is admitted for the deployment and exposed through Workspace. The authoritative service owns the decision and state. Workspace presents the authorized result in the current effective scope. Tenant, study, site and blinding controls require verification under WORK-NFR-701. Verify direct and derivative disclosure as specified in WORK-AMB-716. Timing, retries and concurrent behavior require boundary-specific verification where the feature provides no guarantee.

## WORK-FEAT-753 Capture a typed result

[OBSERVED] Evidence includes observation datatype and required-field assertions.

The clinical service shall reject a scalar observation lacking the value required by its concept datatype.

**Actors and authority** — Clinical staff, Integration consumer with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-753 Capture a typed result
  Scenario: Authorized operation
    Given a subject, occurrence time and numeric concept with a valid numeric result
    When I submit the observation
    Then the stored observation returns the numeric result

  Scenario: Boundary case
    Given the same subject, time and numeric concept with only a text result
    When I submit the observation
    Then validation fails and no observation is stored

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-754 Apply configured numeric limits

[OBSERVED] Evidence includes numeric observation validation assertions.

The clinical service shall reject a numeric result outside applicable absolute validation bounds.

**Actors and authority** — Clinical staff with the applicable operation grant and any target-level authority.

For configured absolute bounds, the validation interval is $L \le x \le U$ where supplied. The evidence establishes value validation in the concept context. Unit conversion and a general rounding rule remain unverified.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-754 Apply configured numeric limits
  Scenario: Authorized operation
    Given a numeric concept with applicable absolute bounds of 10 and 20 and no overriding range
    When I record the value 15
    Then the result is accepted

  Scenario: Boundary case
    Given the same bounds and a result of 21
    When I submit the result
    Then validation fails and no out-of-bounds result is stored

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-755 Record grouped observations

[OBSERVED] Evidence includes group validation and member persistence assertions.

The clinical service shall store valid observation group members under their submitted parent group.

**Actors and authority** — Clinical staff, Integration consumer with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-755 Record grouped observations
  Scenario: Authorized operation
    Given a valueless group with two valid typed members
    When I save the group
    Then both members are retrievable under the group

  Scenario: Boundary case
    Given a proposed group whose descendant references the group again
    When I save the group
    Then validation fails and no cyclic membership is stored

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-756 Associate an encounter-linked result

[OBSERVED] Evidence includes observation association and encounter retrieval assertions.

The clinical service shall associate a successfully saved encounter-linked observation with the encounter patient.

**Actors and authority** — Clinical staff, Integration consumer with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-756 Associate an encounter-linked result
  Scenario: Authorized operation
    Given an encounter and a valid observation explicitly linked to it
    When I save the observation
    Then the result is retrievable for that encounter and its patient

  Scenario: Boundary case
    Given an authorized encounter-linked save with a different submitted observation subject
    When I save the otherwise valid observation
    Then the returned subject is the encounter patient

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-757 Amend a final observation

[OBSERVED] Evidence includes replacement, void reason and final-status assertions.

The clinical service shall create an amended successor when an authorized correction changes a final structured observation.

**Actors and authority** — Clinical staff, Record steward with the applicable operation grant and any target-level authority.

The prior structured value and the correction reason remain available through history. This feature has no established guarantee for simultaneous amendments, retries of changed requests or external payload retention. See WORK-AMB-718.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-757 Amend a final observation
  Scenario: Authorized operation
    Given a final structured observation with a reason for correction
    When I save a changed valid value
    Then an amended successor references the predecessor, which is voided with the correction reason

  Scenario: Boundary case
    Given the same current observation with its value and other details unchanged
    When I save it unchanged
    Then no predecessor is newly voided

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-758 Retrieve structured version history

[OBSERVED] Evidence includes version history and intermediate-version assertions.

The clinical service shall return the structured predecessor chain reachable from the supplied observation version.

**Actors and authority** — Record steward with the applicable operation grant and any target-level authority.

History starts at a stored version and walks toward earlier versions. A historical payload held externally requires separate retention evidence under WORK-AMB-718.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-758 Retrieve structured version history
  Scenario: Authorized operation
    Given a chain from original to intermediate to current
    When I request history for the current version
    Then all three versions and their original values are retrievable

  Scenario: Boundary case
    Given the same chain with the intermediate version supplied
    When I request history
    Then the intermediate version and original are returned

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they request this read
    Then no restricted record or count is returned
```

## WORK-FEAT-759 Withdraw a grouped observation

[OBSERVED] Evidence includes observation withdrawal and group cascade assertions.

The clinical service shall void active members of a group when the group is withdrawn by an authorized caller with a reason.

**Actors and authority** — Clinical staff, Record steward with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-759 Withdraw a grouped observation
  Scenario: Authorized operation
    Given an active group with two active members
    When I withdraw the group with a nonblank reason
    Then the group and both members are voided

  Scenario: Boundary case
    Given the same group in its active state
    When I request withdrawal with a blank reason
    Then the request fails and every active member remains active

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-760 Count matching observations

[OBSERVED] Evidence includes observation query and count parity assertions.

The clinical service shall return the unpaged observation count for the same supported filters as the corresponding list interaction.

**Actors and authority** — Clinical staff, Integration consumer with the applicable operation grant and any target-level authority.

Sorting and page bounds do not change the count. The assertions establish data-filter parity. Parity under restrictions across external endpoints remains open under WORK-AMB-716.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-760 Count matching observations
  Scenario: Authorized operation
    Given three active matching observations and one withdrawn match
    When I query one row and request the count using the default withdrawal filter
    Then one row is listed and the count is three

  Scenario: Boundary case
    Given the same records and a supported explicit inclusion of voided observations
    When I list and count with that option
    Then the unpaged match set and count both include the withdrawn record

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they request this read
    Then no restricted record or count is returned
```
