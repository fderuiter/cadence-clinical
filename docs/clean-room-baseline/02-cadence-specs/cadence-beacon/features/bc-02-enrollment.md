# Enrollment

Apply the authority and disclosure controls in BEAC-NFR-701. Mutations use scoped operation identities and record applicable outcomes under BEAC-NFR-705. See the workflow and ambiguity registers for decision-dependent behavior.

## BEAC-FEAT-709 Recruitment sites

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Enrollment administrator.

Given a study within delegated administration scope and a valid site definition, Beacon shall list the new site for recruitment under that study when the administrator registers the site.

```gherkin
Feature: Recruitment sites
  Scenario: Authorized outcome
    Given a study within delegated administration scope and a valid site definition
    When the administrator registers the site
    Then the site is listed for recruitment under that study
  Scenario: Boundary outcome
    Given the target study falls outside the delegation
    When Beacon evaluates the operation or its status
    Then the site registry is unchanged
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-710 Scoped roster report

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Enrollment staff.

Given a study with two sites and staff assigned to only one, Beacon shall limit returned roster rows and counts to the assigned site when the staff member queries the roster.

```gherkin
Feature: Scoped roster report
  Scenario: Authorized outcome
    Given a study with two sites and staff assigned to only one
    When the staff member queries the roster
    Then all returned people and counts are from the assigned site
  Scenario: Boundary outcome
    Given staff authorized for both sites filter to one
    When Beacon evaluates the operation or its status
    Then the response contains only that site's rows and counts
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-711 Roster import

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Enrollment staff.

Given a valid batch and delegated import authority for its site, Beacon shall list accepted batch entries in the designated site roster when the staff member imports the batch.

```gherkin
Feature: Roster import
  Scenario: Authorized outcome
    Given a valid batch and delegated import authority for its site
    When the staff member imports the batch
    Then the accepted entries appear in the designated site roster
  Scenario: Boundary outcome
    Given a request names a site outside the import grant
    When Beacon evaluates the operation or its status
    Then no roster entries are created
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-712 Versioned eligibility screening

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Candidate.

Given the study entry version defines a screening assessment, Beacon shall present the prompts for the current entry version when the candidate opens screening.

```gherkin
Feature: Versioned eligibility screening
  Scenario: Authorized outcome
    Given the study entry version defines a screening assessment
    When the candidate opens screening
    Then the candidate receives prompts for that entry version
  Scenario: Boundary outcome
    Given the study requires no assessment
    When Beacon evaluates the operation or its status
    Then entry omits the screening step
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-713 Eligibility outcome

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Candidate.

Given the candidate answers the effective assessment and meets every required condition, Beacon shall report eligibility for the assessed entry version when the candidate submits screening.

```gherkin
Feature: Eligibility outcome
  Scenario: Authorized outcome
    Given the candidate answers the effective assessment and meets every required condition
    When the candidate submits screening
    Then Beacon reports eligibility for that entry version
  Scenario: Boundary outcome
    Given a mandatory criterion fails
    When Beacon evaluates the operation or its status
    Then Beacon reports an unsuccessful screening outcome without creating membership
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-714 Invitation validation

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Candidate.

Given a valid unused invitation for the selected study, Beacon shall accept the invitation as entry evidence for the selected study when the candidate presents the invitation.

```gherkin
Feature: Invitation validation
  Scenario: Authorized outcome
    Given a valid unused invitation for the selected study
    When the candidate presents the invitation
    Then Beacon accepts the invitation as entry evidence
  Scenario: Boundary outcome
    Given the invitation is expired, redeemed or for another study
    When Beacon evaluates the operation or its status
    Then entry is denied without consuming an unrelated invitation
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-715 Account registration binding

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Candidate.

Given the registration inputs are valid and the entry context identifies a study and version, Beacon shall carry the study and entry version into the account registration request when the candidate registers.

```gherkin
Feature: Account registration binding
  Scenario: Authorized outcome
    Given the registration inputs are valid and the entry context identifies a study and version
    When the candidate registers
    Then Beacon carries both study and entry version into account registration
  Scenario: Boundary outcome
    Given registration fails
    When Beacon evaluates the operation or its status
    Then Beacon shows failure without indicating active membership
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-716 Membership confirmation

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Candidate.

Given entry criteria are satisfied and the scoped membership authority confirms enrollment, Beacon shall report active membership for the confirmed study when the candidate checks enrollment.

```gherkin
Feature: Membership confirmation
  Scenario: Authorized outcome
    Given entry criteria are satisfied and the scoped membership authority confirms enrollment
    When the candidate checks enrollment
    Then Beacon reports active membership for that study
  Scenario: Boundary outcome
    Given account creation succeeds while confirmation is unresolved
    When Beacon evaluates the operation or its status
    Then Beacon reports pending membership and exposes no active-member tasks
  Scenario: Additional boundary
    Given an open study uses no invitation and all other entry criteria are met
    When the authority confirms enrollment
    Then Beacon reports active membership without an invitation
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-717 Account verification binding

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Participant.

