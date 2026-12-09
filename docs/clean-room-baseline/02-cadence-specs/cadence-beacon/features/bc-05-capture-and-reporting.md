# Capture and reporting

Apply the authority and disclosure controls in BEAC-NFR-701. Mutations use scoped operation identities and record applicable outcomes under BEAC-NFR-705. See the workflow and ambiguity registers for decision-dependent behavior.

## BEAC-FEAT-736 Assigned questionnaire selection

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant.

Given the participant can open an assignment and its exact instrument revision is available, Beacon shall present the questionnaire revision bound to the assignment when the participant selects the task.

```gherkin
Feature: Assigned questionnaire selection
  Scenario: Authorized outcome
    Given the participant can open an assignment and its exact instrument revision is available
    When the participant selects the task
    Then Beacon presents the questionnaire bound to that assignment
  Scenario: Boundary outcome
    Given the bound revision cannot be resolved
    When Beacon evaluates the operation or its status
    Then the task reports unavailable without opening a substitute
  Scenario: Additional boundary
    Given a configured task view has a valid assignment and study session
    When the participant opens the task through that view
    Then Beacon opens the bound questionnaire revision
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-737 Resume saved work

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant.

Given the participant owns saved unfinished answers for a still-open assignment, Beacon shall restore saved answers and unanswered items for the occurrence when the participant resumes the assignment.

```gherkin
Feature: Resume saved work
  Scenario: Authorized outcome
    Given the participant owns saved unfinished answers for a still-open assignment
    When the participant resumes the assignment
    Then Beacon restores the draft including unanswered optional items
  Scenario: Boundary outcome
    Given a draft belongs to a different occurrence
    When Beacon evaluates the operation or its status
    Then its answers are absent from the current occurrence
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-738 Answer validation during capture

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant.

Given the questionnaire specifies typed answers and required items, Beacon shall accept valid answers as draft progress when the participant enters valid answers.

```gherkin
Feature: Answer validation during capture
  Scenario: Authorized outcome
    Given the questionnaire specifies typed answers and required items
    When the participant enters valid answers
    Then Beacon accepts the entries as draft progress
  Scenario: Boundary outcome
    Given a required value is missing or has an invalid type at completion
    When Beacon evaluates the operation or its status
    Then Beacon identifies the item and blocks completion
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-739 Local completion status

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant.

Given the participant completes valid work on a surface that records local completion, Beacon shall report local completion for the relevant assignment when the surface reports task status.

```gherkin
Feature: Local completion status
  Scenario: Authorized outcome
    Given the participant completes valid work on a surface that records local completion
    When the surface reports task status
    Then Beacon displays local completion
  Scenario: Boundary outcome
    Given delivery remains pending
    When Beacon evaluates the operation or its status
    Then the status shows pending delivery alongside local completion
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-740 Study response attribution

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant.

Given a valid membership and an applicable response association, Beacon shall attribute the response to the study participant reference bound to the membership when Beacon prepares a response for custody.

```gherkin
Feature: Study response attribution
  Scenario: Authorized outcome
    Given a valid membership and an applicable response association
    When Beacon prepares a response for custody
    Then the response uses the participant reference for that membership's study
  Scenario: Boundary outcome
    Given the current session differs from the response owner
    When Beacon evaluates the operation or its status
    Then the handoff is blocked
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-741 Response submission

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant.

Given a scoped response satisfies the assignment, instrument and submission rules, Beacon shall report an acknowledgement that identifies the receiver's processing outcome when the participant submits it within the permitted window.

```gherkin
Feature: Response submission
  Scenario: Authorized outcome
    Given a scoped response satisfies the assignment, instrument and submission rules
    When the participant submits it within the permitted window
    Then the receiver acknowledges its defined processing outcome
  Scenario: Boundary outcome
    Given the occurrence or participant reference is unknown or a required answer is absent
    When Beacon evaluates the operation or its status
    Then no accepted answer record is created
  Scenario: Additional boundary
    Given the participant lost the acknowledgement after handoff
    When the participant checks scoped status
    Then Beacon distinguishes an unresolved submission from durable receipt
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-742 Timed response handoff

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant and response custodian.

Given a response includes schedule and item or completion times, Beacon shall preserve scheduled, answer and completion times as distinguishable values in the handoff when Beacon hands it to the receiver.

