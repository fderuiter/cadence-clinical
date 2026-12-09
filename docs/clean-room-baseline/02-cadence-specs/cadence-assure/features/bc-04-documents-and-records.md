# Documents and records

All interactions use the authorized tenant and applicable study, site or system scope. Apply the custody, revision, denial and replay rules in ASSU-WF-701 through ASSU-WF-710 as applicable. ASSU-NFR-701 governs disclosure and denied writes. Context confidence and unresolved controls appear in the ambiguity register.

## ASSU-FEAT-724 Draft identification

**Origin** [OBSERVED] Evidence comes from document-control procedure and approval metadata.

**Authority** Author. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given an identified change or a new document proposal, the responsible actor shall record the author, document identity and candidate revision together.

**Exceptions and alternate paths** If the document identity conflicts with another document, keep the existing identity assigned to its original document. If the proposed draft identifies an applicable procedure or template edition, retain that edition reference in the draft.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-724 Draft identification
  Scenario: Record the expected outcome
    Given an identified change or a new document proposal
    When the responsible actor proceeds to create a draft
    Then the resulting evidence shows that they record the author, document identity and candidate revision together

  Scenario: Handle an exception
    Given an identified change or a new document proposal
    And the document identity conflicts with another document
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to keep the existing identity assigned to its original document

  Scenario: Handle an alternate condition
    Given an identified change or a new document proposal
    And the proposed draft identifies an applicable procedure or template edition
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to retain that edition reference in the draft

  Scenario: Preserve authority for the decision
    Given an identified change or a new document proposal
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-725 Independent review

**Origin** [OBSERVED] Evidence comes from document-control and review procedures.

**Authority** Designated reviewer. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a candidate revision submitted by another person, the responsible actor shall associate the decision with the reviewed revision.

**Exceptions and alternate paths** If the reviewer is the submitter, leave that revision without independent approval. If changes are needed, return revision-specific comments and keep the candidate unreleased.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-725 Independent review
  Scenario: Record the expected outcome
    Given a candidate revision submitted by another person
    When the responsible actor proceeds to record the review decision against the submitted revision
    Then the resulting evidence shows that they associate the decision with the reviewed revision

  Scenario: Handle an exception
    Given a candidate revision awaiting review
    And the reviewer is the submitter
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to leave that revision without independent approval

  Scenario: Handle an alternate condition
    Given a candidate revision submitted by another person
    And changes are needed
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to return revision-specific comments and keep the candidate unreleased

  Scenario: Preserve authority for the decision
    Given a candidate revision submitted by another person
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-726 Authorized release and training assessment

**Origin** [OBSERVED] Evidence comes from document-control procedure.

**Authority** Quality-authorized releaser. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a successfully reviewed revision, the responsible actor shall identify the released revision in the controlled document list.

**Exceptions and alternate paths** If independent approval is missing, leave the candidate unreleased. If the revision changes how staff perform the process, record the releaser’s training decision for that revision.

**Release evidence** Approval attests to the reviewed content. The release decision identifies the issued edition. The source leaves the effective-use date open. A release review can distinguish the training assessment from evidence that training occurred.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-726 Authorized release and training assessment
  Scenario: Record the expected outcome
    Given a successfully reviewed revision
    When the responsible actor proceeds to release the reviewed revision
    Then the resulting evidence shows that they identify the released revision in the controlled document list

  Scenario: Handle an exception
    Given a successfully reviewed revision
    And independent approval is missing
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to leave the candidate unreleased

  Scenario: Handle an alternate condition
    Given a successfully reviewed revision
    And the revision changes how staff perform the process
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to record the releaser’s training decision for that revision

  Scenario: Preserve authority for the decision
    Given a successfully reviewed revision
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-727 Periodic and external reference review

**Origin** [OBSERVED] Evidence comes from document-control and external reference procedures.

**Authority** Process owner or quality representative. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a controlled document due under its review schedule, the responsible actor shall identify the next review date in the controlled list.

**Exceptions and alternate paths** If the review finds a referenced edition unsuitable, refer the affected document for assessment. If an external reference remains suitable, record that the reference was checked.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-727 Periodic and external reference review
  Scenario: Record the expected outcome
    Given a controlled document due under its review schedule
    When the responsible actor proceeds to review its continuing suitability
    Then the resulting evidence shows that they identify the next review date in the controlled list

  Scenario: Handle an exception
    Given a controlled document due under its review schedule
    And the review finds a referenced edition unsuitable
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to refer the affected document for assessment

  Scenario: Handle an alternate condition
    Given a controlled document due under its review schedule
    And an external reference remains suitable
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to record that the reference was checked

  Scenario: Preserve authority for the decision
    Given a controlled document due under its review schedule
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-728 Obsolete and superseded document archival

**Origin** [OBSERVED] Evidence comes from document-control procedure.

**Authority** Quality representative. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a released document declared obsolete, the responsible actor shall preserve the released edition for historical review during retention.

**Exceptions and alternate paths** If no replacement exists, remove the obsolete edition from current-use selection without inventing a successor. If a replacement is released, identify the replacement as current and preserve the earlier edition in the archive.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-728 Obsolete and superseded document archival
  Scenario: Record the expected outcome
    Given a released document declared obsolete
    When the responsible actor proceeds to archive its released edition
    Then the resulting evidence shows that they preserve the released edition for historical review during retention

  Scenario: Handle an exception
    Given a released document declared obsolete
    And no replacement exists
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to remove the obsolete edition from current-use selection without inventing a successor

  Scenario: Handle an alternate condition
    Given a released document declared obsolete
    And a replacement is released
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to identify the replacement as current and preserve the earlier edition in the archive

  Scenario: Preserve authority for the decision
    Given a released document declared obsolete
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-729 Record authorship and creation

