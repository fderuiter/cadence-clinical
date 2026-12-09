# Terminology selection and maintenance

These obligations apply when the corresponding interaction is admitted for the deployment and exposed through Workspace. The authoritative service owns the decision and state. Workspace presents the authorized result in the current effective scope. Tenant, study, site and blinding controls require verification under WORK-NFR-701. Verify direct and derivative disclosure as specified in WORK-AMB-716. Timing, retries and concurrent behavior require boundary-specific verification where the feature provides no guarantee.

## WORK-FEAT-761 Find concepts by locale

[OBSERVED] Evidence includes localized lookup assertions.

The authoritative service shall return matching national and language-wide names for a language-and-country query.

**Actors and authority** — Clinical staff, Integration consumer. The operation requires the applicable grant or configured worker authority.

Locale controls label matching. Search ranking and endpoint pagination remain open.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-761 Find concepts by locale
  Scenario: Authorized operation
    Given a matching national label and a matching language-wide label
    When the caller searches in that national locale
    Then both concepts are returned

  Scenario: Boundary case
    Given the same labels and a label confined to another country
    When the caller repeats the search
    Then the other country's label alone produces no match

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no restricted result is disclosed
```

## WORK-FEAT-762 Maintain preferred concept names

[OBSERVED] Evidence includes name maintenance and validation assertions.

The authoritative service shall provide one preferred label per locale with a usable name after an accepted concept save.

**Actors and authority** — Record steward. The operation requires the applicable grant or configured worker authority.

Name constraints are evaluated within locale. Label changes do not change concept identity.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-762 Maintain preferred concept names
  Scenario: Authorized operation
    Given a valid concept with an explicitly preferred label
    When the steward saves it
    Then that label is returned as preferred

  Scenario: Boundary case
    Given a valid locale with one usable label and no explicit preference
    When the steward saves it
    Then the usable label becomes preferred

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```

## WORK-FEAT-763 Filter retired concepts

[OBSERVED] Evidence includes retirement-aware listing assertions.

The authoritative service shall omit retired concepts from a listing with explicit active-only selection.

**Actors and authority** — Clinical staff, Integration consumer. The operation requires the applicable grant or configured worker authority.

Set the retirement filter explicitly. Defaults differ by interaction.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-763 Filter retired concepts
  Scenario: Authorized operation
    Given an active concept and a retired concept
    When the caller selects active-only listing
    Then only the active concept is returned

  Scenario: Boundary case
    Given the same concepts and a supported inclusion option
    When the caller requests inclusion of retired concepts
    Then both concepts are returned

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no restricted result is disclosed
```

## WORK-FEAT-764 Prevent self-referential coded answers

[OBSERVED] Evidence includes coded answer validation assertions.

The authoritative service shall reject a coded concept configured as its own answer.

**Actors and authority** — Record steward. The operation requires the applicable grant or configured worker authority.

A configured answer list describes selection metadata. Runtime enforcement on every intake is unverified.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-764 Prevent self-referential coded answers
  Scenario: Authorized operation
    Given a coded concept and a distinct valid answer
    When the steward saves the answer association
    Then the configured answer is retrievable

  Scenario: Boundary case
    Given a coded concept proposed as its own answer
    When the steward saves the association
    Then validation rejects it and the self-association is absent

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```

## WORK-FEAT-765 Retrieve numeric concept metadata

[OBSERVED] Evidence includes numeric concept save and retrieval assertions.

The authoritative service shall return stored unit metadata when an authorized caller retrieves a numeric concept carrying units.

**Actors and authority** — Clinical staff, Record steward. The operation requires the applicable grant or configured worker authority.

Units describe the value context. Conversion and numeric validation are separate, with absolute limits covered by WORK-FEAT-754.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-765 Retrieve numeric concept metadata
  Scenario: Authorized operation
    Given a saved numeric concept with unit label mmol/L
    When the caller retrieves numeric metadata
    Then the result includes mmol/L

  Scenario: Boundary case
    Given an identifier with no matching numeric definition
    When the caller retrieves numeric metadata
    Then no numeric definition is returned

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no restricted result is disclosed
```

## WORK-FEAT-766 Resolve a unique reference mapping

[OBSERVED] Evidence includes reference mapping lookup assertions.

The authoritative service shall return the unique eligible concept matching the submitted source and code on single-result lookup.

**Actors and authority** — Integration consumer, Record steward. The operation requires the applicable grant or configured worker authority.

An unmatched mapping yields no result. Eligibility depends on the operation's retirement selector. Mapping alone establishes no exchange profile.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-766 Resolve a unique reference mapping
  Scenario: Authorized operation
    Given one active concept mapped to code SYN-7 in a selected vocabulary
    When the caller requests single-result resolution
    Then the mapped concept is returned

  Scenario: Boundary case
    Given two active concepts mapped to the same source and code
    When the caller requests single-result resolution
    Then ambiguity is reported instead of returning a selected concept

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no restricted result is disclosed
```
