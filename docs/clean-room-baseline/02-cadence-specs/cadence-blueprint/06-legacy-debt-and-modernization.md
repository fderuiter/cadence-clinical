# Legacy debt and modernization

| Quarantined behavior or risk | Impact | Independent alternative |
| --- | --- | --- |
| [QUARANTINED] Default current-version reads can resolve to a moving draft when editable, as documented in the lifecycle guide. Reliance on this convenience in a final handoff creates version drift. | Two downloads at different times can represent different designs under the same current selector. | Require explicit persistent version identity in final handoffs and record it in the receipt. |
| [QUARANTINED] Snapshot creation can select a terminology release when the draft pin is absent. This documented convenience makes implicit package choice a publication risk. | Otherwise similar publications at different times may resolve to different effective packages. | Present the prospective release set at review and bind the accepted set to the snapshot. |
| [QUARANTINED] Inferring atomic success from an itemized batch response is a compatibility risk. Atomicity is unresolved. | A retry could duplicate previously committed work or omit a rejected assignment. | Provide a durable operation receipt with committed identities and a verifiable replay policy. |

## Modernization priorities

| MoSCoW | Gap | Verification |
| --- | --- | --- |
| Must | Coherent release, retained reference versions, denial across all read projections and related audit history | Race a lock with two editors, update shared definitions, and compare authorized and denied historical reads and downloads. |
| Must | Intended-use authority, accountability and signature linkage where applicable | Exercise publisher delegation and independently verify the exported signing manifestation and version. |
| Should | Versioned exchange and catalogue compatibility | Compare the receiving profile, dates, values, units and losses for valid and invalid transfer. |
| Should | Recoverable bulk edits and imports | Run mixed-validity requests, force an ambiguous response, repeat and reconcile persisted results. |
| Could | Extend schedule preview accessibility and localization evidence | Exercise keyboard navigation, text spacing, representative translations and window display semantics. |
| Outside design scope | Subject capture, trial conduct and submission assembly | Review interface samples for design metadata scope. |

## Architectural decision candidates

| ID and status | Owner and context | Options and consequences | Verification |
| --- | --- | --- | --- |
| BLUE-ADR-701 Proposed | Study lifecycle owner. Two writers may edit one draft before release. | Reject stale edits using a revision precondition, or allow explicit reconciliation of compatible edits. Rejection reduces unintended overwrite. Reconciliation demands provable conflict detection at release. | Race incompatible and compatible edits against publication and compare saved revision and errors. |
| BLUE-ADR-702 Proposed | Standards owner. A release must expose its effective vocabulary and definition set. | Require explicit draft pins or resolve candidate pins at review and seal them after acceptance. Explicit pins add authoring decisions. Review-time resolution needs a stable candidate package set. | Compare earlier published content before and after the library and packages change. |
| BLUE-ADR-703 Proposed | Exchange owner. Retrying a mixed transfer must have a predictable result. | Commit an entire package or provide durable item-level receipts. Package atomicity simplifies retry. Item receipts permit partial progress with recovery obligations. | Interrupt after the first valid entry, replay and reconcile durable identities and counts. |
| BLUE-ADR-704 Proposed | Study governance owner. Publication may require independent authorization. | Require independent reviewer and publisher grants where warranted, or allow single accountable release authority in deployments with documented risk acceptance. Separation adds approval latency and reduces self-approval exposure. | Exercise self-approval, delegate revocation, historical reads and release attribution under the chosen policy. |

## Additional quarantined behavior

| Quarantined behavior | Impact | Independent alternative |
| --- | --- | --- |
| [QUARANTINED] Writing structured artifacts before checks finish | Failed or interrupted work can appear available for consumption. | Stage outputs and advance the current selection only when required checks and approval succeed. |
| [QUARANTINED] Reusing prepared metadata without binding it to the selected design | A template or shell can describe an outdated design. | Bind exact inputs and show stale status when those inputs change. |
| [QUARANTINED] Leaving concept and form origins empty in variable metadata | Reviewers cannot reconstruct the projection. | Report resolved lineage or a named gap per affected variable. |
| [QUARANTINED] Relying on deprecated dependencies in a demonstration | Successful examples give limited assurance of repeatable exchange. | Check supported profiles with an independent consumer and retain reproducible verification evidence. |
| [QUARANTINED] Refresh-dependent job progress with unknown freshness | A displayed state can lag execution. | If execution is adopted, expose the last successful status check and verify a defined freshness limit. |
| [QUARANTINED] Treating an authoring release label as execution lineage | Past results may become irreproducible when the definition or source changes. | If execution is adopted, retain immutable input identities for each result. |

| Priority | Additional gap | Verification |
| --- | --- | --- |
| Must | Cover every capture or tabulation reference and pin exact source and validation versions | Reconcile the selected artifacts and run a structural pass with a rule failure. |
| Should | Independently verify exchange semantics and make stale outputs visible after amendment | Round-trip coded items and trace a shared-element change across dependent artifacts. |
| Could | Adopt a versioned observational exchange profile | Verify loss handling and independently test interval and terminology semantics. |
| Outside current design scope | Participant processing, cohort generation, comparative computation, causal interpretation and submission assembly | Demonstrate the handoff contains saved metadata and delegates computation. |

| ID and status | Owner | Alternatives and decision evidence |
| --- | --- | --- |
| BLUE-ADR-705 Proposed | Research integration owner | Immutable references require retained dependencies. Immutable input copies require storage and compatibility controls. Reproduce two saved versions after a vocabulary change under BLUE-AMB-724. |
| BLUE-ADR-706 Proposed | Research execution owner | Atomic terminal status and result publication ties completion to retrieval. Independent availability needs explicit states. Verify zero, unavailable, withheld, retrieval failure and cancellation races under BLUE-AMB-726. |
| BLUE-ADR-707 Proposed | Cohort semantics owner | Fixed closed windows simplify verification. Explicit versioned interval policies broaden use and increase exchange complexity. Test offsets, missing dates, repeated events and both endpoint anchors under BLUE-AMB-725. |
