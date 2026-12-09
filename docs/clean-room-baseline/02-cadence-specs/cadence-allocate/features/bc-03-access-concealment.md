# Access and concealment

The actors below require current operation and scope authority. Apply ALLO-FEAT-722 and ALLO-FEAT-724 at protected effects and delivery. Audit material changes and regulated disclosures under ALLO-FEAT-731. Titles identify the acceptance scope.

## ALLO-FEAT-720 Manage study grants

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Access administrator.

When an administrator grants a permitted operation for a study, the allocation module shall make that operation available within the granted study scope.

**Boundary outcome.** The module shall deny access absent a separate grant when the grantee attempts the operation in an unrelated study.

```gherkin
Feature: Manage study grants
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an administrator grants a permitted operation for a study
    Then the module will make that operation available within the granted study scope
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the grantee attempts the operation in an unrelated study
    Then the module will deny access absent a separate grant
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to manage study grants
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-721 Delegate site operations

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Access administrator.

When a site-local grant permits participant lookup at one site, the allocation module shall allow scoped lookup at the granted site.

**Boundary outcome.** The module shall allow lookup across that study only under that delegation when a study-wide delegation exists for the same operation.

```gherkin
Feature: Delegate site operations
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a site-local grant permits participant lookup at one site
    Then the module will allow scoped lookup at the granted site
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When a study-wide delegation exists for the same operation
    Then the module will allow lookup across that study only under that delegation
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to delegate site operations
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-722 Enforce current operation authority

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** All principals.

When a reviewer with summary audit authority requests summary evidence, the allocation module shall return the authorized projection.

**Boundary outcome.** The module shall deny the operation with zero restricted content when the reviewer requests detailed audit or loses access before the protected effect.

```gherkin
Feature: Enforce current operation authority
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a reviewer with summary audit authority requests summary evidence
    Then the module will return the authorized projection
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the reviewer requests detailed audit or loses access before the protected effect
    Then the module will deny the operation with zero restricted content
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to enforce current operation authority
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-723 Version authenticated integration

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Integration.

When an authenticated integration submits eligible enrollment under a supported contract version, the allocation module shall return the versioned result with the arm field only when the version and disclosure policy permit it.

**Boundary outcome.** The module shall refuse the request without an assignment or protected details when the version is unsupported or the site is outside the grant.

```gherkin
Feature: Version authenticated integration
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authenticated integration submits eligible enrollment under a supported contract version
    Then the module will return the versioned result with the arm field only when the version and disclosure policy permit it
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the version is unsupported or the site is outside the grant
    Then the module will refuse the request without an assignment or protected details
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to version authenticated integration
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-724 Enforce allocation concealment

[RECOMMENDED STANDARD] ICH E6(R3) intended-use assurance, traceability or participant protection supplies the control. See the open policy decisions in the ambiguity register.

**Actor.** Sponsor blinding owner.

When an authorized caller has enrollment or retrieval rights and a masked study policy, the allocation module shall exclude all treatment and prospective allocation information restricted by policy.

**Boundary outcome.** The module shall apply the approved suppression or deny that projection when an export or aggregate can reveal the assignment through counts or small cells.

```gherkin
Feature: Enforce allocation concealment
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authorized caller has enrollment or retrieval rights and a masked study policy
    Then the module will exclude all treatment and prospective allocation information restricted by policy
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an export or aggregate can reveal the assignment through counts or small cells
    Then the module will apply the approved suppression or deny that projection
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to enforce allocation concealment
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-725 Authorize emergency unblinding

[RECOMMENDED STANDARD] ICH E6(R3) intended-use assurance, traceability or participant protection supplies the control. See the open policy decisions in the ambiguity register.

**Actor.** Emergency clinician.

When a current eligible requester has a policy-valid emergency reason and required approval for one participant, the allocation module shall disclose only the approved assignment to the authorized recipient and record the disclosure.

**Boundary outcome.** The module shall deny the request with zero treatment disclosure and zero treatment-bearing notices when the reason, required approval or current authority is absent.

```gherkin
Feature: Authorize emergency unblinding
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a current eligible requester has a policy-valid emergency reason and required approval for one participant
    Then the module will disclose only the approved assignment to the authorized recipient and record the disclosure
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the reason, required approval or current authority is absent
    Then the module will deny the request with zero treatment disclosure and zero treatment-bearing notices
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to authorize emergency unblinding
    Then the module denies the request with zero unauthorized changes or disclosures
```
