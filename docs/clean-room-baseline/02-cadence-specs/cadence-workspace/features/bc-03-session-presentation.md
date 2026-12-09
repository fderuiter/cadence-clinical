# Session and presentation

Authority is evaluated for the action and effective scope. Workspace context and rule visibility confer no permission. Restricted or blinded values follow the authoritative policy at every presentation and exchange boundary. Interactive responses carry the applicable context or revision. Durable changes and retry semantics are specified in the workflow contracts.

## WORK-FEAT-711 Reflect identity readiness

**Origin and applicability.** [OBSERVED] from session and display assertions. Applies to staff user operations in the active authorized scope.

**Requirement.** The workspace shall display the workspace entry state corresponding to the current identity outcome.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Reflect identity readiness
  Scenario: Authorized operation
    Given an identity service that requires additional proof
    When accepted credentials are followed by rejected proof
    Then the challenge remains without protected workspace access
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the identity service reports initialization and then separately fails a check
    Then initializing and unavailable outcomes are distinguishable and can be rechecked
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected reflect identity readiness operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-712 Reflect factor enrollment

**Origin and applicability.** [OBSERVED] from session and display assertions. Applies to staff user operations in the active authorized scope.

**Requirement.** The workspace shall report successful enrollment only after identity service confirmation.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Reflect factor enrollment
  Scenario: Authorized operation
    Given a signed-in user permitted to enroll a factor
    When the identity service verifies enrollment proof
    Then the workspace reports enrollment success
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the identity service rejects the enrollment proof
    Then rejected proof leaves enrollment unconfirmed
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected reflect factor enrollment operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-713 Confirm working location

**Origin and applicability.** [OBSERVED] from session and display assertions. Applies to staff user operations in the active authorized scope.

**Requirement.** The workspace shall display the location accepted by the identity service for the current session.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Confirm working location
  Scenario: Authorized operation
    Given two eligible working locations
    When the service confirms one selection
    Then the confirmed location appears in the shared header
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the identity service rejects a replacement location
    Then a rejected location does not replace the confirmed location
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected confirm working location operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-714 Withdraw protected presentation

**Origin and applicability.** [OBSERVED] and [RECOMMENDED STANDARD] from session and display assertions. The test includes a Cadence integrity or access target under the standards baseline. Applies to staff user operations in the active authorized scope.

**Requirement.** The workspace shall remove presentation whose required authority has been withdrawn.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Withdraw protected presentation
  Scenario: Authorized operation
    Given an open privileged contribution
    When a current session update revokes the privilege
    Then the contribution disappears or uses its allowed fallback
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the user signs out and another user signs in
    Then sign-out clears shared cached data before a successor session can use it
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected withdraw protected presentation operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-715 Report uncertain write status

**Origin and applicability.** [OBSERVED] and [RECOMMENDED STANDARD] from session and display assertions. The test includes a Cadence integrity or access target under the standards baseline. Applies to staff user operations in the active authorized scope.

**Requirement.** The workspace shall reserve confirmed status for a write acknowledged by its authoritative service.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Report uncertain write status
  Scenario: Authorized operation
    Given an outstanding write without a receipt
    When connectivity drops
    Then the workspace shows an unconfirmed outcome
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the connection returns without a service receipt
    Then reconnection alone does not confirm or replay the write
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected report uncertain write status operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-716 Present locale-sensitive values

**Origin and applicability.** [OBSERVED] from session and display assertions. Applies to staff user operations in the active authorized scope.

**Requirement.** The workspace shall render available translations and formatted values in the selected supported locale.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Present locale-sensitive values
  Scenario: Authorized operation
    Given a supported right-to-left locale with a translated label and a duration
    When the user selects that locale
    Then the label and duration follow the locale and direction
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the user views a month-precision date in the selected locale
    Then a month-precision date displays only month and year
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected present locale-sensitive values operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-717 Restore interaction focus

**Origin and applicability.** [OBSERVED] and [RECOMMENDED STANDARD] from session and display assertions. The test includes a Cadence integrity or access target under the standards baseline. Applies to staff user operations in the active authorized scope.

**Requirement.** The workspace shall return focus to the surviving invoking control when its overlay closes.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Restore interaction focus
  Scenario: Authorized operation
    Given a keyboard-opened overlay
    When the user closes it with the invoking control present
    Then focus returns to that control
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the user applies WCAG text-spacing overrides
    Then text-spacing overrides leave the invoking control visible and operable
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected restore interaction focus operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```
