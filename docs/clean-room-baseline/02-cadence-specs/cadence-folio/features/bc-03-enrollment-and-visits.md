# Enrollment and visits

## FOLI-FEAT-719 Record screening

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff enter an assessment for an authorized candidate, Folio shall retain it under that candidate's study and site.

**Boundary.** When assessment and enrollment occur at different times, Folio shall keep the screening assessment available independently of enrollment.

```gherkin
Feature: FOLI-FEAT-719 Record screening
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff enter an assessment for an authorized candidate
    Then Folio retains it under that candidate's study and site

  Scenario: Boundary case
    Given the relevant study policy is active
    When assessment and enrollment occur at different times
    Then Folio keeps the screening assessment available independently of enrollment

  Scenario: Incomplete assessment
    Given a screening assessment missing a protocol-required response
    When site staff request acceptance of the assessment
    Then the assessment remains pending and no accepted assessment is created

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-720 Determine eligibility disposition

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff record eligibility against the selected protocol criteria, Folio shall retain the disposition and any required reasons for failed criteria.

**Boundary.** When an ineligible disposition omits a required reason, Folio shall reject the disposition without changing the accepted assessment.

```gherkin
Feature: FOLI-FEAT-720 Determine eligibility disposition
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff record eligibility against the selected protocol criteria
    Then Folio retains the disposition and any required reasons for failed criteria

  Scenario: Boundary case
    Given the relevant study policy is active
    When an ineligible disposition omits a required reason
    Then Folio rejects the disposition without changing the accepted assessment

  Scenario: Disposition conflicts with criteria
    Given an eligibility rule that marks an affirmative exclusion criterion as disqualifying
    When site staff record an eligible disposition with that exclusion present
    Then the inconsistent disposition is rejected

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-721 Resolve effective consent

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff evaluate consent at a supplied time under the study policy, Folio shall identify the applicable consent version and its recorded disposition at that time.

**Boundary.** When no version applies or versions overlap without an approved precedence rule, Folio shall identify the unresolved consent state without assuming eligibility.

```gherkin
Feature: FOLI-FEAT-721 Resolve effective consent
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff evaluate consent at a supplied time under the study policy
    Then Folio identifies the applicable consent version and its recorded disposition at that time

  Scenario: Boundary case
    Given the relevant study policy is active
    When no version applies or versions overlap without an approved precedence rule
    Then Folio identifies the unresolved consent state without assuming eligibility

  Scenario: Successive consent versions
    Given one consent version ends exactly when a second begins under a half-open interval policy
    When site staff check applicability at the changeover instant
    Then the second version is applicable

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-722 Enroll a participant

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized site worker enrolls a candidate meeting study enrollment conditions, Folio shall associate the participant with the authorized study and site under a study-unique identifier.

**Boundary.** When a concurrent enrollment uses the same identifier, Folio shall accept at most one enrollment and leave the accepted association intact.

```gherkin
Feature: FOLI-FEAT-722 Enroll a participant
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized site worker enrolls a candidate meeting study enrollment conditions
    Then Folio associates the participant with the authorized study and site under a study-unique identifier

  Scenario: Boundary case
    Given the relevant study policy is active
    When a concurrent enrollment uses the same identifier
    Then Folio accepts at most one enrollment and leave the accepted association intact

  Scenario: Enrollment replay
    Given an accepted enrollment with a recorded operation identity
    When site staff retry the identical operation
    Then the original participant and study identifier are returned

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-723 Maintain participant identifiers

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an authorized user records a permitted identifier correction, Folio shall retain the same participant and clinical references after the identifier change.

**Boundary.** When the replacement identifier belongs to another participant, Folio shall reject the change without relinking either record.

```gherkin
Feature: FOLI-FEAT-723 Maintain participant identifiers
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an authorized user records a permitted identifier correction
    Then Folio retains the same participant and clinical references after the identifier change

  Scenario: Boundary case
    Given the relevant study policy is active
    When the replacement identifier belongs to another participant
    Then Folio rejects the change without relinking either record

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-724 Activate a planned schedule

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When an enrolled participant meets the configured activation guards and has an accepted start anchor, Folio shall create the planned timepoints relative to that anchor under the bound protocol version.

**Boundary.** When the enrollment or consent guard fails, Folio shall leave the schedule inactive.

```gherkin
Feature: FOLI-FEAT-724 Activate a planned schedule
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When an enrolled participant meets the configured activation guards and has an accepted start anchor
    Then Folio creates the planned timepoints relative to that anchor under the bound protocol version

  Scenario: Boundary case
    Given the relevant study policy is active
    When the enrollment or consent guard fails
    Then Folio leaves the schedule inactive

  Scenario: Rejected activation
    Given a candidate without an accepted enrollment
    When site staff request schedule activation
    Then the request creates zero appointments

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-725 Apply scheduled date windows

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff propose a date within the applicable configured window and boundary policy, Folio shall accept the date for the selected eligible appointment.

**Boundary.** When a proposal falls on a boundary excluded by the protocol, Folio shall reject it without moving the appointment.

