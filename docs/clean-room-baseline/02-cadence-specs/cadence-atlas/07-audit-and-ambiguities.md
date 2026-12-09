# Evidence coverage and decision register

Human release is pending. Confidence describes the quality of behavioral evidence, with deployment assurance outstanding.

| Area | Confidence | Abstract evidence and canonical coverage |
| --- | --- | --- |
| Study and roster | High for setup, medium for deferred delivery | Scoped interactions and roster guards. ATLA-FEAT-701–710. |
| Recruitment and visits | High for guards, medium for policy edges | Operational forms, transition histories, scheduling interactions and documented report selections. ATLA-FEAT-711–724. |
| Intake and filing | High for supported interactions, medium for recovery | Upload, collection, processor status and classification controls. Trial-file taxonomy applicability has low runtime confidence. ATLA-FEAT-725–735. |
| Version custody and review | High for versions and edit guards, medium for races and policy | Version assertion, content readback and configurable workflow surfaces. Regulated signing and version-bound review are candidate controls where applicable. ATLA-FEAT-736–750. |
| Access, discovery and blinding | High for settled direct access and search, low for immediate parity | Grant and discovery assertions and constrained reasoned disclosure. ATLA-FEAT-751–761. |
| Retention, evidence and exchange | Medium for activity, versions and selected exchange interactions, low for regulated custody and completeness | Retention configuration, version readback, approval intent and public baseline. ATLA-FEAT-762–777. |

## Open product decisions

All dispositions below are open until the named owners approve the outcome and retain objective verification.

| ID | Unresolved choice and impact | Decision owner and verification |
| --- | --- | --- |
| ATLA-AMB-701 | Site may be a grant boundary or an organizational reference. Sponsor partition and precedence for overlapping roles remain unresolved. | Operations and security. Compare local writes, study-wide oversight and cross-tenant and cross-site denials. ATLA-ADR-701. |
| ATLA-AMB-702 | Reporting may count distinct current-status participants or a series of qualifying milestones. Corrections and cutoff must have explicit counting and replay semantics. | Recruitment and reporting. Compare an enrollment and correction at two cutoffs. Generate during the correction and revoke pickup access. ATLA-WF-702. |
| ATLA-AMB-703 | Dedicated emergency authority, reason vocabulary, revocation and oversight visibility remain open. Journal detail and routine projections could disclose an assignment. | Study security. Compare authorized dedicated disclosure and routine outputs, errors, counts and notices before and after revocation. ATLA-FEAT-760, ATLA-FEAT-761. |
| ATLA-AMB-704 | Anchor precedence, collision warning versus blocking, concurrency and reissuance of issued appointments remain open. | Scheduling. Exercise competing saves, changed anchors, adjacency, DST and downstream delivery. ATLA-WF-703. |
| ATLA-AMB-705 | A mutable working journal and regulated evidence have different retention and correction obligations. Cross-surface linkage and original-value preservation need evidence. | Quality and custody. Reconstruct amended decisions, inspect a missing event and verify authorized views. ATLA-NFR-703. |
| ATLA-AMB-706 | Durable acceptance, finite retry, terminal feedback, effect ordering, expiry and manual recovery remain open after partial completion. | Operations. Replay after lost acknowledgement, interrupt before and after commit and compare effect reconciliation and recipient eligibility. ATLA-WF-704. |
| ATLA-AMB-707 | Intended use, jurisdiction, retention basis and regulatory control applicability remain undecided. | Quality and privacy. Review assessment evidence and effective editions before any regulated claim. ATLA-NFR-703, ATLA-NFR-712. |
| ATLA-AMB-708 | Classification may apply differently to interactive, collected and bulk records. Scope, taxonomy edition and required metadata need approval. | Trial records. Run the same missing, wrong and valid values through each channel and compare decisions. ATLA-FEAT-729, ATLA-FEAT-730. |
| ATLA-AMB-709 | Some draft save policies update in place, whereas retained versions require identifiable immutable bytes. Receipt and assembly may precede selection. Missing current bytes, metadata continuity and stale writes require disposition. | Content owner. Test draft policies, empty-current retrieval, concurrent check-in and retention of historical content. ATLA-FEAT-736–745. |
| ATLA-AMB-710 | Destination grants for copies are inferred. Placement changes can affect explicit grants, derivative access and inherited authorization before discovery converges. | Security and content. Compare origin-only and destination-only readers after move, copy and restore, including counts and artifacts. ATLA-WF-706. |
| ATLA-AMB-711 | Decide assignment, trigger, escalation, version replacement, resubmission and signature use. Human and timed actions may race. | Review and quality. Exercise a replaced pending version, concurrent decisions and replay of actions. ATLA-WF-705. |
| ATLA-AMB-712 | Taxonomy edition, expectation rules, eligible review states, date semantics and denominators require approval. Candidate completeness policy has no verified runtime corroboration. | Trial records. Confirm or revise cutoff, refiling and equality rules with separate study and site fixtures. ATLA-WF-707. |
| ATLA-AMB-713 | Choose inspection access or portable copy scope, pickup authorization and mixed-access behavior. Decide receipt tracking and cancellation versus completion. | Exchange and records. Revoke one version after completion and compare pickup, status and recipient evidence. ATLA-WF-708. |
| ATLA-AMB-714 | Retention periods, hold precedence, restore location, cutoff and audit survival require intended-use disposition. | Records management. Exercise hold and restore around the cutoff and reconcile readable evidence after disposition. ATLA-WF-709. |
| ATLA-AMB-715 | Exact repository profile, mappings, transfer trust, interface negotiation and compatible versions remain unsupported by independent evidence. | Interoperability. Pin profiles and run valid, invalid, replay and privilege-separated round trips. ATLA-WF-710. |
| ATLA-AMB-716 | Immediate revocation, freshness during outages, paging validity, capacity and deferred service budgets need deployment evidence. | Security and operations. Measure from acknowledgement through convergence, including withheld surfaces, retry exhaustion and expiry. ATLA-WF-706, ATLA-NFR-708. |

