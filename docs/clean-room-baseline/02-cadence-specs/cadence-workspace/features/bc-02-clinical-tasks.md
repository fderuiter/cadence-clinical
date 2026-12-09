# Clinical tasks

Authority is evaluated for the action and effective scope. Workspace context and rule visibility confer no permission. Restricted or blinded values follow the authoritative policy at every presentation and exchange boundary. Interactive responses carry the applicable context or revision. Durable changes and retry semantics are specified in the workflow contracts.

## WORK-FEAT-707 Activate scoped work

**Origin and applicability.** [OBSERVED] from task and navigation assertions. Applies to clinician operations in the active authorized scope.

**Requirement.** The workspace shall activate an eligible task window within its workspace group, retaining compatible open windows.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Activate scoped work
  Scenario: Authorized operation
    Given two eligible windows in one group
    When the clinician selects the second window
    Then the second window becomes active with its applicable task actions
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When a task requests a child registered outside its group
    Then an out-of-group child request leaves the active task unchanged
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected activate scoped work operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-708 Manage a task branch

**Origin and applicability.** [OBSERVED] from task and navigation assertions. Applies to clinician operations in the active authorized scope.

**Requirement.** The workspace shall scope child launch and branch closure to the owning window.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Manage a task branch
  Scenario: Authorized operation
    Given an open parent task and a registered child
    When the clinician opens and then closes a clean child branch
    Then the child and descendants leave and the parent remains open
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the obsolete close request is repeated
    Then an obsolete close request has no additional effect
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected manage a task branch operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-709 Guard departure from dirty work

**Origin and applicability.** [OBSERVED] from task and navigation assertions. Applies to clinician operations in the active authorized scope.

**Requirement.** The workspace shall request a decision before a close or incompatible navigation would discard any affected dirty task.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Guard departure from dirty work
  Scenario: Authorized operation
    Given a dirty child in a branch affected by a destination change
    When the clinician declines the discard prompt
    Then the current context and affected edits remain
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the clinician retries the departure and confirms
    Then confirmed discard closes the affected branch once
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected guard departure from dirty work operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-710 Present an authorized clinical context

**Origin and applicability.** [OBSERVED] and [RECOMMENDED STANDARD] from task and navigation assertions. The test includes a Cadence integrity or access target under the standards baseline. Applies to clinician operations in the active authorized scope.

**Requirement.** The workspace shall bind the banner and action targets to the current authorized patient and associated visit.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Present an authorized clinical context
  Scenario: Authorized operation
    Given two navigable patients and a visit belonging to the second patient
    When the clinician selects the second patient from an eligible menu
    Then the identifiers and optional visit belong to the second patient
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the prior response arrives after selection of the second patient
    Then a late result for the prior patient contributes zero fields or action targets
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected present an authorized clinical context operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```
