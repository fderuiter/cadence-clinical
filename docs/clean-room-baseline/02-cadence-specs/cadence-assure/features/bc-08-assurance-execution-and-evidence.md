# Assurance execution and evidence

All interactions use the authorized tenant and applicable study, site or system scope. Apply the custody, revision, denial and replay rules in ASSU-WF-701 through ASSU-WF-710 as applicable. ASSU-NFR-701 governs disclosure and denied writes. Context confidence and unresolved controls appear in the ambiguity register.

## ASSU-FEAT-757 Select proportionate assurance

[INFERRED: Medium] Risk output suggests assurance methods and methodology describes risk-proportionate rigor.

**Actors.** Risk assessor, verification reviewer.

**Inputs.** Risk decision, activity, testable objective and selection rationale.

**Requirement.** The assessment service shall show the selected activity against its governing risk decision.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-757 Select proportionate assurance
  Scenario: Select proportionate assurance
    Given an authorized actor and a valid assessed system scope
    When a reviewer accepts a scripted decision check and an exploratory workload-count charter
    Then each activity shows its own decision and selection rationale

  Scenario: Handle an exception
    Given an activity has no verifiable objective
    When the authorized actor attempts the operation
    Then the service shall return it for clarification before accepting the plan

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to select proportionate assurance
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-758 Record scripted outcomes

[OBSERVED] Structured results distinguish case pass, failure, error and skip.

**Actors.** Assurance executor, verification reviewer.

**Inputs.** Case identity, attempt and reported outcome.

**Requirement.** The assessment service shall expose the reported status of each scripted case for its execution attempt.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-758 Record scripted outcomes
  Scenario: Record scripted outcomes
    Given an authorized actor and a valid assessed system scope
    When a run records an authorization failure and a skipped fallback check
    Then failure and skip are visible as distinct case outcomes

  Scenario: Handle an exception
    Given execution ends before a required case returns a result
    When the authorized actor attempts the operation
    Then the service shall show the missing case result in coverage review

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to record scripted outcomes
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-759 Record exploratory work

[OBSERVED] Session capture records a declared tester, charter and categorized entries.

**Actors.** Assurance executor, verification reviewer.

**Inputs.** Use reference, charter, executor and ordered entries.

**Requirement.** The assessment service shall preserve each submitted exploratory entry with its declared category.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-759 Record exploratory work
  Scenario: Record exploratory work
    Given an authorized actor and a valid assessed system scope
    When the executor submits a workload-count session with an action, observation and defect
    Then all three entries appear with the charter in session order

  Scenario: Handle an exception
    Given the session ends without a conclusion
    When the authorized actor attempts the operation
    Then the service shall show the session as incomplete for review

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to record exploratory work
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-760 Associate regression with assessed use

[RECOMMENDED STANDARD] Change, scheduled and manual triggers are represented. Same-run traceability is an ALCOA+ candidate.

**Actors.** Assurance executor, verification reviewer.

**Inputs.** Trigger, use revision, plan revision, case and attempt.

**Requirement.** The assessment service shall link each matched regression result to the assessed use revision it exercised.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-760 Associate regression with assessed use
  Scenario: Associate regression with assessed use
    Given an authorized actor and a valid assessed system scope
    When scheduled regression exercises the revision A authorization check
    Then the result is retrievable from the revision A decision with its attempt identity

  Scenario: Handle an exception
    Given a result refers to an unknown attempt
    When the authorized actor attempts the operation
    Then the service shall retain the unmatched result without crediting coverage

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to associate regression with assessed use
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-761 Capture objective evidence

[OBSERVED] Capture surfaces support audit extracts, operational logs and visual records.

**Actors.** Assurance executor, evidence custodian.

**Inputs.** Authorized source, capture scope and evidence kind.

**Requirement.** The assessment service shall return captured evidence identified by kind.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-761 Capture objective evidence
  Scenario: Capture objective evidence
    Given an authorized actor and a valid assessed system scope
    When the custodian captures an audit extract, log and image
    Then the collection exposes three distinct evidence items by kind

  Scenario: Handle an exception
    Given the audit source is unreachable
    When the authorized actor attempts the operation
    Then the service shall record capture failure without substituting an empty successful extract

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to capture objective evidence
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-762 Bind evidence to execution

[RECOMMENDED STANDARD] ALCOA+ informs the proposed provenance binding across independently captured inputs.

**Actors.** Evidence custodian, verification reviewer.

**Inputs.** Evidence identity, assessed revision, environment, attempt, source and capture time.

**Requirement.** The assessment service shall associate evidence with an execution only when its provenance matches the declared run scope.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-762 Bind evidence to execution
  Scenario: Bind evidence to execution
    Given an authorized actor and a valid assessed system scope
    When an extract matches the environment, revision and attempt of the decision check
    Then the extract appears as supporting that attempt

  Scenario: Handle an exception
    Given the extract names a different environment
    When the authorized actor attempts the operation
    Then the service shall retain it as unmatched without crediting coverage

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to bind evidence to execution
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-763 Assess evidence integrity and completeness

[RECOMMENDED STANDARD] Local checksum and record checks are observed. ALCOA+ informs trusted reference and scope reconciliation.

**Actors.** Evidence custodian, verification reviewer.

**Inputs.** Expected evidence inventory, items, trusted digests and review criteria.

