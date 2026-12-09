# Review, release and amendment

The scenarios specify checks for an independent implementation. Observed origin refers to static evidence for the capability. Alternative, invalid-input and denied-access scenarios are verification conditions, with evidence gaps listed in the ambiguity register.

## BLUE-FEAT-714 Create a minor review snapshot

[OBSERVED] Static evidence includes the study lifecycle guide and historical-read assertions.

The design service shall assign a persistent minor version without ending draft editing for an authorized request to create a minor release.

**Authority and scope.** Designer, publisher. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-714 Create a minor review snapshot
  Scenario: Complete the authorized operation
    Given an editable draft eligible for release
    When the authorized actor requests to create a minor release
    Then a persistent minor version is assigned

  Scenario: Exercise an alternative
    Given an editable draft eligible for release
    When the authorized actor attempts to release a subsequent eligible draft
    Then the later release has a distinct version

  Scenario: Check the invalid or restricted condition
    Given the actor has read-only access
    When the actor attempts to create a minor release
    Then no minor version is created
```

## BLUE-FEAT-715 Lock a major publication snapshot

[OBSERVED] Static evidence includes the study lifecycle guide and historical-read assertions. Constraint checks are documented. Their complete catalogue and failure atomicity are open under BLUE-AMB-701 and BLUE-AMB-702.

The design service shall expose a persistent major version when an eligible study is locked for an authorized request to lock the study.

**Authority and scope.** Publisher. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-715 Lock a major publication snapshot
  Scenario: Complete the authorized operation
    Given an eligible editable study
    When the authorized actor requests to lock the study
    Then the study exposes a persistent major version

  Scenario: Exercise an alternative
    Given a study has just been locked successfully
    When the authorized actor attempts to read the current study after locking
    Then the current study resolves to the locked version

  Scenario: Check the invalid or restricted condition
    Given the actor has read-only access
    When the actor attempts to lock the study
    Then no major version is created
```

## BLUE-FEAT-716 Reopen for amendment

[RECOMMENDED STANDARD] An authorized Blueprint designer shall open an editable amendment from a named approved snapshot under its expected version. The draft shall preserve the pinned baseline identity, locked snapshot and dependencies. The operation is replayable by scoped request identity and a competing amendment against the same expected draft revision shall receive a conflict. Compute structural difference under BLUE-FEAT-717 and impact under BLUE-FEAT-719 before approval.

### Acceptance criteria

```gherkin
Scenario: Draft opens from the named release
  Given an authorized designer selects approved revision 6
  When the designer starts an amendment
  Then a draft links to immutable revision 6 and revision 6 remains readable

Scenario: Draft replay is idempotent
  Given the authorized designer lost the success reply after draft creation
  When the designer repeats the scoped operation with identical intent
  Then the existing draft identity returns without an additional revision

Scenario: Competing amendments conflict
  Given two different edits use the same expected draft revision 2
  When both reach the write boundary
  Then one successor commits and the other receives a stale revision conflict

Scenario: Read-only role cannot amend
  Given a study reviewer may inspect the approved snapshot but has no design write grant
  When the reviewer requests an amendment
  Then the request is denied with no draft or change in release state
```

## BLUE-FEAT-717 Read an explicit historical version

[RECOMMENDED STANDARD] The design service shall return the exact named authorized snapshot. For a two-version comparison within one study, identify each element by stable semantic category and identity. Reject duplicate keys and compare the union of keys in stable category and identity order. Emit Added or Removed for keys present on only one side, and Changed for shared keys with unequal typed values, references, pinned terminology or explicitly ordered child positions. Represent relationship ends by stable keys. Preserve meaningful order where defined and ignore representational order for unordered collections. Preserve exact predecessor and successor identifiers and report pinned mapping losses.

Qualify exact USDM 3.x and 4.x editions independently in the enabled compatibility profile. A valid declared same-edition comparison uses that edition. Cross-major comparisons require a named approved mapping and loss disposition covering both precise editions. Unknown versions and unresolved semantic losses block comparison and downstream adoption. In-scope observational projections use pinned synthetic or declared analytic inputs and are design outputs only.

### Acceptance criteria

