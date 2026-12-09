# Quality change and corrective action

All interactions use the authorized tenant and applicable study, site or system scope. Apply the custody, revision, denial and replay rules in ASSU-WF-701 through ASSU-WF-710 as applicable. ASSU-NFR-701 governs disclosure and denied writes. Context confidence and unresolved controls appear in the ambiguity register.

## ASSU-FEAT-734 Change request and origin

**Origin** [OBSERVED] Evidence comes from change-management and document-control procedures.

**Authority** Change requester and process owner. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a proposed change with a reported origin, the responsible actor shall associate the request with its origin where applicable.

**Exceptions and alternate paths** If the original issue reference is unavailable, make the traceability gap visible for review. If the proposal concerns a quality process rather than a product feature, refer the proposal for quality impact assessment.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-734 Change request and origin
  Scenario: Record the expected outcome
    Given a proposed change with a reported origin
    When the responsible actor proceeds to register the change request
    Then the resulting evidence shows that they associate the request with its origin where applicable

  Scenario: Handle an exception
    Given a proposed change with a reported origin
    And the original issue reference is unavailable
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to make the traceability gap visible for review

  Scenario: Handle an alternate condition
    Given a proposed change with a reported origin
    And the proposal concerns a quality process rather than a product feature
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to refer the proposal for quality impact assessment

  Scenario: Preserve authority for the decision
    Given a proposed change with a reported origin
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-735 Impact and external assessment

**Origin** [OBSERVED] Evidence comes from change-management procedure.

**Authority** Quality manager and risk reviewer. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a proposed change that may modify a risk control, the responsible actor shall record the affected controls and the significance decision.

**Exceptions and alternate paths** If external reassessment is required, refer the change for external assessment. If the change introduces a new hazard, include it in risk assessment.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-735 Impact and external assessment
  Scenario: Record the expected outcome
    Given a proposed change that may modify a risk control
    When the responsible actor proceeds to assess the change’s impact
    Then the resulting evidence shows that they record the affected controls and the significance decision

  Scenario: Handle an exception
    Given a proposed change that may modify a risk control
    And external reassessment is required
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to refer the change for external assessment

  Scenario: Handle an alternate condition
    Given a proposed change that may modify a risk control
    And the change introduces a new hazard
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to include it in risk assessment

  Scenario: Preserve authority for the decision
    Given a proposed change that may modify a risk control
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-736 Requirements and risk traceability

**Origin** [OBSERVED] Evidence comes from change-management procedure and revision evidence form.

**Authority** Process owner and risk reviewer. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a change with an amended requirement and an affected hazard, the responsible actor shall trace the dated requirement amendment to the originating request.

**Exceptions and alternate paths** If a new risk is identified, update the hazard evidence and identify its control. If the change adds a requirement, record the addition date and its source.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-736 Requirements and risk traceability
  Scenario: Record the expected outcome
    Given a change with an amended requirement and an affected hazard
    When the responsible actor proceeds to update the controlled change evidence
    Then the resulting evidence shows that they trace the dated requirement amendment to the originating request

  Scenario: Handle an exception
    Given a change with an amended requirement and an affected hazard
    And a new risk is identified
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to update the hazard evidence and identify its control

  Scenario: Handle an alternate condition
    Given a change with an amended requirement and an affected hazard
    And the change adds a requirement
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to record the addition date and its source

  Scenario: Preserve authority for the decision
    Given a change with an amended requirement and an affected hazard
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-737 Verification and release disposition

**Origin** [OBSERVED] Evidence comes from change and verification procedures and results form.

**Authority** Release authority and designated risk approver. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a change with amended requirements and newly assessed residual risk, the responsible actor shall allow release only after applicable validation and verification pass and residual risk is approved.

**Exceptions and alternate paths** If required regression evidence fails, withhold release. If a verification deviation remains unresolved, leave the deviation for documented disposition before completing verification.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-737 Verification and release disposition
  Scenario: Record the expected outcome
    Given a change with amended requirements and newly assessed residual risk
    When the responsible actor proceeds to evaluate it for release
    Then the resulting evidence shows that they allow release only after applicable validation and verification pass and residual risk is approved

  Scenario: Handle an exception
    Given a change with amended requirements and newly assessed residual risk
    And required regression evidence fails
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to withhold release

  Scenario: Handle an alternate condition
    Given a change with amended requirements and newly assessed residual risk
    And a verification deviation remains unresolved
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to leave the deviation for documented disposition before completing verification

  Scenario: Preserve authority for the decision
    Given a change with amended requirements and newly assessed residual risk
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-738 Issue intake and escalation

**Origin** [OBSERVED] Evidence comes from issue intake form and nonconformity and capa procedures.

**Authority** Reporter and quality manager or delegate. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a reported quality issue with supporting observations, the responsible actor shall record the quality decision on whether to initiate CAPA.

**Exceptions and alternate paths** If nonconformity is found after delivery, escalate it through the CAPA pathway. If recurrence qualifies as a trend under policy, initiate CAPA and retain the issue relationship.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-738 Issue intake and escalation
  Scenario: Record the expected outcome
    Given a reported quality issue with supporting observations
    When the responsible actor proceeds to triage it under the applicable escalation policy
    Then the resulting evidence shows that they record the quality decision on whether to initiate CAPA

  Scenario: Handle an exception
    Given a reported quality issue with supporting observations
    And nonconformity is found after delivery
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to escalate it through the CAPA pathway

  Scenario: Handle an alternate condition
    Given a reported quality issue with supporting observations
    And recurrence qualifies as a trend under policy
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to initiate CAPA and retain the issue relationship

  Scenario: Preserve authority for the decision
    Given a reported quality issue with supporting observations
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-739 Immediate containment

