# Workspace composition

Authority is evaluated for the action and effective scope. Workspace context and rule visibility confer no permission. Restricted or blinded values follow the authoritative policy at every presentation and exchange boundary. Interactive responses carry the applicable context or revision. Durable changes and retry semantics are specified in the workflow contracts.

## WORK-FEAT-701 Resolve registered destinations

[RECOMMENDED STANDARD] Workspace shall resolve a staff destination using the last valid admitted declaration for that destination and contribution identity in the currently authorized department and site context. Clinical staff may open a destination only within their effective role and scope. A coordinator may select a new authorized context. Pending responses retain their originating context identity and may attach only while that identity remains current.

### Acceptance criteria

```gherkin
Scenario: Admitted destination applies
  Given the East clinician has a clinical read grant and two valid declarations for the observation summary
  When the clinician opens the summary
  Then the later admitted definition is displayed in East context

Scenario: Unknown destination has a bounded outcome
  Given the admitted East context has no declaration for an obsolete bookmark
  When the East clinician opens the bookmark
  Then Workspace returns destination unavailable without opening another clinical surface

Scenario: Late East response after West switch
  Given the clinician is authorized in East and West and an East summary response is pending
  When the clinician switches to West before the East response arrives
  Then West remains active and the East response is neither attached nor disclosed in it

Scenario: Restricted destination denied
  Given an East scheduler has no clinical read role
  When the scheduler opens the clinical summary directly
  Then Workspace exposes no clinical content or candidate destination details

Scenario: Revoked role prevents render
  Given a clinician loses the East read grant after navigation begins
  When the clinical result arrives following the revocation deadline
  Then Workspace withholds the result and offers an authorized recovery destination
```

## WORK-FEAT-702 Inspect deployment overrides

[RECOMMENDED STANDARD] A delegated deployment operator in an explicitly enabled development context may preview a temporary destination override for the next load. The preview shall report the proposed identity, exact admitted deployment revision and expiry. It shall leave the running page and persisted binding unchanged. A context switch, expiry or deployment revision change invalidates the preview. A clinical user or operator outside the delegated scope cannot inspect or apply it.

### Acceptance criteria

```gherkin
Scenario: Next load preview only
  Given the East deployment operator has an enabled development context at revision 6
  When the operator previews an admitted alternate summary
  Then the next-load inspection shows the alternate and revision 6 while the running page and deployed binding stay unchanged

Scenario: Production preview denied
  Given an otherwise authorized deployment operator uses the production context
  When the operator requests an override
  Then Workspace denies the preview and continues to show the deployed binding

Scenario: Preview expires on context switch
  Given the operator has an East preview and is also delegated in West
  When the operator switches to West and requests next-load inspection
  Then no East preview applies or appears in West

Scenario: Concurrent deployment invalidates preview
  Given an override was previewed at revision 6 and revision 7 becomes current
  When the operator requests the next load with the revision 6 preview
  Then the stale preview is rejected and the admitted revision 7 binding is used

Scenario: Clinician cannot inspect draft binding
  Given a clinician can open the destination but has no deployment delegation
  When the clinician requests an operator preview
  Then no temporary binding, draft identity or development details are exposed
```

## WORK-FEAT-703 Share pending module loads

**Origin and applicability.** [OBSERVED] from deployment and composition assertions. Applies to deployment operator operations in the active authorized scope.

**Requirement.** The workspace shall return the result of one pending module load to concurrent requesters of the same effective binding.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Share pending module loads
  Scenario: Authorized operation
    Given two concurrent requests for an unresolved admitted module
    When the load attempt completes
    Then both callers receive the same result
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the shared attempt fails and a caller requests the binding again
    Then after failure a later request can initiate a fresh attempt
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected share pending module loads operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-704 Compose eligible placements

**Origin and applicability.** [OBSERVED] from deployment and composition assertions. Applies to deployment operator operations in the active authorized scope.

**Requirement.** The workspace shall render each eligible placement with its own region context and options in configured order, using registration and attachment order for ties.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Compose eligible placements
  Scenario: Authorized operation
    Given two differently configured placements in one region
    When the region is rendered
    Then each placement uses its own context and the configured order wins
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When one variant is detached before its pending load completes
    Then detaching one variant preserves the other and a superseded load cannot restore the detached variant
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected compose eligible placements operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-705 Resolve effective settings

**Origin and applicability.** [OBSERVED] from deployment and composition assertions. Applies to deployment operator operations in the active authorized scope.

**Requirement.** The workspace shall expose the validated effective settings and their precedence to an authorized operator.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Resolve effective settings
  Scenario: Authorized operation
    Given an omitted optional setting with a declared default and a placement conflict
    When the operator inspects effective settings
    Then the default resolves and the region owner's placement value takes precedence
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When an invalid nested setting is supplied
    Then an invalid nested type is identified at the affected setting
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected resolve effective settings operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```

## WORK-FEAT-706 Preview temporary settings

**Origin and applicability.** [OBSERVED] from deployment and composition assertions. Applies to deployment operator operations in the active authorized scope.

**Requirement.** The workspace shall show the presentation produced by an authorized valid temporary setting without promoting it to deployment configuration.

**Verification.** Exercise the following outcomes with synthetic inputs. The alternate and denied cases include Cadence acceptance constraints.

```gherkin
Feature: Preview temporary settings
  Scenario: Authorized operation
    Given a valid temporary value and a distinct deployed value
    When the operator applies the preview
    Then the presentation reflects the temporary value
  Scenario: Alternate or failed operation
    Given the scoped operation is evaluated against its current state
    When the operator ends the preview
    Then ending preview restores the deployed behavior
  Scenario: Scope or permission denied
    Given a principal lacks authority for the protected preview temporary settings operation
    When the principal requests that operation
    Then the workspace returns no protected content and makes no protected state change
```