**Origin** [OBSERVED] Evidence comes from record-control procedure and record forms.

**Authority** Record author. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given process evidence ready to capture, the responsible actor shall attribute the record to an author and creation date.

**Exceptions and alternate paths** If an applicable template edition is known, associate the record with that edition. If no template applies, capture the evidence with authorship and creation date.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-729 Record authorship and creation
  Scenario: Record the expected outcome
    Given process evidence ready to capture
    When the responsible actor proceeds to create a quality record
    Then the resulting evidence shows that they attribute the record to an author and creation date

  Scenario: Handle an exception
    Given process evidence ready to capture
    And an applicable template edition is known
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to associate the record with that edition

  Scenario: Handle an alternate condition
    Given process evidence ready to capture
    And no template applies
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to capture the evidence with authorship and creation date

  Scenario: Preserve authority for the decision
    Given process evidence ready to capture
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-730 Conditional record review

**Origin** [OBSERVED] Evidence comes from record-control procedure and review forms.

**Authority** Designated record reviewer. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a record whose governing procedure requires approval, the responsible actor shall make the review outcome distinguishable from record creation.

**Exceptions and alternate paths** If a required approval is missing, leave the record without an approved disposition. If the governing process requires no review, allow ordinary record custody without a review decision.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-730 Conditional record review
  Scenario: Record the expected outcome
    Given a record whose governing procedure requires approval
    When the responsible actor proceeds to record a designated approval against the record
    Then the resulting evidence shows that they make the review outcome distinguishable from record creation

  Scenario: Handle an exception
    Given a record whose governing procedure requires approval
    And a required approval is missing
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to leave the record without an approved disposition

  Scenario: Handle an alternate condition
    Given a record whose governing procedure requires approval
    And the governing process requires no review
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to allow ordinary record custody without a review decision

  Scenario: Preserve authority for the decision
    Given a record whose governing procedure requires approval
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-731 Assessed minor correction

**Origin** [OBSERVED] Evidence comes from record-control procedure.

**Authority** Record author under process policy. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given a record with a spelling error that does not change the facts, the responsible actor shall document the assessed correction against the existing record.

**Exceptions and alternate paths** If the proposed change alters a material fact, refer it for replacement. If the significance of the amendment is uncertain, defer amendment pending classification.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-731 Assessed minor correction
  Scenario: Record the expected outcome
    Given a record with a spelling error that does not change the facts
    When the responsible actor proceeds to assess the proposed correction before applying it
    Then the resulting evidence shows that they document the assessed correction against the existing record

  Scenario: Handle an exception
    Given a record with a spelling error that does not change the facts
    And the proposed change alters a material fact
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to refer it for replacement

  Scenario: Handle an alternate condition
    Given a record with a spelling error that does not change the facts
    And the significance of the amendment is uncertain
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to defer amendment pending classification

  Scenario: Preserve authority for the decision
    Given a record with a spelling error that does not change the facts
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-732 Replacement and prior-record archival

**Origin** [OBSERVED] Evidence comes from record-control procedure.

**Authority** Process owner. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given an existing record requiring a material amendment, the responsible actor shall preserve the former record as historical evidence.

**Exceptions and alternate paths** If the replacement has not been established, keep the predecessor available under its existing status. If the governing process requires review of the replacement, apply the record review rule to the replacement.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-732 Replacement and prior-record archival
  Scenario: Record the expected outcome
    Given an existing record requiring a material amendment
    When the responsible actor proceeds to create a replacement record and archive its predecessor
    Then the resulting evidence shows that they preserve the former record as historical evidence

  Scenario: Handle an exception
    Given an existing record requiring a material amendment
    And the replacement has not been established
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to keep the predecessor available under its existing status

  Scenario: Handle an alternate condition
    Given an existing record requiring a material amendment
    And the governing process requires review of the replacement
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to apply the record review rule to the replacement

  Scenario: Preserve authority for the decision
    Given an existing record requiring a material amendment
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```

## ASSU-FEAT-733 Retention and historical retrieval

**Origin** [INFERRED: Medium] Retention and historical access are supported, while a specific retrieval authorization contract is a Cadence interpretation. Evidence comes from record-control procedure and controlled release guidance.

**Authority** Records custodian and authorized reviewer. Decisions apply to the identified item in the owning quality scope.

**Requirement** Given an archived record within its applicable retention period, the responsible actor shall produce the retained historical record.

**Exceptions and alternate paths** If the requester has no custody access, disclose zero record contents. If the record is technical documentation with a device-lifecycle retention rule, evaluate its retention against the device lifecycle anchor.

### Acceptance criteria

```gherkin
Feature: ASSU-FEAT-733 Retention and historical retrieval
  Scenario: Record the expected outcome
    Given an archived record within its applicable retention period
    When the responsible actor proceeds to retrieve the record for authorized review
    Then the resulting evidence shows that they produce the retained historical record

  Scenario: Handle an exception
    Given an archived record within its applicable retention period
    And the requester has no custody access
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to disclose zero record contents

  Scenario: Handle an alternate condition
    Given an archived record within its applicable retention period
    And the record is technical documentation with a device-lifecycle retention rule
    When the responsible actor evaluates the case
    Then the resulting disposition reflects the requirement to evaluate its retention against the device lifecycle anchor

  Scenario: Preserve authority for the decision
    Given an archived record within its applicable retention period
    When a person outside the assigned authority attempts to finalize the outcome
    Then the procedural review accepts no decision from that person as authoritative
```
