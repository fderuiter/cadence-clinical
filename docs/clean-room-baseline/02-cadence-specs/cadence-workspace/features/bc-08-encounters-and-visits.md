# Encounters and visits

These obligations apply when the corresponding interaction is admitted for the deployment and exposed through Workspace. The authoritative service owns the decision and state. Workspace presents the authorized result in the current effective scope. Tenant, study, site and blinding controls require verification under WORK-NFR-701. Verify direct and derivative disclosure as specified in WORK-AMB-716. Timing, retries and concurrent behavior require boundary-specific verification where the feature provides no guarantee.

## WORK-FEAT-746 Record an encounter

[OBSERVED] Evidence includes encounter service and required-field validation assertions.

The clinical service shall store an authorized encounter with a patient, type and valid occurrence time.

**Actors and authority** — Clinical staff, Integration consumer with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-746 Record an encounter
  Scenario: Authorized operation
    Given a known patient, permitted encounter type and valid occurrence time
    When I save an encounter for that patient
    Then the saved encounter retains the patient, type and occurrence time

  Scenario: Boundary case
    Given an encounter without a patient
    When I submit it
    Then validation fails and no encounter is created

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-747 Constrain visit linkage

[OBSERVED] Evidence includes encounter and visit validation assertions.

The clinical service shall accept explicit visit linkage only when the encounter shares the visit patient and occurs within the visit period.

**Actors and authority** — Clinical staff with the applicable operation grant and any target-level authority.

An open visit has no upper stop bound. Encounter occurrence is checked against visit bounds and the encounter validator also rejects future occurrence.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-747 Constrain visit linkage
  Scenario: Authorized operation
    Given a closed visit and an encounter for its patient occurring inside its period
    When I save the linked encounter
    Then the saved encounter points to that visit

  Scenario: Boundary case
    Given an encounter for a different patient or after the visit stop
    When I submit the link
    Then validation fails and the invalid link is absent

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-748 Assign a visit by policy

[OBSERVED] Evidence includes encounter save and visit assignment assertions.

The clinical service shall apply the configured automatic visit assignment policy when saving an encounter without an explicit visit.

**Actors and authority** — Clinical staff with the applicable operation grant and any target-level authority.

Assignment behavior includes disabled, existing visit only, or existing visit with creation on a miss. Explicit links remain subject to the subject and time checks.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-748 Assign a visit by policy
  Scenario: Authorized operation
    Given a policy to assign an existing visit and an eligible visit for the encounter patient
    When I save the encounter without an explicit visit
    Then the encounter is linked to the eligible visit

  Scenario: Boundary case
    Given a deployment with automatic assignment disabled
    When I save an otherwise valid encounter without an explicit visit
    Then the encounter is stored without a visit association

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-749 Maintain a visit period

[OBSERVED] Evidence includes visit validation and closure assertions.

The clinical service shall reject a visit period that would exclude any existing linked encounter.

**Actors and authority** — Clinical staff with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-749 Maintain a visit period
  Scenario: Authorized operation
    Given an open visit with an encounter inside the proposed closed period
    When I end the visit with the proposed stop
    Then the stop is stored and the visit leaves active results

  Scenario: Boundary case
    Given an open visit with a linked encounter after the proposed stop
    When I attempt to end the visit at that stop
    Then validation fails and the visit remains open

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-750 Maintain provider participation

[OBSERVED] Evidence includes encounter save and provider participation assertions.

The clinical service shall persist the authorized provider and role assignments supplied for an encounter.

**Actors and authority** — Clinical staff with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-750 Maintain provider participation
  Scenario: Authorized operation
    Given a recorded encounter and a valid provider and role
    When I add that participation to the encounter
    Then the encounter returns that provider in the assigned role

  Scenario: Boundary case
    Given an encounter with a recorded participation
    When I remove the participation
    Then the encounter no longer lists the assignment and the provider identity still exists

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-751 Filter encounter collections by target authority

[OBSERVED] Evidence includes encounter query and type-specific access assertions.

The clinical service shall exclude encounters outside the caller's view authority from a Workspace encounter collection that uses target filtering, including the patient cohort listing.

**Actors and authority** — Clinical staff, Integration consumer with the applicable operation grant and any target-level authority.

For direct retrieval, tested encounter-type denials reject access. Editing a type requires authority on both the stored type and the proposed type. The cohort listing assertion does not establish endpoint-wide count parity.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-751 Filter encounter collections by target authority
  Scenario: Authorized operation
    Given one permitted encounter and one restricted encounter for the same synthetic patient
    When I retrieve the patient's encounters through the cohort listing
    Then only the permitted encounter is present

  Scenario: Boundary case
    Given a patient with encounters exclusively of restricted types
    When I retrieve the cohort listing
    Then no restricted encounter is returned

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they request this read
    Then no restricted record or count is returned
```

## WORK-FEAT-752 Void and restore encounter participation

[OBSERVED] Evidence includes encounter lifecycle and cascade assertions.

The clinical service shall restore provider participations voided by the encounter withdrawal when an authorized steward restores that encounter.

**Actors and authority** — Record steward with the applicable operation grant and any target-level authority.

The void operation records a reason and also cascades to contained observations. Restore checks must account for independently withdrawn descendants.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-752 Void and restore encounter participation
  Scenario: Authorized operation
    Given an encounter with one active participation and one independently withdrawn participation
    When I void the encounter with a reason and then restore it
    Then the formerly active participation returns and the independently withdrawn one remains withdrawn

  Scenario: Boundary case
    Given an active encounter and no reason
    When I request encounter withdrawal
    Then the request fails and the encounter stays active

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```
