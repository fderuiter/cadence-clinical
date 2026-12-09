# Oversight and retention

The actors below require current operation and scope authority. Apply ALLO-FEAT-722 and ALLO-FEAT-724 at protected effects and delivery. Audit material changes and regulated disclosures under ALLO-FEAT-731. Titles identify the acceptance scope.

## ALLO-FEAT-726 Retrieve an assignment

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Site staff or integration.

When an authorized reader supplies a matching scoped pseudonym, the allocation module shall return the assignment projection permitted by the policy and contract version.

**Boundary outcome.** The module shall return a scoped lookup failure with zero assignment records when no assignment matches in the authorized scope.

```gherkin
Feature: Retrieve an assignment
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authorized reader supplies a matching scoped pseudonym
    Then the module will return the assignment projection permitted by the policy and contract version
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When no assignment matches in the authorized scope
    Then the module will return a scoped lookup failure with zero assignment records
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to retrieve an assignment
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-727 List participants

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Site staff or monitor.

When a reader with one site grant queries a study participant list, the allocation module shall return only matching records and counts within the grant.

**Boundary outcome.** The module shall return an empty result when the filter has no authorized matches.

```gherkin
Feature: List participants
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a reader with one site grant queries a study participant list
    Then the module will return only matching records and counts within the grant
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the filter has no authorized matches
    Then the module will return an empty result
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to list participants
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-728 Export scoped participant records

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Export reviewer.

When an authorized reviewer filters participants and chooses a supported format, the allocation module shall export only matching authorized records and fields.

**Boundary outcome.** The module shall apply identical scope and disclosure rules within each group when the reviewer selects supported grouped output.

```gherkin
Feature: Export scoped participant records
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authorized reviewer filters participants and chooses a supported format
    Then the module will export only matching authorized records and fields
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the reviewer selects supported grouped output
    Then the module will apply identical scope and disclosure rules within each group
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to export scoped participant records
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-729 Report scoped allocation statistics

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Monitor.

When an authorized reviewer requests an allocation summary at a declared cutoff, the allocation module shall report permitted statistics for the authorized population at that cutoff.

**Boundary outcome.** The module shall withhold restricted statistics and counts when the reviewer lacks authority to see arm-level statistics.

```gherkin
Feature: Report scoped allocation statistics
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authorized reviewer requests an allocation summary at a declared cutoff
    Then the module will report permitted statistics for the authorized population at that cutoff
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the reviewer lacks authority to see arm-level statistics
    Then the module will withhold restricted statistics and counts
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to report scoped allocation statistics
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-730 Retrieve scoped audit evidence

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Audit reviewer.

When a reviewer with detailed audit authority requests evidence for the granted study, the allocation module shall return the permitted details for recorded events.

**Boundary outcome.** The module shall withhold detailed events and restricted assignment values when the reviewer holds only summary audit authority.

```gherkin
Feature: Retrieve scoped audit evidence
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When a reviewer with detailed audit authority requests evidence for the granted study
    Then the module will return the permitted details for recorded events
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the reviewer holds only summary audit authority
    Then the module will withhold detailed events and restricted assignment values
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to retrieve scoped audit evidence
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-731 Reconstruct decision history

[RECOMMENDED STANDARD] ICH E6(R3) intended-use assurance, traceability or participant protection supplies the control. See the open policy decisions in the ambiguity register.

**Actor.** Records reviewer.

When an authorized reviewer examines an enrollment followed by correction, design change and export, the allocation module shall reconstruct original decision inputs, effective design and attributable changes.

**Boundary outcome.** The module shall reconcile the same original and changed values and ordered events when the chain is restored from a retained copy.

```gherkin
Feature: Reconstruct decision history
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an authorized reviewer examines an enrollment followed by correction, design change and export
    Then the module will reconstruct original decision inputs, effective design and attributable changes
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When the chain is restored from a retained copy
    Then the module will reconcile the same original and changed values and ordered events
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to reconstruct decision history
    Then the module denies the request with zero unauthorized changes or disclosures
```

## ALLO-FEAT-732 Evaluate archive retention

[OBSERVED] Interaction, validation or transition evidence supports the core outcome. Canonical safeguards apply at the protected boundary.

**Actor.** Records owner or scheduled service.

When an archived study reaches an approved reminder due date, the allocation module shall issue an operational reminder to eligible recipients under the effective disclosure policy.

**Boundary outcome.** The module shall defer disposition and retain the record chain when an archived study reaches disposition eligibility with a hold or without verified evidence retention.

```gherkin
Feature: Evaluate archive retention
  Scenario: Authorized operation
    Given the current actor has operation and scope authority
    When an archived study reaches an approved reminder due date
    Then the module will issue an operational reminder to eligible recipients under the effective disclosure policy
  Scenario: Boundary case
    Given the applicable study and operating policy are in force
    When an archived study reaches disposition eligibility with a hold or without verified evidence retention
    Then the module will defer disposition and retain the record chain
  Scenario: Scope or permission denied
    Given the requester lacks the required operation or scope grant
    When the requester attempts to evaluate archive retention
    Then the module denies the request with zero unauthorized changes or disclosures
```
