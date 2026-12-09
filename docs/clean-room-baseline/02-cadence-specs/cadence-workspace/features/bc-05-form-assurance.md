# Rule and terminology assurance

Authority is evaluated for the action and effective scope. Workspace context and rule visibility confer no permission. Restricted or blinded values follow the authoritative policy at every presentation and exchange boundary. Interactive responses carry the applicable context or revision. Durable changes and retry semantics are specified in the workflow contracts.

## WORK-FEAT-726 Declare visibility conditions

**Origin and applicability.** [OBSERVED] from definition and validation interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall retain the condition and target of a supported visibility rule in the applied definition.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Declare visibility conditions
  Scenario: Authorized operation
    Given a question with a valid reference to a controlling answer
    When the author applies a visibility condition
    Then the definition retains the condition on that question
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the author targets an unresolved item
    Then an unresolved target receives a diagnostic
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected declare visibility conditions operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-727 Declare editability conditions

**Origin and applicability.** [OBSERVED] from definition and validation interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall retain the editability restriction for the selected question in the applied definition.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Declare editability conditions
  Scenario: Authorized operation
    Given a question with a supported read-only condition
    When the author applies it
    Then the definition retains the restriction on that question
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When a user with denied record access opens a question with the restriction
    Then the restriction does not grant protected access
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected declare editability conditions operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-728 Declare answer constraints

**Origin and applicability.** [OBSERVED] from definition and validation interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall retain the declared answer constraint on its target question.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Declare answer constraints
  Scenario: Authorized operation
    Given a numeric question with a compatible range
    When the author applies the constraint
    Then the definition retains the bounds on that question
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the author enters bounds in reverse order
    Then an invalid declared range receives a diagnostic
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected declare answer constraints operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-729 Declare calculated answers

**Origin and applicability.** [OBSERVED] from definition and validation interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall retain the calculation with its target and declared dependencies.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Declare calculated answers
  Scenario: Authorized operation
    Given a draft with compatible source and target questions
    When the author applies a calculation
    Then the definition retains the calculation and references
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When a calculation dependency cannot be resolved
    Then an unresolved dependency is identifiable for correction
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected declare calculated answers operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-730 Preview an applied revision

**Origin and applicability.** [OBSERVED] and [RECOMMENDED STANDARD] from definition and validation interactions. The test includes a Cadence integrity or access target under the standards baseline. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall render an interactive preview of the selected applied revision using synthetic inputs.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Preview an applied revision
  Scenario: Authorized operation
    Given an applied revision and pending text for a different candidate
    When the author opens interactive preview and completes a sample
    Then the preview uses the applied revision without a clinical write
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the author closes preview after supplying sample values
    Then closing preview discards synthetic answers
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected preview an applied revision operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-731 Bind terminology

**Origin and applicability.** [OBSERVED] from definition and validation interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall retain the vocabulary and code identity of the selected term in the working definition.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Bind terminology
  Scenario: Authorized operation
    Given a unique authorized terminology match
    When the author selects the term and orders its coded choices
    Then the definition retains the code source and choice order
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the lookup returns several matches or the terminology service is unavailable
    Then an ambiguous lookup requires selection and an unavailable service is reported separately
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected bind terminology operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

Where the admitted terminology service supplies selection candidates, use the localized search, retirement policy and unique mapping outcomes in WORK-FEAT-761, WORK-FEAT-763 and WORK-FEAT-766. Treat the selected concept as a reference rather than a locale-dependent label.

## WORK-FEAT-732 Check binding compatibility

**Origin and applicability.** [OBSERVED] from definition and validation interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall locate the question whose configured answer type conflicts with a resolved term type.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Check binding compatibility
  Scenario: Authorized operation
    Given a selected numeric control and an incompatible resolved term
    When the author validates the binding
    Then the diagnostic identifies the question
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the terminology service fails before resolving the binding
    Then a lookup failure does not certify compatibility
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected check binding compatibility operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-733 Bind encounter category

**Origin and applicability.** [OBSERVED] from definition and validation interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall retain the selected eligible encounter category as form metadata.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Bind encounter category
  Scenario: Authorized operation
    Given a selectable encounter category
    When the author binds it
    Then the definition presents that category
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the author chooses a category outside the permitted scope
    Then an unauthorized category cannot be assigned
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected bind encounter category operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```
