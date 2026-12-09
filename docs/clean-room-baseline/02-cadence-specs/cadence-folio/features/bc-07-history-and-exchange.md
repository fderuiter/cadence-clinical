# History and exchange

## FOLI-FEAT-754 Show attributable clinical history

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Authorized reviewer, data manager or exchange service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized reviewer requests an occurrence's prior versions and decisions, Folio shall return ordered attributable history with prior values, actor and time where applicable.

**Boundary.** When the record is amended or removed from the current view, Folio shall retain the authorized history throughout the retention period.

**Applicability.** Item history reconstructs prior and resulting values for the addressed item occurrence. Participant history covers attributable transitions for the selected enrollment across its collection records. Apply independent operation grants to both views.

```gherkin
Feature: FOLI-FEAT-754 Show attributable clinical history
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized reviewer requests an occurrence's prior versions and decisions
    Then Folio returns ordered attributable history with prior values, actor and time where applicable

  Scenario: Boundary case
    Given the relevant study policy is active
    When the record is amended or removed from the current view
    Then Folio retains the authorized history throughout the retention period

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-755 Produce a regulated readable copy

[RECOMMENDED STANDARD] The Cadence integrity baseline applies to attributable versions, controlled writes and recoverable outcomes.

**Authority.** Authorized reviewer, data manager or exchange service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized auditor requests a regulated clinical record copy, Folio shall provide legible record versions and associated audit and signature manifestation under the qualified copy profile.

**Boundary.** When the selected exchange cannot carry required version linkage, Folio shall require a qualified associated copy before presenting the result as a regulated copy.

```gherkin
Feature: FOLI-FEAT-755 Produce a regulated readable copy
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized auditor requests a regulated clinical record copy
    Then Folio provides legible record versions and associated audit and signature manifestation under the qualified copy profile

  Scenario: Boundary case
    Given the relevant study policy is active
    When the selected exchange cannot carry required version linkage
    Then Folio requires a qualified associated copy before presenting the result as a regulated copy

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-756 Generate scoped clinical reports

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Authorized reviewer, data manager or exchange service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized data manager applies saved criteria to a consistent authorized population, Folio shall produce the configured quality indicators or tabular projection with defined occurrence granularity.

**Boundary.** When access changes before delivery, Folio shall recheck artifact scope and deny delivery where authority has been lost.

**Applicability.** A saved dataset retains both the selected items and filter criteria. Materialization and recipient authorization use the rules in FOLI-WF-705.

```gherkin
Feature: FOLI-FEAT-756 Generate scoped clinical reports
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized data manager applies saved criteria to a consistent authorized population
    Then Folio produces the configured quality indicators or tabular projection with defined occurrence granularity

  Scenario: Boundary case
    Given the relevant study policy is active
    When access changes before delivery
    Then Folio rechecks artifact scope and deny delivery where authority has been lost

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-757 Export clinical or definition data

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Authorized reviewer, data manager or exchange service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized exchange actor selects a supported profile and export mode, Folio shall produce the selected definition or combined clinical content with distinct repeat identities and declared transformations.

**Boundary.** When the request selects definitions only, Folio shall include zero participant records.

```gherkin
Feature: FOLI-FEAT-757 Export clinical or definition data
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized exchange actor selects a supported profile and export mode
    Then Folio produces the selected definition or combined clinical content with distinct repeat identities and declared transformations

  Scenario: Boundary case
    Given the relevant study policy is active
    When the request selects definitions only
    Then Folio includes zero participant records

  Scenario: Repeat fidelity
    Given an approved ODM profile with two visit occurrences and two distinct rows in one occurrence
    When an authorized actor exports and independently reads the package
    Then each visit and row is separately identifiable with its original values and units

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-758 Preview and confirm import

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Authorized reviewer, data manager or exchange service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an exchange actor submits a supported definition or clinical package for interactive import, Folio shall report structural and semantic validation before committing the confirmed accepted units.

**Boundary.** When a record is invalid, stale or out of scope at confirmation, Folio shall reject the affected unit under the selected atomicity policy without inventing missing provenance.

**Applicability.** Structured clinical intake validates the declared edition, target definitions and addressed occurrences before acceptance. For an accepted unit, the committed result is visible through an authorized outcome lookup. Confirmation applies to interactive intake. Service and scheduled acceptance boundaries remain under FOLI-AMB-709.