```gherkin
Feature: Timed response handoff
  Scenario: Authorized outcome
    Given a response includes schedule and item or completion times
    When Beacon hands it to the receiver
    Then the receiver can distinguish schedule, answer and completion times
  Scenario: Boundary outcome
    Given receipt occurs after reconnection
    When Beacon evaluates the operation or its status
    Then receipt time remains separately available
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-743 Queued delivery retry

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant.

Given an authorized pending response has a temporary delivery failure, Beacon shall retry delivery under the original scoped submission identity when connectivity returns within approved retry limits.

```gherkin
Feature: Queued delivery retry
  Scenario: Authorized outcome
    Given an authorized pending response has a temporary delivery failure
    When connectivity returns within approved retry limits
    Then Beacon retries under the original scoped submission identity
  Scenario: Boundary outcome
    Given authority has been revoked
    When Beacon evaluates the operation or its status
    Then automatic upload is held for the authorized disposition policy
  Scenario: Additional boundary
    Given the retry budget is exhausted before receipt
    When the participant checks delivery status
    Then Beacon retains an unresolved or failed outcome for review
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-744 Durable receipt status

[RECOMMENDED STANDARD] Evidence basis is ALCOA+ integrity and reconstructible clinical receipt. Actor and authority context is Participant.

Given the response reached transport acceptance with no clinical receipt, Beacon shall show that durable receipt remains unresolved when the participant checks status.

```gherkin
Feature: Durable receipt status
  Scenario: Authorized outcome
    Given the response reached transport acceptance with no clinical receipt
    When the participant checks status
    Then Beacon reports the durable outcome as unresolved
  Scenario: Boundary outcome
    Given the custodian confirms a matching durable receipt
    When Beacon evaluates the operation or its status
    Then Beacon shows durable receipt for the matching submission
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-745 Submission replay

[RECOMMENDED STANDARD] Evidence basis is ALCOA+ integrity and reconstructible clinical receipt. Actor and authority context is Participant and response custodian.

Given the receiver committed a submission and its receipt was lost, Beacon shall return the previously issued receipt when the same authorized identity and content are replayed.

```gherkin
Feature: Submission replay
  Scenario: Authorized outcome
    Given the receiver committed a submission and its receipt was lost
    When the same authorized identity and content are replayed
    Then the receiver returns the original receipt
  Scenario: Boundary outcome
    Given the same identity carries different content
    When Beacon evaluates the operation or its status
    Then the receiver reports conflict and preserves the original record
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-746 Recorded progress report

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant.

Given one scoped occurrence is recorded as completed and another is missed, Beacon shall count the completed and missed occurrences in separate totals when the participant opens the progress report.

```gherkin
Feature: Recorded progress report
  Scenario: Authorized outcome
    Given one scoped occurrence is recorded as completed and another is missed
    When the participant opens the progress report
    Then Beacon counts the occurrences in separate totals
  Scenario: Boundary outcome
    Given only local completion or transport acceptance is known
    When Beacon evaluates the operation or its status
    Then the occurrence does not contribute to recorded completion
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-747 Scoped answer retrieval

[INFERRED: Medium] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Response recipient.

Given the recipient has response-read authority for the requested study and occurrence, Beacon shall return the answer subset authorized by the response-read grant when the recipient requests recorded answers.

```gherkin
Feature: Scoped answer retrieval
  Scenario: Authorized outcome
    Given the recipient has response-read authority for the requested study and occurrence
    When the recipient requests recorded answers
    Then Beacon returns the authorized answer subset
  Scenario: Boundary outcome
    Given ordinary roster access is the recipient's only grant
    When Beacon evaluates the operation or its status
    Then no answers or answer counts are disclosed
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-748 Recruitment and answer separation

[INFERRED: Medium] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Response recipient.

Given an answer record is linked to separate recruitment details, Beacon shall return the study-scoped response reference with zero recruitment contact fields when a response reader requests the answer record.

```gherkin
Feature: Recruitment and answer separation
  Scenario: Authorized outcome
    Given an answer record is linked to separate recruitment details
    When a response reader requests the answer record
    Then Beacon returns the study-scoped reference without recruitment contacts
  Scenario: Boundary outcome
    Given the reader requests identity linkage without a separate grant
    When Beacon evaluates the operation or its status
    Then linkage disclosure is denied
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-749 Study-scoped response reference

[OBSERVED] Evidence basis is capture, exchange and progress interactions. Actor and authority context is Participant.

Given a participant has an authorized membership and requests its response association, Beacon shall return the response association reference scoped to the study when the custodian resolves the association.

```gherkin
Feature: Study-scoped response reference
  Scenario: Authorized outcome
    Given a participant has an authorized membership and requests its response association
    When the custodian resolves the association
    Then Beacon returns the reference for that study
  Scenario: Boundary outcome
    Given the same participant is enrolled in a second study
    When Beacon evaluates the operation or its status
    Then the other association resolves only within its own study
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

