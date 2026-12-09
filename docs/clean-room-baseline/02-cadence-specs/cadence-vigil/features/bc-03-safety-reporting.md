# Safety reporting

Use synthetic verification inputs. Restrict case and derived content to the authorized actor and case scope. Role assignment, tenant and study policy remain open under VIGI-AMB-704. Durable event publication and delivery guarantees are open under VIGI-AMB-715.

## VIGI-FEAT-711 Decode a local safety document

[OBSERVED] Conversion and intake assertions. Responsible actors include processor, exchange operator, reviewer or steward.

The reporting surface shall open successfully decoded single-report XML as an editable candidate.

Intake creates an editable candidate. The saved case is established separately. Profile fidelity is open under VIGI-AMB-701.

```gherkin
Feature: VIGI-FEAT-711 Decode a local safety document
  Scenario: Primary outcome
    Given a supported XML document containing one report
    When the processor imports it
    Then the decoded report opens for editing

  Scenario: Boundary condition
    Given the document is unreadable
    When the corresponding operation is requested
    Then no editable output is returned

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-712 Encode a local safety document

[OBSERVED] Local conversion assertions. Responsible actors include processor, exchange operator, reviewer or steward.

The reporting surface shall produce a local XML document from supported accepted report content.

The result is a local document. Transport and receiver acknowledgement are open under VIGI-AMB-706.

```gherkin
Feature: VIGI-FEAT-712 Encode a local safety document
  Scenario: Primary outcome
    Given an accepted encodable report with two sources
    When the exchange operator requests encoding
    Then the resulting XML decodes locally into a report with both sources

  Scenario: Boundary condition
    Given the case cannot be encoded
    When the corresponding operation is requested
    Then no successful artifact is returned

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-713 Render a CIOMS case view

[INFERRED: Medium] Presentation contract. Responsible actors include processor, exchange operator, reviewer or steward.

The reporting surface shall display content from the selected stored case in its CIOMS view.

Projection and effective authorization are open under VIGI-AMB-704.

```gherkin
Feature: VIGI-FEAT-713 Render a CIOMS case view
  Scenario: Primary outcome
    Given a selected case in scope
    When the reviewer requests its CIOMS view
    Then the result presents content from that case

  Scenario: Boundary condition
    Given the selection has no match
    When the corresponding operation is requested
    Then no other case appears in the response

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-714 Label a masked disclosure candidate

[OBSERVED] Synthetic presentation assertions. Responsible actors include processor, exchange operator, reviewer or steward.

The reporting surface shall visibly label a masked synthetic disclosure candidate.

Assess repeat-value consistency, clinical versus reporting dates and supported precision. Operational use is open under VIGI-AMB-710.

```gherkin
Feature: VIGI-FEAT-714 Label a masked disclosure candidate
  Scenario: Primary outcome
    Given a prepared masked synthetic presentation
    When the steward opens the candidate
    Then the presentation displays its masking status

  Scenario: Boundary condition
    Given its presentation consistency constraints conflict
    When the corresponding operation is requested
    Then the discrepancy is available for review

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-715 Invalidate stale disclosure dispositions

[OBSERVED] Content binding assertions. Responsible actors include processor, exchange operator, reviewer or steward.

The reporting surface shall invalidate a disposition when the finding or text to which it is bound changes.

Record reviewer attribution, date and rationale. Regulatory signature applicability is open under VIGI-AMB-705.

```gherkin
Feature: VIGI-FEAT-715 Invalidate stale disclosure dispositions
  Scenario: Primary outcome
    Given a disposition bound to specific text or a finding
    When the reviewed content changes
    Then the existing disposition loses clearance effect

  Scenario: Boundary condition
    Given the reviewer withholds eligible text
    When the corresponding operation is requested
    Then regeneration omits the withheld original text

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-716 Block disclosure on rendered findings

[OBSERVED] Rendered output assertions. Responsible actors include processor, exchange operator, reviewer or steward.

The reporting surface shall block shareable export while a rendered blocking finding remains unresolved.

Recipient eligibility, linkage and small-cell exposure remain open under VIGI-AMB-710.

```gherkin
Feature: VIGI-FEAT-716 Block disclosure on rendered findings
  Scenario: Primary outcome
    Given a blocking finding in rendered text or attributes
    When the steward attempts shareable export
    Then the attempt emits no shareable output

  Scenario: Boundary condition
    Given all blocking findings have been resolved
    When the corresponding operation is requested
    Then the scan adds no export block

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```

## VIGI-FEAT-717 Require approval for current release content

[OBSERVED] Release manifest assertions. Responsible actors include processor, exchange operator, reviewer or steward.

The reporting surface shall require release approval bound to the current digest of the cleared synthetic candidate.

A candidate without approval can enter disclosure review. Keep restricted companion material in steward custody. This contract applies to synthetic evidence presentations.

```gherkin
Feature: VIGI-FEAT-717 Require approval for current release content
  Scenario: Primary outcome
    Given a cleared candidate and approval bound to its current digest
    When the steward requests release
    Then the output displays release status with a shareable manifest that excludes restricted mapping and secrets

  Scenario: Boundary condition
    Given approval refers to an earlier candidate
    When the corresponding operation is requested
    Then release is denied

  Scenario: Unauthorized request
    Given an actor without authority for the selected operation and its data
    When the actor requests the operation
    Then the boundary denies the request without exposing restricted content or applying changes
```
