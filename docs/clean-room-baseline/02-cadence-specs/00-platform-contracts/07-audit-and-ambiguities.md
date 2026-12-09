# Coverage and ambiguities

| Covered behavior | Confidence | Canonical contract |
| --- | --- | --- |
| Federated access and scope intersection | High for scope enforcement | PLAT-FEAT-701 |
| Scoped retrieval and authorized counts | High for interactive access | PLAT-FEAT-702 |
| Attributable record evidence | High for history, medium for cross-format linkage | PLAT-FEAT-703 |
| Masking and restricted disclosure | Medium for routine interactions | PLAT-FEAT-704 |
| Named versions and conformance checks | High for pinned profile validation | PLAT-FEAT-705 |
| Retry and version-specific resend | Medium for deferred behavior | PLAT-FEAT-706 |
| Safe correlation and export | Low for adoption across signals | PLAT-FEAT-707 |
| Focus and localization | Medium for partial coverage | PLAT-FEAT-708 |

| Ambiguity | Related contract | Owner | Impact and open disposition |
| --- | --- | --- | --- |
| PLAT-AMB-701 | PLAT-FEAT-701 | Identity owner | Resolved. PLAT-FEAT-701 fixes token and session ceilings and one-second revocation. Admit exact federation and launch profiles only after scope, expiry and revocation qualification. |
| PLAT-AMB-702 | PLAT-FEAT-702 | Scope owner | Approve explicit sponsor and study relationships and when a delegated workload may continue after actor withdrawal. A queued snapshot grant conflicts with current-scope enforcement. Hold bindings that require continuation pending decision. |
| PLAT-AMB-703 | PLAT-FEAT-703 | Assurance owner | Resolved. PLAT-FEAT-703 requires atomic record and hash-chained evidence commitment, version-bound single-use signing, soft retirement and legal hold precedence. Qualified owners record applicable predicate rules and retention schedules. |
| PLAT-AMB-704 | PLAT-FEAT-704 | Study policy owner | Resolved. PLAT-FEAT-704 requires service identity read denial, dedicated attested emergency access, pre-disclosure restricted evidence and automated scoped notification. The study policy pins recipient and approval duties before use. |
| PLAT-AMB-705 | PLAT-FEAT-705 | Interoperability owner | Pin supported USDM releases, FHIR R4 guides and terminology. Decide mapping ownership, loss policy and rejection granularity. Hold exchange profile activation pending conformance evidence. |
| PLAT-AMB-706 | PLAT-FEAT-706 | Event platform owner | Resolved. PLAT-FEAT-706 fixes attempt deadlines, bounded replay and deduplication. Each subscription pins its ordering key, schema and authorized gap role before admission. |
| PLAT-AMB-707 | PLAT-FEAT-707 | Telemetry owner | Approve export attributes, cross-boundary correlation and retention per destination. Enable each exporter after synthetic marker tests cover exceptions and deferred work. |
| PLAT-AMB-708 | PLAT-FEAT-708 | Shared UI owner | Approve supported locales, directions, browsers and assistive technology matrix. Record actual coverage and unresolved defects before adoption approval. |

Canonical IDs remain attached to their current semantics. Wording corrections preserve the ID. Material semantic changes require a new ID with explicit supersession and review of affected bindings. An ambiguity resolution records owner decision and verification separately from the human release decision.