## Proposed shared contract changes

Shared contract IDs and ownership require review against approved contract snapshots. The following Cadence Atlas decisions capture compatibility requirements pending that review.

| ID | Proposed responsibility and Cadence Atlas binding | Owner and compatibility verification |
| --- | --- | --- |
| ATLA-AMB-717 | Shared identity and tenancy should resolve authenticated principal, applicable scope, assurance and revocation. Cadence Atlas owns study role and object operation bindings. | Platform identity and study security. Verify human and service principals, granular scope, privilege changes, default denial and zero exposure in direct and deferred work. ATLA-FEAT-751, ATLA-NFR-701 and ATLA-NFR-702. |
| ATLA-AMB-718 | Shared regulated audit should supply attributable, time-ordered, protected evidence and export integrity. Cadence Atlas binds study, action, reason and version. | Platform audit and quality. Confirm mutation and required audit commit consistency across contract versions and reconcile a missing or altered event. ATLA-FEAT-768, ATLA-NFR-703. |
| ATLA-AMB-719 | Shared signing should supply unique signer identity, manifestation and exact-version linkage. Cadence Atlas owns review decisions and determines when signing applies. | Platform signing and trial quality. Verify original, superseded, altered, exported and restored versions and validate every applicable signing control. ATLA-FEAT-770, ATLA-NFR-704. |
| ATLA-AMB-720 | Shared USDM/FHIR spine should supply compatible scoped identifiers and exchange profiles. Cadence Atlas owns trial operations and filing projections. | Platform interoperability and Cadence Atlas exchange. Decide pinned editions, vocabulary, resources, endpoint scope, rejection and acknowledgement. Verify independent round trip, incompatible versions and scope denial. ATLA-WF-710, ATLA-NFR-714. |
| ATLA-AMB-721 | Shared notification delivery should accept scoped logical effects and expose a reconcilable status. Cadence Atlas resolves eligible roster and review recipients from committed state. | Platform notifications and trial operations. Replay after interruption and revoke eligibility or change assignment before delivery. Verify one logical notice and zero out-of-scope disclosure. ATLA-WF-701, ATLA-FEAT-750. |
