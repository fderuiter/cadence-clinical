# Access and discovery

The scope, authority, consistency and audit rules in the [interaction contract](../04-workflows-and-contracts.md) apply to each feature.

## ATLA-FEAT-751 Evaluate scoped authority

**Origin** [OBSERVED] + [RECOMMENDED STANDARD] · Study delegation and object access assertions with deny-by-default baseline. Candidate conditions require deployment verification.

**Requirement** Cadence Atlas shall deny an operation unless current grants cover the actor, action, target and scope.

**Authority** Authorized service requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Evaluate inherited, direct and group-mediated grants under the effective scope policy. Reevaluate after relocation, inheritance changes or group revocation.

Related contract or decision · ATLA-AMB-717.

```gherkin
Feature: Evaluate scoped authority
  Scenario: Authorized outcome
    Given a permitted authorized service in the selected scope
    When the actor attempts to evaluate a group member with the required operation and study grant
    Then only the eligible operation is allowed

  Scenario: Boundary condition
    Given study access or operation permission is missing
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-752 Inspect effective grants

**Origin** [OBSERVED] · Study delegation and object access assertions with deny-by-default baseline.

**Requirement** Cadence Atlas shall distinguish direct and inherited grants in authorized permission readback.

**Authority** Security administrator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Inspect effective grants
  Scenario: Authorized outcome
    Given a permitted security administrator in the selected scope
    When the actor attempts to inspect an object with both sources of grants
    Then the output separates local from inherited grants and shows inheritance status

  Scenario: Boundary condition
    Given the caller lacks permission-inspection authority
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-753 Update object grants

**Origin** [OBSERVED] · Study delegation and object access assertions with deny-by-default baseline.

**Requirement** Cadence Atlas shall apply an authorized operation-specific direct grant to subsequent access decisions.

**Authority** Security administrator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Update object grants
  Scenario: Authorized outcome
    Given a permitted security administrator in the selected scope
    When the actor attempts to grant edit while preserving existing read authority
    Then an eligible grantee can edit the selected object

  Scenario: Boundary condition
    Given the requested grantee or operation is outside delegation authority
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-754 Change inheritance

**Origin** [OBSERVED] · Study delegation and object access assertions with deny-by-default baseline.

**Requirement** Cadence Atlas shall recompute effective grants after an authorized inheritance change.

**Authority** Security administrator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Change inheritance
  Scenario: Authorized outcome
    Given a permitted security administrator in the selected scope
    When the actor attempts to disable inheritance on an item with inherited-only read
    Then subsequent reads by the inherited-only reader are denied

  Scenario: Boundary condition
    Given the actor lacks permission-management authority
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-755 Browse authorized hierarchy

**Origin** [OBSERVED] · Search, hierarchy, paging, count and facet assertions.

**Requirement** Cadence Atlas shall return an authorized page of items under the selected real or configured filing node.

**Authority** Reviewer requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Browse authorized hierarchy
  Scenario: Authorized outcome
    Given a permitted reviewer in the selected scope
    When the actor attempts to browse a node with readable and restricted documents
    Then only matching readable entries are listed

  Scenario: Boundary condition
    Given the node is outside the permitted scope
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no protected output is disclosed

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-756 Search authorized documents

**Origin** [OBSERVED] · Search, hierarchy, paging, count and facet assertions.

**Requirement** Cadence Atlas shall return only readable documents satisfying the supported text and metadata predicates.

**Authority** Reviewer requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Use a deterministic sort with an identity tie-breaker. The same authorized match set feeds rows, excerpts, totals and facets.

```gherkin
Feature: Search authorized documents
  Scenario: Authorized outcome
    Given a permitted reviewer in the selected scope
    When the actor attempts to search for a matching term and filter on a filing attribute
    Then matching permitted rows and excerpts appear in deterministic order

  Scenario: Boundary condition
    Given a matching document is forbidden
    When this operation is attempted
    Then the forbidden record contributes no row, excerpt or count

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-757 Compute search totals

**Origin** [OBSERVED] · Search, hierarchy, paging, count and facet assertions.

**Requirement** Cadence Atlas shall count distinct readable matches independently of page size.

**Authority** Reviewer requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

For predicate \(q\) and caller \(u\), the total is \(\lvert\{d:q(d)\land permit(u,d)\}\rvert\). Restricted-only results yield zero.

```gherkin
Feature: Compute search totals
  Scenario: Authorized outcome
    Given a permitted reviewer in the selected scope
    When the actor attempts to request one row from three readable matches and one restricted match
    Then the total is three

  Scenario: Boundary condition
    Given all matches are restricted
    When this operation is attempted
    Then the total is zero

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-758 Compute search facets

**Origin** [OBSERVED] · Search, hierarchy, paging, count and facet assertions.

**Requirement** Cadence Atlas shall derive each facet count only from readable matches.

**Authority** Reviewer requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Compute search facets
  Scenario: Authorized outcome
    Given a permitted reviewer in the selected scope
    When the actor attempts to request a facet present on a readable match and another present only on a restricted match
    Then only the readable bucket and its count are returned

  Scenario: Boundary condition
    Given the requested facet is unsupported
    When this operation is attempted
    Then the facet is rejected without buckets

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-759 Refresh discovery

**Origin** [OBSERVED] · Search, hierarchy, paging, count and facet assertions.

**Requirement** Cadence Atlas shall publish a refreshed discovery view consistent with the committed changes in the selected scope.

**Authority** Search administrator or service requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Discovery freshness may lag. Current authorization governs every disclosure even while index changes are pending.

Related contract or decision · ATLA-WF-706.

```gherkin
Feature: Refresh discovery
  Scenario: Authorized outcome
    Given a permitted search administrator in the selected scope
    When the actor attempts to complete refresh after a metadata correction
    Then the new value matches and the replaced value no longer matches

  Scenario: Boundary condition
    Given an unauthorized actor requests a rebuild
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```

## ATLA-FEAT-760 Mask protected assignments

**Origin** [OBSERVED] · Operational reporting and disclosure surfaces.

**Requirement** Cadence Atlas shall withhold protected assignment values across routine study projections.

**Authority** Monitor requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

```gherkin
Feature: Mask protected assignments
  Scenario: Authorized outcome
    Given a permitted monitor in the selected scope
    When the actor attempts to read a blinded case in routine journal, results and report views
    Then the protected value and signals derived from it are absent

  Scenario: Boundary condition
    Given a blinded caller requests a restricted assignment attribute
    When this operation is attempted
    Then the protected attribute and derived signals are withheld

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no protected output is disclosed
```

## ATLA-FEAT-761 Disclose one assignment

**Origin** [OBSERVED] · Operational reporting and disclosure surfaces.

**Requirement** Cadence Atlas shall release the selected assignment only with dedicated authority and a policy-required reason.

**Authority** Disclosure operator requires the operation grant and all applicable tenant, study and site scope grants. Apply the study blinding policy to protected attributes.

Protect assignment details independently in custody evidence. Record the actor, reason, target and policy decision before releasing content.

Related contract or decision · ATLA-AMB-703.

```gherkin
Feature: Disclose one assignment
  Scenario: Authorized outcome
    Given a permitted disclosure operator in the selected scope
    When the actor attempts to request disclosure of one authorized assignment with a reason
    Then only that assignment is disclosed and the disclosure is attributable

  Scenario: Boundary condition
    Given the reason or dedicated authority is absent
    When this operation is attempted
    Then the operation reports the permitted failure outcome
    And no requested state change or downstream effect occurs

  Scenario: Scope denial
    Given a caller outside the authorized scope
    When the caller attempts this operation
    Then no requested state change or downstream effect occurs
```