**Origin** [OBSERVED] Evidence comes from nonconformity and capa procedures.

**Authority** Quality manager and safety officer. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a post-delivery issue needing immediate safety consideration, the responsible actor shall capture the selected containment action on the case.

**Exceptions and alternate paths** If continued use is proposed as a concession without justification or approval, withhold the concession. If containment requires a controlled change, refer it to change control.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-739 Immediate containment
  Scenario: Record the expected outcome
    Given a post-delivery issue needing immediate safety consideration
    When the responsible actor proceeds to assess interim action with the safety officer
    Then the resulting evidence shows that they capture the selected containment action on the case

  Scenario: Handle an exception
    Given a post-delivery issue needing immediate safety consideration
    And continued use is proposed as a concession without justification or approval
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to withhold the concession

  Scenario: Handle an alternate condition
    Given a post-delivery issue needing immediate safety consideration
    And containment requires a controlled change
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to refer it to change control

  Scenario: Preserve authority for the decision
    Given a post-delivery issue needing immediate safety consideration
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-740 Investigation and action risk

**Origin** [OBSERVED] Evidence comes from capa procedure.

**Authority** Quality manager and subject matter contributor. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a CAPA requiring investigation, the responsible actor shall make the identified cause available on the case.

**Exceptions and alternate paths** If the proposed action introduces a significant new risk, identify a mitigating action. If the proposed action changes a regulated process, assess its implications for applicable requirements.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-740 Investigation and action risk
  Scenario: Record the expected outcome
    Given a CAPA requiring investigation
    When the responsible actor proceeds to record the investigation outcome
    Then the resulting evidence shows that they make the identified cause available on the case

  Scenario: Handle an exception
    Given a CAPA requiring investigation
    And the proposed action introduces a significant new risk
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to identify a mitigating action

  Scenario: Handle an alternate condition
    Given a CAPA requiring investigation
    And the proposed action changes a regulated process
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to assess its implications for applicable requirements

  Scenario: Preserve authority for the decision
    Given a CAPA requiring investigation
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-741 Action ownership and deadlines

**Origin** [OBSERVED] Evidence comes from capa procedure and intake form.

**Authority** Quality manager and action assignee. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given an investigated CAPA with corrective actions, the responsible actor shall make the assigned owner and deadline visible for each action.

**Exceptions and alternate paths** If an applicable reporting schedule constrains the due date, use the applicable schedule in deciding the deadline. If criticality changes, reassess the deadline under the governing policy.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-741 Action ownership and deadlines
  Scenario: Record the expected outcome
    Given an investigated CAPA with corrective actions
    When the responsible actor proceeds to assign the actions and due dates
    Then the resulting evidence shows that they make the assigned owner and deadline visible for each action

  Scenario: Handle an exception
    Given an investigated CAPA with corrective actions
    And an applicable reporting schedule constrains the due date
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to use the applicable schedule in deciding the deadline

  Scenario: Handle an alternate condition
    Given an investigated CAPA with corrective actions
    And criticality changes
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to reassess the deadline under the governing policy

  Scenario: Preserve authority for the decision
    Given an investigated CAPA with corrective actions
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-742 Implementation verification

**Origin** [OBSERVED] Evidence comes from capa procedure and closure aid.

**Authority** Quality manager or permitted delegate. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given an assignee’s implementation evidence, the responsible actor shall record implementation proof separately from effectiveness.

**Exceptions and alternate paths** If the evidence does not demonstrate implementation, leave implementation unverified. If implementation is verified and effectiveness evidence is pending, leave the CAPA open.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-742 Implementation verification
  Scenario: Record the expected outcome
    Given an assignee’s implementation evidence
    When the responsible actor proceeds to verify the action was carried out
    Then the resulting evidence shows that they record implementation proof separately from effectiveness

  Scenario: Handle an exception
    Given an assignee’s implementation evidence
    And the evidence does not demonstrate implementation
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to leave implementation unverified

  Scenario: Handle an alternate condition
    Given an assignee’s implementation evidence
    And implementation is verified and effectiveness evidence is pending
    When the responsible actor evaluates the case
    Then the CAPA remains open
    And the case has no closure date recorded as a completed decision

  Scenario: Preserve authority for the decision
    Given an assignee’s implementation evidence
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-743 Effectiveness review and closure

**Origin** [OBSERVED] Evidence comes from capa procedure and closure aid.

**Authority** Quality manager or permitted delegate. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a verified action with evidence demonstrating effectiveness, the responsible actor shall retain the effectiveness outcome and closure date in the case evidence.

**Exceptions and alternate paths** If the effectiveness check is missing, leave the CAPA open. If a permitted delegate completes the review during the manager’s absence, attribute the review to the delegate.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-743 Effectiveness review and closure
  Scenario: Record the expected outcome
    Given a verified action with evidence demonstrating effectiveness
    When the responsible actor proceeds to complete the effectiveness review and close the CAPA
    Then the resulting evidence shows that they retain the effectiveness outcome and closure date in the case evidence

  Scenario: Handle an exception
    Given a verified action with evidence demonstrating effectiveness
    And the effectiveness check is missing
    When the responsible actor evaluates the case
    Then the CAPA remains open
    And the case has no closure date recorded as a completed decision

  Scenario: Handle an alternate condition
    Given a verified action with evidence demonstrating effectiveness
    And a permitted delegate completes the review during the manager’s absence
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to attribute the review to the delegate

  Scenario: Preserve authority for the decision
    Given a verified action with evidence demonstrating effectiveness
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```
