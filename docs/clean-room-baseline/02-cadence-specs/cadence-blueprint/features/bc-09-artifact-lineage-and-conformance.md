# Artifact lineage and conformance


Apply study and artifact authority, tenant isolation and blinded projections under BLUE-NFR-701. The exchange workflow binds each request to a fixed set of input revisions. Retry and publication controls are in BLUE-WF-705 and BLUE-WF-706.

## BLUE-FEAT-772 Link outputs to source revisions

[INFERRED: Medium] Artifact declarations and annotations provide partial version and identifier evidence. 

**Actor and inputs** · Standards steward with study permission supplies an artifact and the revisions used to generate it.

**Requirement** · The study metadata service shall associate the artifact with the exact input revisions used for the authorized request.

**Outcome** · On success, lineage resolves to the selected study, definition and profile revisions. On invalid input, the report is marked as having incomplete lineage.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-772 Link outputs to source revisions
  Scenario: Authorized request
    Given an authorized standards steward supplies an artifact and the revisions used to generate it
    When the actor requests link outputs to source revisions
    Then lineage resolves to the selected study, definition and profile revisions
  Scenario: Alternative case
    Given two outputs share the same design but use different terminology releases
    When an authorized actor requests link outputs to source revisions
    Then each lineage record identifies its own terminology release
  Scenario: Failure case
    Given the exact rule release cannot be identified for a report
    When an authorized actor requests link outputs to source revisions
    Then the report is marked as having incomplete lineage
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests link outputs to source revisions
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```

## BLUE-FEAT-773 Report mapping and semantic loss

[INFERRED: Medium] Mapping inputs and incomplete origin references support explicit loss accounting as a candidate. 

**Actor and inputs** · Standards steward with study permission supplies a handoff with mapped and unsupported references.

**Requirement** · The study metadata service shall assign an explicit outcome to each requested reference for the authorized request.

**Outcome** · On success, mapped references resolve to targets and unsupported references carry a reason. On invalid input, reconciliation fails and the handoff remains incomplete.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-773 Report mapping and semantic loss
  Scenario: Authorized request
    Given an authorized standards steward supplies a handoff with mapped and unsupported references
    When the actor requests report mapping and semantic loss
    Then mapped references resolve to targets and unsupported references carry a reason
  Scenario: Alternative case
    Given a declared mapping changes an allowed unit
    When an authorized actor requests report mapping and semantic loss
    Then the outcome records the original unit, target unit and approved rule
  Scenario: Failure case
    Given a requested occurrence disappears from every outcome
    When an authorized actor requests report mapping and semantic loss
    Then reconciliation fails and the handoff remains incomplete
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests report mapping and semantic loss
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```

## BLUE-FEAT-774 Distinguish structural and rule results

[OBSERVED] Demonstration checks separate artifact structure from standards rule evaluation. 

**Actor and inputs** · Standards steward with study permission supplies a structurally valid artifact and a selected rule set.

**Requirement** · The study metadata service shall report structural and rule validation as separate outcomes for the same artifact revision for the authorized request.

**Outcome** · On success, the report identifies both checks, their versions and their results. On invalid input, the rule check is marked not run and cannot count as passing.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-774 Distinguish structural and rule results
  Scenario: Authorized request
    Given an authorized standards steward supplies a structurally valid artifact and a selected rule set
    When the actor requests distinguish structural and rule results
    Then the report identifies both checks, their versions and their results
  Scenario: Alternative case
    Given a structurally valid artifact fails a rule
    When an authorized actor requests distinguish structural and rule results
    Then the report shows structural success and a rule finding
  Scenario: Failure case
    Given the selected rule set is unavailable
    When an authorized actor requests distinguish structural and rule results
    Then the rule check is marked not run and cannot count as passing
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests distinguish structural and rule results
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```

## BLUE-FEAT-775 Review revision impact

[INFERRED: Medium] Corrected design and reusable templates suggest revision impact review without proving propagation. 

**Actor and inputs** · Standards steward with study permission supplies a baseline and a revision changing a shared response code.

**Requirement** · The study metadata service shall identify each dependent artifact affected by the revision for the authorized request.

**Outcome** · On success, all three occurrences remain traceable and dependent artifacts are marked stale until reconciled. On invalid input, the late result cannot be published as current.

**Consistency and audit** · Apply the input binding and retry contract in BLUE-WF-705. Results carry the selected input versions. The proposed review history records the actor, study, request, outcome and artifact revision when present. Denied requests create no study artifact or outward event.

```gherkin
Feature: BLUE-FEAT-775 Review revision impact
  Scenario: Authorized request
    Given an authorized standards steward supplies a baseline and a revision changing a shared response code
    When the actor requests review revision impact
    Then all three occurrences remain traceable and dependent artifacts are marked stale until reconciled
  Scenario: Alternative case
    Given an independent definition was unchanged
    When an authorized actor requests review revision impact
    Then its identity and unaffected status are preserved
  Scenario: Failure case
    Given a late result represents the older revision
    When an authorized actor requests review revision impact
    Then the late result cannot be published as current
  Scenario: Unauthorized request
    Given the actor lacks permission for the selected study revision
    When the actor requests review revision impact
    Then no restricted content, identifier, or count is exposed
    And no study artifact or outward event is created
```
