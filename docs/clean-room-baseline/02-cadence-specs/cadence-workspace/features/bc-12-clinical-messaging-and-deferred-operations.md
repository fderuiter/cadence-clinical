# Clinical messaging and deferred operations

These obligations apply when the corresponding interaction is admitted for the deployment and exposed through Workspace. The authoritative service owns the decision and state. Workspace presents the authorized result in the current effective scope. Tenant, study, site and blinding controls require verification under WORK-NFR-701. Verify direct and derivative disclosure as specified in WORK-AMB-716. Timing, retries and concurrent behavior require boundary-specific verification where the feature provides no guarantee. Queue receipt, processing outcome and recipient delivery are separate transitions. Deployable exchange profiles and delivery guarantees remain open in WORK-AMB-719.

## WORK-FEAT-773 Accept a clinical message into the queue

[OBSERVED] Evidence includes queued intake save assertions.

The authoritative service shall assign a durable queue reference to an accepted message submitted without one.

**Actors and authority** — Integration consumer. The operation requires the applicable grant or configured worker authority.

Queue acceptance acknowledges receipt only. Duplicate suppression and transport acknowledgement are open under WORK-AMB-719.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-773 Accept a clinical message into the queue
  Scenario: Authorized operation
    Given a permitted intake caller and a valid new queue entry with no reference
    When the caller submits the entry
    Then the stored entry has a retrievable reference

  Scenario: Boundary case
    Given a valid entry supplied with an eligible reference
    When the caller submits it
    Then the stored entry retains that reference

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```

## WORK-FEAT-774 Record an inbound processing outcome

[OBSERVED] Evidence includes processing archive and parse failure assertions.

The authoritative service shall record a processing error when an authorized worker cannot parse a queued message.

**Actors and authority** — Operations administrator, Authorized worker. The operation requires the applicable grant or configured worker authority.

An entry already marked as being processed is rejected on a competing attempt. Transport acknowledgements and recovery after partial clinical writes remain open.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-774 Record an inbound processing outcome
  Scenario: Authorized operation
    Given a queued message accepted by the configured processor
    When the worker processes it successfully
    Then an archived outcome is recorded

  Scenario: Boundary case
    Given a queued message the configured processor cannot parse
    When the worker processes it
    Then an error outcome is recorded and there is no successful archive outcome for that attempt

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```

## WORK-FEAT-775 Close visits by scheduled policy

[OBSERVED] Evidence includes scheduled visit closure and service assertions.

The authoritative service shall close active nonvoided visits selected by the configured closure policy when the scheduled action runs.

**Actors and authority** — Operations administrator, Authorized worker. The operation requires the applicable grant or configured worker authority.

Schedule and eligibility are deployment inputs. Preserve encounter-period consistency under WORK-FEAT-749.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-775 Close visits by scheduled policy
  Scenario: Authorized operation
    Given an active nonvoided visit eligible under the configured type and time rules
    When the scheduled action runs
    Then the visit has a stop time

  Scenario: Boundary case
    Given a voided visit or an active visit of an excluded type
    When the scheduled action runs
    Then the visit's stop time is unchanged

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```

## WORK-FEAT-776 Track deferred delivery per recipient

[OBSERVED] Evidence includes deferred delivery tracking and listener integration assertions.

The authoritative service shall track delivery outcomes independently for each configured recipient of an event.

**Actors and authority** — Operations administrator, Configured recipient. The operation requires the applicable grant or configured worker authority.

Independent status does not establish exactly-once consumption or ordering. See WORK-AMB-719.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-776 Track deferred delivery per recipient
  Scenario: Authorized operation
    Given an eligible event and two configured recipients, one temporarily unavailable
    When the worker attempts both deliveries
    Then the successful recipient and failing recipient have distinct outcomes

  Scenario: Boundary case
    Given a recipient has exhausted the configured retry allowance
    When the worker records the final failed attempt
    Then that delivery is recorded as failed

  Scenario: Authority is absent
    Given a caller without authority to administer deferred delivery
    When the caller requests operational delivery information
    Then no restricted result is disclosed
```

## WORK-FEAT-777 Requeue a failed deferred event

[OBSERVED] Evidence includes failed event retry and processing claim assertions.

The authoritative service shall return a failed event to pending on an authorized retry request.

**Actors and authority** — Operations administrator, Authorized worker. The operation requires the applicable grant or configured worker authority.

A retry changes eligibility for processing. The evidence does not guarantee delivery, replay retention or duplicate suppression for recipient side effects.

### Acceptance criteria

```gherkin
Feature: WORK-FEAT-777 Requeue a failed deferred event
  Scenario: Authorized operation
    Given a failed event eligible for retry
    When an authorized operator requests retry
    Then the event is pending for processing

  Scenario: Boundary case
    Given a pending event already claimed by one worker
    When a second worker attempts to claim it
    Then the second claim fails

  Scenario: Authority is absent
    Given an authenticated caller or worker without the required authority
    When they request the protected interaction
    Then no requested state change is committed
```