Given the identity authority accepts proof for the pending account used for study entry, Beacon shall reflect verification for the account identified by the accepted proof when the participant completes verification.

```gherkin
Feature: Account verification binding
  Scenario: Authorized outcome
    Given the identity authority accepts proof for the pending account used for study entry
    When the participant completes verification
    Then Beacon reflects verification for that account
  Scenario: Boundary outcome
    Given proof is invalid or bound to another account
    When Beacon evaluates the operation or its status
    Then Beacon shows no verification for the target account
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-718 Account recovery binding

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Participant.

Given the identity authority accepts recovery proof for the verified account, Beacon shall restore access only within the recovered identity's current membership authorization when the participant completes recovery.

```gherkin
Feature: Account recovery binding
  Scenario: Authorized outcome
    Given the identity authority accepts recovery proof for the verified account
    When the participant completes recovery
    Then Beacon allows access under the restored identity and current membership authorization
  Scenario: Boundary outcome
    Given proof is invalid or expired
    When Beacon evaluates the operation or its status
    Then access remains blocked
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-719 Study-bound session

[INFERRED: Medium] Evidence basis is entry, registry and identity interactions. Actor and authority context is Participant.

Given a verified session resolves to the active membership for the selected study, Beacon shall return only tasks for the membership bound to the session when the participant requests protected tasks.

```gherkin
Feature: Study-bound session
  Scenario: Authorized outcome
    Given a verified session resolves to the active membership for the selected study
    When the participant requests protected tasks
    Then Beacon returns tasks for that membership
  Scenario: Boundary outcome
    Given the session identifies a different participant or study
    When Beacon evaluates the operation or its status
    Then Beacon returns no task data or counts
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-720 Withdrawal recording

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Participant or delegated staff.

Given an active membership and authorized confirmed withdrawal under the study policy, Beacon shall retain the withdrawal decision in the affected membership history when the withdrawal authority records the decision.

```gherkin
Feature: Withdrawal recording
  Scenario: Authorized outcome
    Given an active membership and authorized confirmed withdrawal under the study policy
    When the withdrawal authority records the decision
    Then the membership history shows withdrawal for that study
  Scenario: Boundary outcome
    Given the person has an active membership in another study
    When Beacon evaluates the operation or its status
    Then the other membership is unchanged
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-721 Withdrawal guidance

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Participant.

Given the study uses staff-assisted withdrawal, Beacon shall provide the study-authorized withdrawal contact when the participant requests withdrawal instructions.

```gherkin
Feature: Withdrawal guidance
  Scenario: Authorized outcome
    Given the study uses staff-assisted withdrawal
    When the participant requests withdrawal instructions
    Then Beacon directs the participant to the study-authorized contact
  Scenario: Boundary outcome
    Given the participant views the guidance only
    When Beacon evaluates the operation or its status
    Then membership stays in its existing state
  Scenario: Additional boundary
    Given the participant signs out or disconnects a device
    When the participant checks membership again
    Then Beacon shows no new withdrawal decision
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

## BEAC-FEAT-722 Withdrawal propagation

[OBSERVED] Evidence basis is entry, registry and identity interactions. Actor and authority context is Response custodian.

Given a withdrawal is committed for a membership with a response association, Beacon shall request the response custodian to apply the decision to the affected association when the enrollment domain initiates propagation.

```gherkin
Feature: Withdrawal propagation
  Scenario: Authorized outcome
    Given a withdrawal is committed for a membership with a response association
    When the enrollment domain initiates propagation
    Then the custodian receives a withdrawal instruction for that association
  Scenario: Boundary outcome
    Given propagation is interrupted
    When Beacon evaluates the operation or its status
    Then the unconfirmed handoff remains outstanding
  Scenario: Denied scope
    Given the caller lacks authority for the requested study or protected record
    When the caller attempts the operation
    Then Beacon exposes zero protected records and makes zero protected changes
```

