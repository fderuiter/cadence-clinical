# Duplicate review

Use synthetic verification inputs. Restrict case and derived content to the authorized actor and case scope. Role assignment, tenant and study policy remain open under VIGI-AMB-704. Durable event publication and delivery guarantees are open under VIGI-AMB-715.

## VIGI-FEAT-720 Validate candidate pair identity

[OBSERVED] Pair intake assertions. Responsible actors include steward or safety analyst.

The duplicate review surface shall resolve the same two distinct synthetic report identities to one candidate pair identity regardless of orientation.

Operational candidate discovery and case disposition are open under VIGI-AMB-711.

```gherkin
Feature: VIGI-FEAT-720 Validate candidate pair identity
  Scenario: Primary outcome
    Given two distinct report identities in a supplied synthetic pair
    When the steward validates the pair in either orientation
    Then both orientations identify the same candidate

  Scenario: Boundary condition
    Given both identities refer to the same report
    When the corresponding operation is requested
    Then the pair is rejected

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-721 Display evidence of agreement

[OBSERVED] Pair output contract. Responsible actors include steward or safety analyst.

The duplicate review surface shall show matched facts and available contextual agreement evidence for a supplied synthetic pair.

Context can use country and reporting year, country alone or global population.

```gherkin
Feature: VIGI-FEAT-721 Display evidence of agreement
  Scenario: Primary outcome
    Given two reports sharing a product and event with available contextual counts
    When the analyst compares the pair
    Then the trace identifies the shared facts and available contextual agreement evidence

  Scenario: Boundary condition
    Given both event values are absent
    When the corresponding operation is requested
    Then the trace supplies no affirmative event match

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-722 Expose enabled prior-case links

[OBSERVED] Comparison assertions. Responsible actors include steward or safety analyst.

The duplicate review surface shall expose an assessed prior-case link in the comparison trace when that signal is enabled.

Compare dates of the same clinical meaning and respect available precision. Selection bias and precedence are open under VIGI-AMB-711 and VIGI-AMB-712.

```gherkin
Feature: VIGI-FEAT-722 Expose enabled prior-case links
  Scenario: Primary outcome
    Given an enabled ICH E2B(R3) C.1.9 signal and an assessed prior link
    When the analyst compares the pair
    Then the trace shows the link alongside independent inconsistency findings

  Scenario: Boundary condition
    Given the signal is disabled
    When the corresponding operation is requested
    Then the link contributes no decision evidence

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-723 Identify terminology fallback

[OBSERVED] Comparison assertions. Responsible actors include steward or safety analyst.

The duplicate review surface shall identify terminology fallback in the trace whenever used in automatic comparison.

A fatal configuration error stops the batch. Replay and structured versus narrative precedence are open under VIGI-AMB-709 and VIGI-AMB-712.

```gherkin
Feature: VIGI-FEAT-723 Identify terminology fallback
  Scenario: Primary outcome
    Given automatic comparison with a recoverable narrative derivation failure and usable hierarchy
    When the analyst compares the pair
    Then the trace identifies terminology fallback

  Scenario: Boundary condition
    Given the mode uses terminology only and the hierarchy is unavailable
    When the corresponding operation is requested
    Then comparison explicitly reports an unassessed result

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-724 Classify supplied report pairs reproducibly

[RECOMMENDED STANDARD] A delegated safety reviewer shall evaluate scoped case pairs under the same pinned scoring profile. The profile fixes field list, weights, meaningful differences, versioned terminology and field-specific normalization. Compare report identifiers as authority-qualified exact values after trimming outer whitespace. For eligible human-readable fields, normalize Unicode, fold case and normalize internal spacing. Use calendar precision explicitly for dates and exact canonical codes for terminology. A missing, unknown, conflicting-precision or withheld value contributes no comparison weight. Preserve those reasons separately.

A verified conflicting issuer-qualified case identity or other profile-designated decisive discrepancy yields Distinct before scoring. Otherwise with comparable weights $w_j>0$, calculate $s=\sum_j w_j\mathbf{1}_{match}/\sum_j w_j$. A zero denominator or comparable weight below 50 percent of the pinned total yields Insufficient evidence. At $s\ge0.85$ return Candidate duplicate, at $0.60\le s<0.85$ return Review required, and below 0.60 return Distinct. Store exact inputs, normalized evidence, policy and disposition without automatically merging cases.

This is local candidate review. A regulator's ICH E2B(R3) receiver acknowledgement, duplicate decision or accepted follow-up requires an admitted receiver profile and separately correlated external evidence for the exact report version and lineage. Local classification cannot change receiver status.

### Acceptance criteria

```gherkin
Scenario: Threshold equality yields a candidate
  Given eligible fields total 20 weight and normalized matches total 17
  When the authorized analyst classifies the pair
  Then the exact score 0.85 yields Candidate duplicate without merging records

Scenario: Second threshold equality
  Given the comparable weight is 10 and matching weight is 6
  When the analyst evaluates the pair
  Then the result is Review required

Scenario: Unknown fields do not agree
  Given both cases have unknown dates and comparable remaining fields weigh 40 percent of total
  When the analyst runs the scorer
  Then the result is Insufficient evidence and unknown dates add no matching weight

Scenario: Decisive conflict takes precedence
  Given normalized name and other fields match but verified case identities decisively conflict
  When the analyst requests duplicate classification
  Then the result is Distinct regardless of numeric concordance

Scenario: Local score is independent of receiver
  Given a local pair is a candidate duplicate and a follow-up artifact exists without a receiver response
  When an operator queries receiver status
  Then the follow-up remains unacknowledged and the local decision remains visible only in scope

Scenario: Foreign case denied
  Given a West-only analyst selects a pair with an East case
  When the analyst requests comparison
  Then no pair evidence, score or relationship is disclosed
```

## VIGI-FEAT-725 Inspect a saved pair decision

[OBSERVED] Review presentation assertions. Responsible actors include steward or safety analyst.

The duplicate review surface shall present the selected saved pair decision with its available evidence.

This local restricted review applies to synthetic study evidence. Exact summaries and review authority are open under VIGI-AMB-710.

```gherkin
Feature: VIGI-FEAT-725 Inspect a saved pair decision
  Scenario: Primary outcome
    Given a saved decision with supporting evidence
    When the analyst opens the selected trace
    Then the decision appears with its available evidence

  Scenario: Boundary condition
    Given screening detail was never supplied
    When the corresponding operation is requested
    Then the screening section is absent

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```
