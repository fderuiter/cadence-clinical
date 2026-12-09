# Quality oversight

All interactions use the authorized tenant and applicable study, site or system scope. Apply the custody, revision, denial and replay rules in ASSU-WF-701 through ASSU-WF-710 as applicable. ASSU-NFR-701 governs disclosure and denied writes. Context confidence and unresolved controls appear in the ambiguity register.

## ASSU-FEAT-744 Risk-informed audit planning

**Origin** [OBSERVED] Evidence comes from internal audit procedure.

**Authority** Quality manager and audit lead. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given an audit programme covering a process with repeated findings, the responsible actor shall account for the repeated findings in the programme.

**Exceptions and alternate paths** If a nominated auditor performs the work being audited, select an independent auditor. If organizational change affects the scope, reflect the change in the programme assessment.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-744 Risk-informed audit planning
  Scenario: Record the expected outcome
    Given an audit programme covering a process with repeated findings
    When the responsible actor proceeds to plan the audit coverage
    Then the resulting evidence shows that they account for the repeated findings in the programme

  Scenario: Handle an exception
    Given an audit programme covering a process with repeated findings
    And a nominated auditor performs the work being audited
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to select an independent auditor

  Scenario: Handle an alternate condition
    Given an audit programme covering a process with repeated findings
    And organizational change affects the scope
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to reflect the change in the programme assessment

  Scenario: Preserve authority for the decision
    Given an audit programme covering a process with repeated findings
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-745 Audit findings and report sign-off

**Origin** [OBSERVED] Evidence comes from internal audit procedure and report form.

**Authority** Audit lead, area lead and quality manager. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given an audit with findings and agreed follow-up, the responsible actor shall retain the findings and sign-off in the audit evidence.

**Exceptions and alternate paths** If the area lead disputes the findings, refer the unresolved disagreement for quality disposition. If the report is agreed, obtain the applicable area and quality sign-offs.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-745 Audit findings and report sign-off
  Scenario: Record the expected outcome
    Given an audit with findings and agreed follow-up
    When the responsible actor proceeds to record and sign the findings report
    Then the resulting evidence shows that they retain the findings and sign-off in the audit evidence

  Scenario: Handle an exception
    Given an audit with findings and agreed follow-up
    And the area lead disputes the findings
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to refer the unresolved disagreement for quality disposition

  Scenario: Handle an alternate condition
    Given an audit with findings and agreed follow-up
    And the report is agreed
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to obtain the applicable area and quality sign-offs

  Scenario: Preserve authority for the decision
    Given an audit with findings and agreed follow-up
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-746 Audit follow-up and effectiveness

**Origin** [OBSERVED] Evidence comes from internal audit procedure.

**Authority** Quality manager and audit team. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given an audit finding with implemented corrective action, the responsible actor shall sign off the finding after effectiveness is confirmed.

**Exceptions and alternate paths** If an outstanding nonconformity lacks evidence of effective correction, leave final audit closure pending. If all audit nonconformities have been signed off, complete the final audit sign-off.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-746 Audit follow-up and effectiveness
  Scenario: Record the expected outcome
    Given an audit finding with implemented corrective action
    When the responsible actor proceeds to evaluate effectiveness at follow-up
    Then the resulting evidence shows that they sign off the finding after effectiveness is confirmed

  Scenario: Handle an exception
    Given an audit finding with implemented corrective action
    And an outstanding nonconformity lacks evidence of effective correction
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to leave final audit closure pending

  Scenario: Handle an alternate condition
    Given an audit finding with implemented corrective action
    And all audit nonconformities have been signed off
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to complete the final audit sign-off

  Scenario: Preserve authority for the decision
    Given an audit finding with implemented corrective action
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-747 Management review and assigned measures

**Origin** [OBSERVED] Evidence comes from management review procedure and signed report form.

**Authority** Management, quality manager and process owners. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given review inputs including prior actions and process results, the responsible actor shall produce a report recording decisions and assigned measures.

**Exceptions and alternate paths** If a previous measure has unconfirmed effectiveness, record its status for follow-up. If the review identifies a resource or process improvement, include the agreed measure in the report.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-747 Management review and assigned measures
  Scenario: Record the expected outcome
    Given review inputs including prior actions and process results
    When the responsible actor proceeds to conduct the management review
    Then the resulting evidence shows that they produce a report recording decisions and assigned measures

  Scenario: Handle an exception
    Given review inputs including prior actions and process results
    And a previous measure has unconfirmed effectiveness
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to record its status for follow-up

  Scenario: Handle an alternate condition
    Given review inputs including prior actions and process results
    And the review identifies a resource or process improvement
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to include the agreed measure in the report

  Scenario: Preserve authority for the decision
    Given review inputs including prior actions and process results
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```