```gherkin
Feature: FOLI-FEAT-758 Preview and confirm import
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an exchange actor submits a supported definition or clinical package for interactive import
    Then Folio reports structural and semantic validation before committing the confirmed accepted units

  Scenario: Boundary case
    Given the relevant study policy is active
    When a record is invalid, stale or out of scope at confirmation
    Then Folio rejects the affected unit under the selected atomicity policy without inventing missing provenance

  Scenario: Preview is read only
    Given a structurally valid import package containing clinical records
    When an exchange actor previews but does not confirm the import
    Then no clinical record version is committed

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-759 Record scheduled exchange outcome

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Authorized reviewer, data manager or exchange service. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When a configured exchange run ends in success, partial success or failure, Folio shall record its scope, run identity and reconciled outcomes for authorized operations.

**Boundary.** When the run is interrupted or replayed, Folio shall distinguish committed units from pending or failed units without duplicating commits.

**Applicability.** A scheduled validation failure appears in the scoped outcome with the affected unit or declared package boundary. A configured notice can point an authorized recipient to that outcome under FOLI-AMB-717.

```gherkin
Feature: FOLI-FEAT-759 Record scheduled exchange outcome
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When a configured exchange run ends in success, partial success or failure
    Then Folio records its scope, run identity and reconciled outcomes for authorized operations

  Scenario: Boundary case
    Given the relevant study policy is active
    When the run is interrupted or replayed
    Then Folio distinguishes committed units from pending or failed units without duplicating commits

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```


## FOLI-FEAT-766 Retrieve scoped study collection metadata

**Origin.** [OBSERVED] Study metadata response and profile validation.

**Authority.** Exchange client. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When a client with metadata read authority requests a supported study definition profile, Folio shall return the authorized collection metadata for that study.

**Qualification.** Verify under FOLI-AMB-710 and the shared interaction rules in FOLI-WF-705. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-766 Retrieve scoped study collection metadata
  Scenario: Authorized outcome
    Given a client with metadata read authority requests a supported study definition profile
    When Folio processes the request
    Then Folio must return the authorized collection metadata for that study

  Scenario: Boundary outcome
    Given the requested profile is unsupported
    When the client requests collection metadata
    Then the client receives a scoped profile rejection

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```

## FOLI-FEAT-767 Track a deferred extract

**Origin.** [OBSERVED] Deferred extract requests and job tracking.

**Authority.** Data manager. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When a data manager with generation authority submits an eligible saved selection and supported output profile for deferred generation, Folio shall expose the accepted extract request in scoped job tracking.

**Qualification.** Verify under FOLI-AMB-709 and the shared interaction rules in FOLI-WF-705. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-767 Track a deferred extract
  Scenario: Authorized outcome
    Given a data manager with generation authority submits an eligible saved selection and supported output profile for deferred generation
    When Folio processes the request
    Then Folio must expose the accepted extract request in scoped job tracking

  Scenario: Boundary outcome
    Given the selected dataset is unavailable
    When the manager requests an extract
    Then no job is accepted for the unavailable dataset

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```

## FOLI-FEAT-768 Cancel eligible scheduled exchange work

**Origin.** [OBSERVED] Scheduled job listing and cancellation.

**Authority.** Authorized job operator. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When an operator with cancellation authority cancels a scheduled job that is still eligible for cancellation, Folio shall make that job ineligible to start on its scheduled trigger.

**Qualification.** Verify under FOLI-AMB-720 and the shared interaction rules in FOLI-WF-705. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-768 Cancel eligible scheduled exchange work
  Scenario: Authorized outcome
    Given an operator with cancellation authority cancels a scheduled job that is still eligible for cancellation
    When Folio processes the request
    Then Folio must make that job ineligible to start on its scheduled trigger

  Scenario: Boundary outcome
    Given the selected job has already completed
    When the operator requests cancellation
    Then the completed outcome remains available

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```

## FOLI-FEAT-769 Retrieve a completed exchange artifact

**Origin.** [INFERRED: Medium] Completed artifact listing and retrieval surfaces.

**Authority.** Authorized extract recipient. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When a requester with current retrieval authority requests a completed artifact within its clinical scope, Folio shall return the selected artifact.

**Qualification.** Verify under FOLI-AMB-709 and the shared interaction rules in FOLI-WF-705. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-769 Retrieve a completed exchange artifact
  Scenario: Authorized outcome
    Given a requester with current retrieval authority requests a completed artifact within its clinical scope
    When Folio processes the request
    Then Folio must return the selected artifact

  Scenario: Boundary outcome
    Given a run fails before committing an eligible artifact
    When an authorized recipient requests its output
    Then no partial output is returned as a completed artifact

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```
