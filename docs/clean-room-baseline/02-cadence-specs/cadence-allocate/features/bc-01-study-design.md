# Study design

The actors below require current operation and scope authority. Apply ALLO-FEAT-722 and ALLO-FEAT-724 at protected effects and delivery. Audit material changes and regulated disclosures under ALLO-FEAT-731. Titles identify the acceptance scope.

## ALLO-FEAT-701 Define study sites

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Study administrator.

When an authorized administrator submits a draft study with two valid existing Cadence Atlas site references, the allocation module shall expose both bound references within the study. Only Cadence Atlas can create the referenced sites or change their activation.

**Boundary outcome.** The module shall reject the foreign reference with zero changes to that site when the draft references a site owned by another study.

```gherkin
Feature: Define study sites
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authorized administrator submits a draft study with two valid sites
    Then the module will expose both sites within the study
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the draft references a site owned by another study
    Then the module will reject the foreign reference with zero changes to that site
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to define study sites
    Then the module denies the request with zero unauthorized changes or disclosures

  Scenario: Activation does not follow local design binding
    Given an authorized allocation administrator bound an existing East site to Blueprint revision 9 and East has a greenlight for revision 8 only
    When the administrator requests admission through that binding
    Then admission is denied and the authoritative site state remains unchanged
```

## ALLO-FEAT-702 Configure arms

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Statistician.

When a statistician saves two distinct protocol arms with valid positive relative weights, the allocation module shall retain the arm and weight pairs in the draft.

**Boundary outcome.** The module shall refuse the change and preserve the prior pairs when an arm is repeated or its weight is zero.

```gherkin
Feature: Configure arms
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a statistician saves two distinct protocol arms with valid positive relative weights
    Then the module will retain the arm and weight pairs in the draft
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an arm is repeated or its weight is zero
    Then the module will refuse the change and preserve the prior pairs
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to configure arms
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-703 Configure strata

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Statistician.

When a statistician defines categorical levels, numeric intervals and a site partition setting, the allocation module shall retain the configured factor domains and site setting.

**Boundary outcome.** The module shall refuse the proposed definition when an interval has reversed bounds.

```gherkin
Feature: Configure strata
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a statistician defines categorical levels, numeric intervals and a site partition setting
    Then the module will retain the configured factor domains and site setting
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an interval has reversed bounds
    Then the module will refuse the proposed definition
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to configure strata
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-704 Validate allocation design

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Study administrator.

When an administrator submits a complete draft with valid arms, sites, capacity and factors, the allocation module shall report readiness for setup.

**Boundary outcome.** The module shall identify the missing setting within caller scope and withhold readiness when a required strategy input or setting is absent.

```gherkin
Feature: Validate allocation design
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an administrator submits a complete draft with valid arms, sites, capacity and factors
    Then the module will report readiness for setup
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When a required strategy input or setting is absent
    Then the module will identify the missing setting within caller scope and withhold readiness
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to validate allocation design
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-705 Initialize test enrollment

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Study administrator.

When an administrator starts or resets a draft or test study run, the allocation module shall initialize an empty test enrollment set for the selected design.

**Boundary outcome.** The module shall deny the reset and preserve live assignments when an administrator attempts a reset from live state.

```gherkin
Feature: Initialize test enrollment
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an administrator starts or resets a draft or test study run
    Then the module will initialize an empty test enrollment set for the selected design
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an administrator attempts a reset from live state
    Then the module will deny the reset and preserve live assignments
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to initialize test enrollment
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-706 Activate live enrollment

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Study administrator.

When an administrator activates a valid draft or test study that meets the effective approval policy, the allocation module shall open live enrollment against one effective version with zero test assignments visible in live views.

**Boundary outcome.** The module shall refuse the transition with existing assignments preserved when an already live study receives an activation request.

```gherkin
Feature: Activate live enrollment
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an administrator activates a valid draft or test study that meets the effective approval policy
    Then the module will open live enrollment against one effective version with zero test assignments visible in live views
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an already live study receives an activation request
    Then the module will refuse the transition with existing assignments preserved
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to activate live enrollment
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-707 Control enrollment lock

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Study administrator.

When an administrator locks a live study, the allocation module shall block new assignments while the lock is effective.

**Boundary outcome.** The module shall resume enrollment with existing assignments preserved when an authorized administrator reopens the locked study.

```gherkin
Feature: Control enrollment lock
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an administrator locks a live study
    Then the module will block new assignments while the lock is effective
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an authorized administrator reopens the locked study
    Then the module will resume enrollment with existing assignments preserved
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to control enrollment lock
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-708 Manage study archival

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Study administrator.

When an administrator archives a live or locked study with an approved retention date, the allocation module shall record archived status and block new allocations.

**Boundary outcome.** The module shall restore live status and clear its archive date when an administrator reactivates an eligible archive.

```gherkin
Feature: Manage study archival
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an administrator archives a live or locked study with an approved retention date
    Then the module will record archived status and block new allocations
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an administrator reactivates an eligible archive
    Then the module will restore live status and clear its archive date
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to manage study archival
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-709 Version design amendments

[RECOMMENDED STANDARD] ICH E6(R3) intended-use assurance, traceability or participant protection supplies the control. See the open policy decisions in the ambiguity register.

**Actor.** Trial design owner.

When the study permits a versioned amendment and its exact version is approved, the allocation module shall apply the amendment only from its recorded effective boundary.

**Boundary outcome.** The module shall bind the decision to one complete effective version or refuse if the ordering is unresolved when an allocation races activation of the successor.

```gherkin
Feature: Version design amendments
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When the study permits a versioned amendment and its exact version is approved
    Then the module will apply the amendment only from its recorded effective boundary
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an allocation races activation of the successor
    Then the module will bind the decision to one complete effective version or refuse if the ordering is unresolved
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to version design amendments
    Then the module denies the request with zero unauthorized changes or disclosures
```