**Requirement.** The assessment service shall return one result for each required integrity or completeness check.

| ALCOA+ review dimension | Proposed evidence for review |
| --- | --- |
| Attributable | Accountable actor and originating source resolve to the activity. |
| Legible | The reviewer can read the record and amendments in the review copy. |
| Contemporaneous | Event and recording times are present and meet the accepted capture window. |
| Original | The item is the original or a verified true copy with provenance. |
| Accurate | Sampled values match the independent source and corrections are attributable. |
| Complete | All expected records and amendments are accounted for in the scoped inventory. |
| Consistent | The reviewer can reconstruct the event ordering and value semantics. |
| Enduring | The copy is protected and recoverable through the approved retention period. |
| Available | An authorized reviewer can retrieve it during the retention period. |

Give each dimension a status of satisfied, unsatisfied, unavailable or not applicable with rationale. The custodian records any applicable capture window and the basis for the trusted reference in the review plan.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-763 Assess evidence integrity and completeness
  Scenario: Assess evidence integrity and completeness
    Given an authorized actor and a valid assessed system scope
    When the reviewer verifies a matching extract and its record history
    Then digest and applicable record-chain results appear separately

  Scenario: Handle an exception
    Given a required extract is empty or a byte differs from its trusted reference
    When the authorized actor attempts the operation
    Then the service shall identify the item and record an unsatisfied check

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to assess evidence integrity and completeness
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-764 Package readable evidence

[RECOMMENDED STANDARD] Reports and artifacts are represented separately. ALCOA+ and applicable readable-copy controls inform this candidate.

**Actors.** Evidence custodian, verification reviewer.

**Inputs.** Authorized evidence set, scope, format and manifest.

**Requirement.** The assessment service shall expose the retrieval outcome for every authorized package manifest entry.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-764 Package readable evidence
  Scenario: Package readable evidence
    Given an authorized actor and a valid assessed system scope
    When the reviewer retrieves the revision A package
    Then each entry resolves to its readable copy or an explicit unavailable status

  Scenario: Handle an exception
    Given an authorized item becomes unavailable before packaging
    When the authorized actor attempts the operation
    Then the service shall mark it unavailable and show the package as incomplete

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to package readable evidence
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-765 Reconcile contradictory claims

[RECOMMENDED STANDARD] Separate report and verification inputs motivate ALCOA+ consistency review.

**Actors.** Verification reviewer.

**Inputs.** Claim, use revision, attempt, evidence identities and reviewer rationale.

**Requirement.** The assessment service shall keep contradictory assertions about a scoped claim unresolved until an authorized reviewer reconciles them.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-765 Reconcile contradictory claims
  Scenario: Reconcile contradictory claims
    Given an authorized actor and a valid assessed system scope
    When a summary says the authorization check passed and its detailed result says it failed
    Then both assertions remain visible and the authorization claim is disputed

  Scenario: Handle an exception
    Given a passing audit check concerns a different claim
    When the authorized actor attempts the operation
    Then the service shall retain its pass separately from the failed authorization check

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to reconcile contradictory claims
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-766 Review issues through verified closure

[INFERRED: Medium] Demonstration deviation and corrective action assertions support investigation and effectiveness review. Assurance linkage is proposed.

**Actors.** Issue owner, verification reviewer, QA lead.

**Inputs.** Affected use and result, owner, investigation and retest evidence.

**Requirement.** The assessment service shall allow closure only after verification of the required closure evidence.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-766 Review issues through verified closure
  Scenario: Review issues through verified closure
    Given an authorized actor and a valid assessed system scope
    When an authorized reviewer verifies the corrective retest for an assigned lot disposition issue
    Then the issue closes with the original failure and retest still linked

  Scenario: Handle an exception
    Given the retest is missing or failing
    When the authorized actor attempts the operation
    Then the service shall keep the issue open and show the closure prerequisite

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to review issues through verified closure
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```

## ASSU-FEAT-767 Summarize per-use coverage and exceptions

[RECOMMENDED STANDARD] Aggregate reporting is observed. FDA CSA informs the proposed per-use review.

**Actors.** Verification reviewer, QA lead.

**Inputs.** Frozen required activities, results, evidence checks and linked issues.

**Requirement.** The assessment service shall show unsatisfied required activities for each use revision.

For a frozen expected set $E$ of required activities, let $A$ contain the members with accepted outcomes, matching objective evidence and resolved competing claims. Coverage is complete exactly when $E \setminus A = \varnothing$ and the reviewer has accepted the scope of $E$. If a high-risk use has no defined required activities, record a planning gap before evaluating release. A correction adds a new attempt and retains all prior outcomes.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-767 Summarize per-use coverage and exceptions
  Scenario: Summarize per-use coverage and exceptions
    Given an authorized actor and a valid assessed system scope
    When lot disposition has a failed check and workload counts has a completed charter
    Then each use displays its own coverage and outstanding exceptions

  Scenario: Handle an exception
    Given an expected check is skipped or never attempted
    When the authorized actor attempts the operation
    Then the service shall list the check as unsatisfied for its own use

  Scenario: Deny an actor from another tenant
    Given an actor has the relevant role in a different tenant only
    When the actor attempts to summarize per-use coverage and exceptions
    Then the request is denied without disclosing protected records
    And the assessed records retain their prior state
```
