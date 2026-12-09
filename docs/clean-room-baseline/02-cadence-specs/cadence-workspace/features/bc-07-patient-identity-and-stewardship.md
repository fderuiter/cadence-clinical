# Patient identity and stewardship

These obligations apply when the corresponding interaction is admitted for the deployment and exposed through Workspace. The authoritative service owns the decision and state. Workspace presents the authorized result in the current effective scope. Tenant, study, site and blinding controls require verification under WORK-NFR-701. Verify direct and derivative disclosure as specified in WORK-AMB-716. Timing, retries and concurrent behavior require boundary-specific verification where the feature provides no guarantee.

## WORK-FEAT-739 Register a patient

[OBSERVED] Evidence includes registration validation and patient save assertions.

The clinical service shall store the new identity when its demographics and identifiers pass registration validation.

**Actors and authority** — Clinical staff with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-739 Register a patient
  Scenario: Authorized operation
    Given a registration with a synthetic name and one valid identifier
    When I submit the registration
    Then one patient identity is returned with the submitted identifier

  Scenario: Boundary case
    Given the same registration without any identifier
    When I submit it
    Then validation fails and no patient is registered

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-740 Validate identifier values

[OBSERVED] Evidence includes identifier format and check validation assertions.

The clinical service shall reject an identifier value that fails its configured type validation.

**Actors and authority** — Clinical staff with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-740 Validate identifier values
  Scenario: Authorized operation
    Given an identifier type with a configured format
    When I save an identifier matching the format
    Then the identifier is accepted for further registration processing

  Scenario: Boundary case
    Given an identifier of that type containing only spaces
    When I save it
    Then validation fails and the identifier is unavailable for active lookup

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-741 Enforce identifier uniqueness policy

[OBSERVED] Evidence includes identifier uniqueness and location validation assertions.

The clinical service shall reject reuse of an active identifier when the configured type prohibits reuse in the matching scope.

**Actors and authority** — Clinical staff with the applicable operation grant and any target-level authority.

Uniqueness applies to the type and identifier value under the configured scope. Coverage for simultaneous competing registrations remains open.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-741 Enforce identifier uniqueness policy
  Scenario: Authorized operation
    Given a type permitting reuse across locations and an active identifier at location North
    When I register a second patient with the same value and type at location South
    Then both patient identities remain distinct

  Scenario: Boundary case
    Given the same synthetic value under a type requiring uniqueness across locations
    When I attempt the second registration
    Then the duplicate is rejected and the first association is preserved

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-742 Select a preferred identifier

[OBSERVED] Evidence includes patient validation and preference assertions.

The clinical service shall honor an explicit active preferred identifier when saving a valid patient identity.

**Actors and authority** — Clinical staff with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-742 Select a preferred identifier
  Scenario: Authorized operation
    Given a patient with two active identifiers of types that permit both values
    When I save the record designating one of them as preferred
    Then that identifier is returned as preferred

  Scenario: Boundary case
    Given a registration with a single valid active identifier and no stated preference
    When I save the registration
    Then the sole active identifier is preferred

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-743 Find patient candidates

[OBSERVED] Evidence includes patient search and distinct count assertions.

The clinical service shall return active patient candidates matching the supplied name or identifier search criteria.

**Actors and authority** — Clinical staff, Integration consumer with the applicable operation grant and any target-level authority.

Candidate matching is deployment-configurable. The result may be ambiguous even for an exact identifier. The caller selects a record using its patient identity.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-743 Find patient candidates
  Scenario: Authorized operation
    Given two active patients sharing a value under a non-unique policy and one voided match
    When I search by that identifier with a query meeting the configured search threshold
    Then the result identifies both active candidates and excludes the voided one

  Scenario: Boundary case
    Given a candidate with two matching versions of its name
    When I search and request the corresponding count
    Then the patient contributes one candidate and one count

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they request this read
    Then no restricted record or count is returned
```

## WORK-FEAT-744 Withdraw a patient identifier

[OBSERVED] Evidence includes identifier withdrawal and lookup assertions.

The clinical service shall void an active identifier on receipt of a nonblank withdrawal reason from an authorized steward.

**Actors and authority** — Record steward with the applicable operation grant and any target-level authority.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-744 Withdraw a patient identifier
  Scenario: Authorized operation
    Given a patient with two active identifiers and neither shared with another patient
    When I withdraw one identifier with a reason
    Then the withdrawn identifier is excluded from routine lookup and the other still resolves the patient

  Scenario: Boundary case
    Given an active identifier and a blank withdrawal reason
    When I request withdrawal
    Then the request fails and the identifier remains active

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```

## WORK-FEAT-745 Consolidate duplicate identities

[OBSERVED] Evidence includes consolidation, reassociation and attribution assertions.

The clinical service shall make the selected survivor the subject of the duplicate's reassociated clinical records when consolidation succeeds.

**Actors and authority** — Record steward with the applicable operation grant and any target-level authority.

The operation transfers in-scope encounters, visits and independently recorded observations, and preserves group membership. Consolidation evidence includes recorded moved links. Review conflict handling and concurrent merges before assigning replay or atomicity guarantees.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-745 Consolidate duplicate identities
  Scenario: Authorized operation
    Given two distinct duplicates with a visit, two encounters and a grouped observation on the identity to be superseded
    When I consolidate them using the other identity as survivor
    Then the duplicate is voided and the survivor owns the visit and encounters with the observation hierarchy preserved

  Scenario: Boundary case
    Given a single patient submitted as both survivor and duplicate
    When I request consolidation
    Then the operation fails and no record is reassociated

  Scenario: Operation grant is absent
    Given an authenticated caller without the required operation grant
    When they submit this change
    Then the operation is denied and no requested clinical change is committed
```