```gherkin
Feature: FOLI-FEAT-725 Apply scheduled date windows
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff propose a date within the applicable configured window and boundary policy
    Then Folio accepts the date for the selected eligible appointment

  Scenario: Boundary case
    Given the relevant study policy is active
    When a proposal falls on a boundary excluded by the protocol
    Then Folio rejects it without moving the appointment

  Scenario: Adjacent-window restriction
    Given overlapping windows and a protocol policy requiring the current date to precede the next opening date
    When site staff propose the next opening date for the current appointment
    Then the request is rejected and the prior appointment date is retained

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-726 Record attendance

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff record an actual date for an eligible planned appointment, Folio shall link the attended occurrence to that appointment and retain the planned date separately.

**Boundary.** When two appointments share the same date, Folio shall bind attendance only to the selected appointment.

```gherkin
Feature: FOLI-FEAT-726 Record attendance
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff record an actual date for an eligible planned appointment
    Then Folio links the attended occurrence to that appointment and retain the planned date separately

  Scenario: Boundary case
    Given the relevant study policy is active
    When two appointments share the same date
    Then Folio binds attendance only to the selected appointment

  Scenario: Conflicting attendance
    Given an appointment with an accepted attended occurrence
    When site staff attempt to create a second incompatible attendance record
    Then the accepted occurrence remains attached and no second attendance is created

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-727 Reconcile a missed appointment

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff record a permitted missed outcome for a planned appointment, Folio shall show the missed disposition under that appointment.

**Boundary.** When authorized staff reverse the disposition under protocol rules, Folio shall retain the former disposition and attribute the reversal.

```gherkin
Feature: FOLI-FEAT-727 Reconcile a missed appointment
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff record a permitted missed outcome for a planned appointment
    Then Folio shows the missed disposition under that appointment

  Scenario: Boundary case
    Given the relevant study policy is active
    When authorized staff reverse the disposition under protocol rules
    Then Folio retains the former disposition and attribute the reversal

  Scenario: Missed status disallowed
    Given an attended appointment with submitted forms and a policy that disallows a direct transition to missed
    When site staff request a missed disposition
    Then the disposition remains attended and its submitted forms remain available

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-728 Insert an unscheduled occurrence

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff record a permitted unscheduled encounter, Folio shall display it in chronological order with a distinct occurrence identity.

**Boundary.** When the insertion changes the displayed position of other visits, Folio shall retain all existing occurrence and form references.

```gherkin
Feature: FOLI-FEAT-728 Insert an unscheduled occurrence
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff record a permitted unscheduled encounter
    Then Folio displays it in chronological order with a distinct occurrence identity

  Scenario: Boundary case
    Given the relevant study policy is active
    When the insertion changes the displayed position of other visits
    Then Folio retains all existing occurrence and form references

  Scenario: Unscheduled insertion rejected
    Given a requested visit kind whose policy does not allow unscheduled insertion
    When site staff request an unscheduled occurrence for that kind
    Then the request creates zero occurrences

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```

## FOLI-FEAT-729 End an active schedule

[OBSERVED] Static clinical interaction or decision evidence supports the capability. The acceptance checks specify the canonical behavior.

**Authority.** Site staff. The operation requires the applicable action grant in the effective tenant, study, site and blinding scope. The workflow contracts apply to version checks, failure and replay.

**Requirement.** When site staff record an allowed cessation time following the applicable visit chronology, Folio shall record cessation on the schedule.

**Boundary.** When a request creates a routine post-cessation appointment, Folio shall deny it unless an approved protocol exception applies.

```gherkin
Feature: FOLI-FEAT-729 End an active schedule
  Scenario: Permitted request
    Given the relevant study policy and scoped grant are active
    When site staff record an allowed cessation time following the applicable visit chronology
    Then Folio records cessation on the schedule

  Scenario: Boundary case
    Given the relevant study policy is active
    When a request creates a routine post-cessation appointment
    Then Folio denies it unless an approved protocol exception applies

  Scenario: Cessation chronology
    Given an active schedule and a protocol disallowing cessation before the latest attended date
    When site staff request cessation before that date
    Then the active interval remains unchanged

  Scenario: Denied request
    Given the caller has no applicable operation grant for the target scope
    When the caller requests this operation
    Then the operation is denied without restricted disclosure or clinical mutation
```


## FOLI-FEAT-764 Schedule an individual visit occurrence

**Origin.** [OBSERVED] Participant scheduling and repeat occurrence surfaces.

**Authority.** Site coordinator. Apply FOLI-FEAT-704 to the operation, its result and any attributable history.

**Requirement.** When an authorized coordinator schedules a permitted visit kind for an enrolled participant at the chosen date, Folio shall create a distinct scheduled occurrence for that participant.

**Qualification.** Verify under FOLI-AMB-718 and the shared interaction rules for clinical operations. Check scoped readback after a lost response before retrying a mutation. A clinical or administrative state change preserves its prior attributable history.

```gherkin
Feature: FOLI-FEAT-764 Schedule an individual visit occurrence
  Scenario: Authorized outcome
    Given an authorized coordinator schedules a permitted visit kind for an enrolled participant at the chosen date
    When Folio processes the request
    Then Folio must create a distinct scheduled occurrence for that participant

  Scenario: Boundary outcome
    Given one occurrence of a singleton visit kind exists
    When the coordinator submits a second scheduling request
    Then the original occurrence remains the only occurrence

  Scenario: Scope denied
    Given the requester has no grant for the target study
    When the requester attempts the operation
    Then Folio returns zero protected data, counts or links
    And the target state remains unchanged
```