```gherkin
Scenario: Exact historical release
  Given a study has publication 6 and unpublished draft 7
  When an authorized reviewer requests publication 6
  Then the response includes saved publication 6 values and no draft content

Scenario: Key comparison ignores unordered representation
  Given two approved revisions reorder an unordered vocabulary collection but change the timing on visit V2
  When the reviewer compares the revisions
  Then the difference contains Changed for V2 with both timing values and no vocabulary delta

Scenario: Lossy major crosswalk blocks adoption
  Given the two exact releases span USDM major families and no approved crosswalk covers one mandatory relationship
  When the reviewer requests the cross-major difference
  Then the operation reports the unsupported mapping and cannot authorize downstream adoption

Scenario: Cross-study selector rejected
  Given a reviewer holds study A access and supplies a second revision belonging to study B
  When the reviewer requests a comparison
  Then neither the foreign revision nor a difference about it is disclosed
```

## BLUE-FEAT-718 Release a study bundle

[OBSERVED] Static evidence includes the study lifecycle guide and historical-read assertions.

The design service shall include the parent and its attached parts in the released snapshot when an authorized publisher releases an eligible editable parent.

**Authority and scope.** Publisher. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-718 Release a study bundle
  Scenario: Complete the authorized operation
    Given an eligible editable parent with two subparts
    When the authorized actor requests to release the parent
    Then the released version represents the parent and both parts

  Scenario: Exercise an alternative
    Given an eligible editable parent with two subparts
    When the authorized actor attempts to request a major lock on the eligible parent
    Then the locked bundle includes the same membership

  Scenario: Check the invalid or restricted condition
    Given a subpart is submitted for independent release
    When the actor attempts to release the parent
    Then no independent release is created

  Scenario: Deny an unauthorized operation
    Given an eligible editable parent with two subparts
    And the actor lacks permission for the operation on the target
    When the actor attempts to release the parent
    Then the operation is denied
    And the service discloses no protected result and leaves the target unchanged
```

## BLUE-FEAT-719 Inspect change history

[RECOMMENDED STANDARD] The design service shall expose an authorized attributable history for each recorded design change with exact base and candidate revision, actor and time. Derive a reproducible impact projection from the BLUE-FEAT-717 change keys and pinned dependency graph. Follow affected relationships to declared design consumers, with stable ordering and each target listed once. Identify affected activity schedules, eligibility or consent bindings, capture definitions, terminology and exchange artifacts. Report unknown dependencies as unassessable for activation. Identify each target requiring review or version reissue. The projection neither activates a product nor rewrites earlier clinical, consent or allocation history.

### Acceptance criteria

```gherkin
Scenario: Timing amendment identifies dependencies
  Given visit V2 changes and the approved graph links it to one schedule and two instrument assignments
  When the reviewer inspects the amendment history
  Then the impact lists those exact targets once in stable order and the earlier records remain pinned

Scenario: Unknown dependency blocks activation
  Given the difference changes a consent relationship with no admitted downstream mapping
  When the release owner requests the impact report
  Then the relationship is unassessable and the candidate cannot greenlight that dependent workflow

Scenario: Projection is repeatable
  Given reviewers use identical base, candidate and dependency revisions
  When both request the same impact projection
  Then both see identical keyed effects and attribution

Scenario: Foreign history cannot be inspected
  Given the reviewer has sponsor A access but selects a sponsor B amendment
  When the reviewer requests the history
  Then no change keys, target dependencies or actor evidence are disclosed
```

## BLUE-FEAT-721 Check release authority

[INFERRED: Low] Static evidence includes the study lifecycle guide and historical-read assertions. Study-write permission is documented. A separate release entitlement, quorum and approval workflow are proposed for verification under BLUE-AMB-703.

The design service shall identify the authorized principal responsible for the release for an authorized request to release.

**Authority and scope.** Publisher, reviewer. Require write authority on the target resource. Study and sponsor isolation, including blinded design attributes, remain subject to BLUE-AMB-706.

**Outcome and history.** Check the saved result after success and after denial. Audit detail and event delivery beyond the recorded history checks are unverified. Exercise repeated requests and stale edits against a common starting revision. Deduplication and stale-write behavior are open under BLUE-AMB-701 or BLUE-AMB-707.

```gherkin
Feature: BLUE-FEAT-721 Check release authority
  Scenario: Complete the authorized operation
    Given an eligible draft and a principal explicitly granted release authority
    When the authorized actor requests release
    Then a release is attributable to the authorized principal

  Scenario: Exercise an alternative
    Given an eligible draft and a principal explicitly granted release authority
    When the authorized actor attempts to use a read-only reviewer to inspect the draft
    Then inspection leaves lifecycle state unchanged

  Scenario: Check the invalid or restricted condition
    Given the principal lacks release authority
    When the actor attempts to request release
    Then no release is created
```
