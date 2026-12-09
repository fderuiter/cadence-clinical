# Form design

Authority is evaluated for the action and effective scope. Workspace context and rule visibility confer no permission. Restricted or blinded values follow the authoritative policy at every presentation and exchange boundary. Interactive responses carry the applicable context or revision. Durable changes and retry semantics are specified in the workflow contracts.

## WORK-FEAT-718 Structure a working definition

**Origin and applicability.** [OBSERVED] from editing and exchange interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall apply valid structural edits to an ordered form definition.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Structure a working definition
  Scenario: Authorized operation
    Given an editable template with a page and a section
    When the author adds a typed question in a repeated group and moves the group
    Then the destination preserves order, response type and repeat designation
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the author attempts to move the group to an invalid destination
    Then an invalid destination preserves the previous structure
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected structure a working definition operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-719 Reference reusable content

**Origin and applicability.** [OBSERVED] from editing and exchange interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall retain the selected reusable definition reference in the working definition.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Reference reusable content
  Scenario: Authorized operation
    Given an accessible reusable fragment
    When the author includes it
    Then the applied definition identifies that fragment
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the selected fragment becomes unavailable
    Then an unavailable reference is identified for correction
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected reference reusable content operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-720 Apply definition text

**Origin and applicability.** [OBSERVED] from editing and exchange interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall replace the applied definition only after explicit successful validation of pending text.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Apply definition text
  Scenario: Authorized operation
    Given pending text and a previously applied definition
    When the author applies valid text for the current editing context
    Then the visual view reflects the applied candidate
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When invalid text is applied or an older refresh arrives while text is pending
    Then invalid syntax leaves the applied definition intact with a diagnostic and an older refresh preserves pending text
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected apply definition text operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-721 Navigate authoring diagnostics

**Origin and applicability.** [OBSERVED] from editing and exchange interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall focus the affected definition location when the author activates a diagnostic.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Navigate authoring diagnostics
  Scenario: Authorized operation
    Given a syntax or structural error with a known location
    When the author activates it using the keyboard
    Then the editor focuses the affected location
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When a dependency check fails without a document location
    Then a dependency failure without a location identifies the unavailable dependency
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected navigate authoring diagnostics operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-722 Import a definition

**Origin and applicability.** [OBSERVED] and [RECOMMENDED STANDARD] from editing and exchange interactions. The test includes a Cadence integrity or access target under the standards baseline. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall open a supported authorized candidate as a working definition after whole-document validation.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Import a definition
  Scenario: Authorized operation
    Given a valid supported definition document
    When the author imports it
    Then the imported definition opens for editing
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the author imports an invalid or unsupported document
    Then an invalid or unsupported document leaves the existing work intact
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected import a definition operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-723 Export a definition

**Origin and applicability.** [OBSERVED] from editing and exchange interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall return the selected authorized definition through its supported exchange channel.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Export a definition
  Scenario: Authorized operation
    Given an authorized selected definition and supported channel
    When the author exports it
    Then the transfer represents the selected definition
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the author requests export after export authority is removed
    Then a denied export yields no definition content
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected export a definition operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-724 Translate form labels

**Origin and applicability.** [OBSERVED] from editing and exchange interactions. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall display the selected locale's authored label using the same item identity.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Translate form labels
  Scenario: Authorized operation
    Given a question with a label override for one locale
    When the author previews that locale
    Then the override appears on the original item
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the author selects a locale without an override
    Then a missing override uses the default label
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected translate form labels operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-725 Recover a working draft

**Origin and applicability.** [OBSERVED] and [RECOMMENDED STANDARD] from editing and exchange interactions. The test includes a Cadence integrity or access target under the standards baseline. Applies to form author operations in the active authorized scope.

**Requirement.** The workspace shall restore eligible unsaved work only after explicit author confirmation.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Recover a working draft
  Scenario: Authorized operation
    Given recoverable work in the same actor and definition scope
    When the author accepts recovery
    Then the recovered definition opens as unsaved work
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the author declines recovery or a different principal attempts to recover it
    Then decline preserves current work and a different session principal receives no recovery data
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected recover a working draft operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```
