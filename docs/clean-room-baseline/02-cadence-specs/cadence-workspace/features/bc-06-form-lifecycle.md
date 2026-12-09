# Form lifecycle

Authority is evaluated for the action and effective scope. Workspace context and rule visibility confer no permission. Restricted or blinded values follow the authoritative policy at every presentation and exchange boundary. Interactive responses carry the applicable context or revision. Durable changes and retry semantics are specified in the workflow contracts.

## WORK-FEAT-734 List authorized versions

**Origin and applicability.** [OBSERVED] from catalog and lifecycle interactions. Applies to catalog reader operations in the active authorized scope.

**Requirement.** The workspace shall return accessible form versions matching the selected search and status filters.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: List authorized versions
  Scenario: Authorized operation
    Given matching and nonmatching versions across scopes
    When a catalog reader applies a filter
    Then only accessible matching versions are returned and counted
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the reader uses an invalid continuation
    Then an invalid continuation restarts the filtered query
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected list authorized versions operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-735 Commit complete form revisions

**Origin and applicability.** [OBSERVED] and [RECOMMENDED STANDARD] from catalog and lifecycle interactions. The test includes a Cadence integrity or access target under the standards baseline. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall make one complete revision visible for an authorized successful save against the expected draft revision or an unused successor label.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Commit complete form revisions
  Scenario: Authorized operation
    Given a current writable draft and an unused successor label
    When the author saves a successor
    Then the successor opens as a distinct draft and the predecessor is unchanged
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When a save uses an obsolete comparison identity or stops before commit
    Then a stale edit or interrupted commit exposes no partial revision
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected commit complete form revisions operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-736 Control release eligibility

**Origin and applicability.** [OBSERVED] and [RECOMMENDED STANDARD] from catalog and lifecycle interactions. The test includes a Cadence integrity or access target under the standards baseline. Applies to form release team operations in the active authorized scope.

**Requirement.** The workspace shall set eligibility for new selection according to an authorized release transition on the exact approved revision.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Control release eligibility
  Scenario: Authorized operation
    Given an approved revision with its required checks complete
    When the publisher releases it and later withdraws it
    Then new consumers can select it only while published
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When an approval targets an older revision or a released version is withdrawn
    Then stale approval cannot change eligibility and withdrawal preserves historical references
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected control release eligibility operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-737 Manage retirement

**Origin and applicability.** [OBSERVED] from catalog and lifecycle interactions. Applies to form release team operations in the active authorized scope.

**Requirement.** The workspace shall restore a retired version to inactive status after authorized restoration.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Manage retirement
  Scenario: Authorized operation
    Given an inactive version that a release operator retired
    When the operator restores it
    Then the version is inactive and historical content remains retrievable by authorized readers
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the operator requests retirement of an active release
    Then an active release cannot be retired
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected manage retirement operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-738 Display version attribution

**Origin and applicability.** [OBSERVED] from catalog and lifecycle interactions. Applies to version reader operations in the active authorized scope.

**Requirement.** The workspace shall display available creation and latest-change attribution for an authorized version read.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Display version attribution
  Scenario: Authorized operation
    Given a version with different creator and last editor
    When an authorized reader inspects it
    Then the reader sees the recorded actors and times
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When a reader without access requests version attribution
    Then a denied reader receives no attribution
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected display version attribution operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```
