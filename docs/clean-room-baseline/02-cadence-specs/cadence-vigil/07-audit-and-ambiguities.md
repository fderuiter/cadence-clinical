# Coverage and ambiguities

Human release pending. Observations reflect static evidence. Acceptance scenarios await authorized execution.

| Area | Confidence and evidence | Canonical coverage |
| --- | --- | --- |
| Intake and maintenance | High for current-case assertions, low for lineage guarantees | VIGI-FEAT-701 through VIGI-FEAT-705 |
| Validation and reference data | High for specific field, relationship and lookup assertions | VIGI-FEAT-706 through VIGI-FEAT-710 |
| Local reporting | High for conversion, medium for presentation, low for receiver acceptance | VIGI-FEAT-711 through VIGI-FEAT-713 |
| Synthetic disclosure | High for rendering and release assertions, low for production policy | VIGI-FEAT-714 through VIGI-FEAT-717 |
| Attribution and operation guards | High for basic contracts, low for platform assurance | VIGI-FEAT-718 and VIGI-FEAT-719 |
| Synthetic pair review | High for supplied-pair assertions, low for operational duplicate discovery | VIGI-FEAT-720 through VIGI-FEAT-725 |

All dispositions below are open.

| ID | Evidence tension, gap and impact | Owner and required disposition |
| --- | --- | --- |
| VIGI-AMB-701 | Local ICH E2B(R3) alignment leaves the exact guide, envelope, missingness, precision and regional receiver constraints unresolved. | Exchange owner to select applicable profile and demonstrate independent exchange fidelity. |
| VIGI-AMB-702 | Versioned lookup does not establish production vocabulary membership enforcement at each handoff. | Terminology owner to pin licensed releases and compare unknown and wrong-release outcomes. |
| VIGI-AMB-703 | Current-state edits coexist with correction metadata. Follow-up identity continuity, authority, version guards and nullification remain open. | Safety operations to verify competing corrections, history, chronology and amendment decisions under VIGI-ADR-701. |
| VIGI-AMB-704 | Credential gates establish basic access. Effective identity, role separation, tenant, sponsor, study, site and blinding authority remain open. | Platform identity and tenancy owners with Safety operations to review a common scoped authorization outcome. Verify zero cross-tenant or blinded case, count or projection exposure. Compatibility affects every case surface. |
| VIGI-AMB-705 | Mutation attribution and digest-bound disclosure approval serve different purposes. Durable audit, electronic signatures, retention, legal hold and restore remain open. | Quality and platform owners to determine intended use and shared audit and signature bindings. Verify prior-value reconstruction and version-linked signature export. Compatibility affects existing activity records and approval artifacts. |
| VIGI-AMB-706 | Local conversion, pair classification and receiver replay yield different outcomes. Receiver acknowledgement, duplicate submission and compensation are unsupported. | Exchange owner to choose a handoff under VIGI-ADR-702 and test message identity and follow-up correlation. |
| VIGI-AMB-707 | Save acceptance, explicit validation and encoding have separate preconditions. Mandatory coverage and error aggregation remain unresolved. | Safety operations to compare all three operations using the same invalid synthetic report. |
| VIGI-AMB-708 | File acceptance leaves terminology activation, concurrent load, partial load and replacement semantics open. | Terminology owner to verify failed and competing loads under VIGI-ADR-703. |
| VIGI-AMB-709 | Partial frozen inputs can invoke derivation. Repeated sampling alone gives no decision replay guarantee. | Research owner to set complete coverage and replay rules under VIGI-ADR-704. |
| VIGI-AMB-710 | Rendered screening addresses selected risks. Exact evidence and small cells can still expose linkage. | Data steward to set recipients, residual thresholds and artifact custody under VIGI-ADR-705. |
| VIGI-AMB-711 | Pair preflight checks supplied candidates. External cohort construction, holdout eligibility and link-derived reference bias remain open. | Study lead to own independence and link-sensitivity testing. Safety operations to decide whether operational discovery or adjudication belongs here. |
| VIGI-AMB-712 | Comparison can admit enriched demographic candidates while research tabulation prefers structured candidates. | Clinical data steward to verify distinct precedence policies. |
| VIGI-AMB-713 | USDM and FHIR spine ownership is shared. Case linkage profiles, identifiers, scopes and mapping loss lack evidence. | Platform interoperability owner to review study and patient linkage delta. Verify scoped round-trip and denied foreign links. Compatibility affects future case references. |
| VIGI-AMB-714 | Shared notifications have no evidenced case delivery contract. | Platform notification owner and Safety operations to decide triggers, recipients, data minimization and retry. Verify revocation before send and duplicate suppression. Compatibility affects subscribers and event payloads. |
| VIGI-AMB-715 | Local operations provide no end-to-end ordering, paging, queue recovery or deferred timing guarantee. | Service owner to define concurrency, event delivery, replay boundaries and service targets before deployment. |
| VIGI-AMB-716 | Regulatory clocks, review and approval routing, escalation, causal assessment and signal management are unsupported by the scoped workflows. | Safety operations and Quality to decide intended use, jurisdiction, ownership and applicable handoffs. |
