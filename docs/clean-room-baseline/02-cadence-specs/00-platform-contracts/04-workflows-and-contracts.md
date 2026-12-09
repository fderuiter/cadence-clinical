# Workflows and contracts

## PLAT-WF-701 Protected deferred exchange

The caller submits a scoped query or export with a profile and intended result. The service checks PLAT-FEAT-701 and PLAT-FEAT-702 at admission. Admission acknowledges the request. Execution and retrieval apply the authorization checks in PLAT-FEAT-702. The product binding declares stable sort keys, cursor lifetime and consistency model. A cursor binds the authorized query and selected scope. Invalid, expired or mismatched cursors return an error. Each bulk contract declares all-or-nothing or per-item results and reports the disposition per permitted unit. PLAT-FEAT-705 governs exchange validation. The owner declares queue deadline and result retention before enabling the interaction. On timeout, report terminal status and withhold incomplete output unless the profile explicitly defines partial results.

```mermaid
sequenceDiagram
  actor Caller
  participant Service
  participant Worker
  Caller->>Service: Request exchange
  Service-->>Caller: Authorized admission and job reference
  Service->>Worker: Deferred request and scope
  Worker->>Worker: Reevaluate authority and validate profile
  Caller->>Service: Request status or result
  Service-->>Caller: Authorized outcome or permitted denial
```

## PLAT-WF-702 Regulated change and disclosure

Record and audit commitment are one observable outcome under PLAT-FEAT-703. If durable evidence is unavailable, the applicable change fails without successful acknowledgement. A caller retry submits the same operation identity or a fresh version precondition according to the declared interaction. Emergency disclosure applies PLAT-FEAT-704, including its evidence-before-disclosure gate. Failure returns a permissible outcome without disclosure. Subsequent corrections and signatures identify their own version.

## PLAT-WF-703 Event handoff

The producer makes an eligible event available under PLAT-FEAT-706. Subscription owners declare ordered or unordered mode, supported event schema versions, the ordering key and gap disposition authority if ordered. Apply the acknowledgement deadlines, retry limits, replay horizon and deduplication floor in PLAT-FEAT-706. Ordering across keys or subscriptions is unspecified. A deduplication window must cover the authorized redelivery horizon for a binding claiming effect-once processing. Endpoint acceptance and consumer business completion are distinct states unless the endpoint contract explicitly couples them. Replay observes the same access and blinding rules as initial delivery. PLAT-FEAT-707 governs operational correlation.
