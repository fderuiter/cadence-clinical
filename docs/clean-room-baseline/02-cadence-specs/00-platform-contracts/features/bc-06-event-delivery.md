# bc-06 Asynchronous event and webhook delivery

## PLAT-FEAT-706 Asynchronous event and webhook delivery

[RECOMMENDED STANDARD] The producer owns event identity, version and scope. The delivery owner owns subscription timing and order. The consumer owns durable receipt and application outcome.

Send the first eligible attempt within 60 seconds of owner commitment. Allow 30 seconds after each transmission for durable acknowledgement. Retry retryable rejection or timeout after delays of 30, 60, 120 and 240 seconds measured from failure or timeout. There are at most five attempts per delivery run. Invalid payload, incompatible version and revoked scope stop the run immediately. An exhausted or terminal run enters an access-controlled dead-letter state with a scoped reason and attempt history. Preserve stable event identity and exact original version. Record a new attempt identity per transmission.

An authorized operator may open one manual replay run for the same event within seven days of original commitment. The same bounded attempts apply but no attempt may start or acknowledge after that horizon. Retain duplicate-effect evidence for at least eight days from commitment. Commit the effect and receipt together under the subscription and event identity. Transport receipt alone supplies no business-completion claim.

Declare ordered or unordered mode on a subscription. Ordered delivery is per ordering key, with later events held until the prior event has a durable receipt or an authorized reasoned gap decision. Recheck authority at each transmission and retrieval under PLAT-FEAT-701 and PLAT-FEAT-704.

### Acceptance criteria

```gherkin
Scenario: Initial attempt and timeout
  Given an eligible event commits at 12:00:00 UTC and its first transmission starts at 12:00:15 UTC
  When the receiver does not acknowledge it
  Then the attempt times out at 12:00:45 UTC and its first retry is due at 12:01:15 UTC

Scenario: Acknowledgement lost after a durable effect
  Given the recipient committed event E and durable receipt R but the reply was lost
  When a retry with the same event and a new attempt identity arrives
  Then the consumer returns R and creates no second business effect

Scenario: Dead-letter ceiling
  Given the fifth attempt times out
  When the delivery owner evaluates the run
  Then it enters dead-letter state and the authorized operator sees five attempts with no automatic sixth

Scenario: Denied replay and expired replay
  Given a subscriber is revoked and a separate retained event is eight days old
  When an operator requests replay of both
  Then neither transmits and the operator receives a scoped reason only

Scenario: Ordered gap blocks the successor
  Given event E1 has terminally failed and E2 is later on the same ordered key
  When the subscription processes E2 before a gap disposition
  Then E2 remains held without affecting another ordering key
```
