# Platform feature matrix

| Feature ID | Bounded context | Capability | Origin | Actors | Criticality | Feature |
| --- | --- | --- | --- | --- | --- | --- |
| PLAT-FEAT-701 | bc-01 | Identity and delegated access | [INFERRED: High] | Human, delegated application, workload | P0 | [Feature](features/bc-01-identity-and-delegation.md) |
| PLAT-FEAT-702 | bc-02 | Sponsor, study and site isolation | [INFERRED: High] | Principal, scope administrator, deferred worker | P0 | [Feature](features/bc-02-tenant-isolation.md) |
| PLAT-FEAT-703 | bc-03 | Regulated audit and signatures | [INFERRED: High] | Record operator, signer, auditor, assurance owner | P0 | [Feature](features/bc-03-audit-and-signatures.md) |
| PLAT-FEAT-704 | bc-04 | Blinding and emergency disclosure | [INFERRED: Medium] | Blinded study user, emergency requester, policy approver | P0 | [Feature](features/bc-04-blinding.md) |
| PLAT-FEAT-705 | bc-05 | USDM and FHIR core spine | [INFERRED: High] | Design publisher, clinical custodian, exchange client | P1 | [Feature](features/bc-05-clinical-exchange.md) |
| PLAT-FEAT-706 | bc-06 | Asynchronous event and webhook delivery | [INFERRED: Medium] | Producer, subscriber, replay operator | P1 | [Feature](features/bc-06-event-delivery.md) |
| PLAT-FEAT-707 | bc-07 | Privacy-safe telemetry | [RECOMMENDED STANDARD] | Service, telemetry owner, authorized operator | P0 | [Feature](features/bc-07-telemetry.md) |
| PLAT-FEAT-708 | bc-08 | Accessible shared UI chrome | [RECOMMENDED STANDARD] | Interface user, UI owner, accessibility reviewer | P1 | [Feature](features/bc-08-accessible-chrome.md) |
