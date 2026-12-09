# Legacy debt and modernization

| Quarantined observation | Impact | Independent alternative |
| --- | --- | --- |
| [QUARANTINED] Route metadata suggests offline operation while synchronization support is unestablished. | A route can imply an unsupported commit capability. | Present verified operation availability and authoritative receipts. |
| [QUARANTINED] A refresh failure can leave an earlier session visible. | Display may outlast verified privilege. | Represent uncertain authority and apply a verified restriction policy. |
| [QUARANTINED] File and text entry have unequal parse-failure handling. | Invalid imports can interrupt correction. | Validate every candidate before replacing applied content and expose actionable diagnostics. |
| [QUARANTINED] Multi-step saves can leave an incomplete association after failure. | Readers may be unable to establish the committed revision. | Expose complete revisions as a unit and reconcile staging by operation identity. |
| [QUARANTINED] Shared-device recovery isolation is unproven. | Later actors could see previous work. | Scope recovery to verified actor, owning context and pending revision. |
| [QUARANTINED] Latest attribution leaves earlier changes unreconstructable. | Investigation cannot recover prior state. | Protect an ordered, attributable history and immutable releases. |

| MoSCoW | Gap and completion evidence |
| --- | --- |
| Must | Prove zero wrong-patient targets, denied disclosure and partial committed revisions. Verify WORK-WF-701, WORK-WF-706 and WORK-NFR-701. |
| Must | Qualify contribution admission, complete accessibility, regulated history and any required signatures. Verify WORK-NFR-703, WORK-NFR-709, WORK-NFR-710 and WORK-NFR-715. |
| Should | Verify historical interpretation, locale-specific rendering, temporal meaning and profile fidelity. Exercise WORK-WF-708 and WORK-NFR-712 through WORK-NFR-713. |
| Could | Evaluate editable grid interactions after stable repeat identity and keyboard semantics are agreed. See WORK-AMB-710. |
| Outside supported scope | Production encounter capture, offline write reconciliation, sponsor isolation administration and submission processing require independently released authority and workflow contracts. |

| Candidate | Owner and status | Options and consequences | Verification |
| --- | --- | --- | --- |
| WORK-ADR-701 Context activation | Workspace owner · open | Resolve prerequisites before activation or immediately show pending destination with old data excluded. Waiting retains the previous screen longer. Pending can end unavailable. | Race delayed context responses and repeated navigation. |
| WORK-ADR-702 Interrupted authority | Identity owner · open | Remove protected display on uncertainty or authorize a limited view with bounded freshness. The latter requires scope and storage controls. | Revoke role while refresh fails across tabs. |
| WORK-ADR-703 Production admission | Application security owner · open | Validate resource origins alone or require immutable admitted versions and integrity evidence. The latter adds release validation. | Deny an altered contribution in a production equivalent. |
| WORK-ADR-704 Release dependencies | Release and storage owners · open | Freeze dependencies with definition or retain versioned registry references. Registry resolution adds continuity obligations. | Retrieve and render a historical release after terminology and draft changes. |
| WORK-ADR-705 Rule profile | Rules and clinical assurance owners · open | Select typed declarations or a profiled extension set. Extensions expand expressivity and assurance cost. | Compare cycle, null, cross-row, rounding and units cases. |
| WORK-ADR-706 Recovery storage | Platform security owner · open | Use scoped device recovery or authorized service drafts. Device recovery has shared-device risk and service recovery depends on connectivity. | Switch accounts, expire sessions and race saves. |
| WORK-ADR-707 Exchange profile | Interoperability owner · open | Use a lossless subset or named mutually supported extensions. Extensions require compatible receiver support. | Re-import a compound form and check preserved meaning. |

| Finding | Impact | Independent alternative |
| --- | --- | --- |
| [QUARANTINED] Correcting a result can remove the prior value held separately from its version metadata. WORK-AMB-718. | Historical evidence may be incomplete even when predecessor metadata survives. | Retain an integrity-protected payload linked to the exact version for the approved retention period. Verify access during retention and recovery after restoration. |
| [QUARANTINED] Credential changes can accept historical credential representations. WORK-AMB-721. | Long-lived compatibility paths prolong exposure to obsolete verification practices. | Use controlled re-enrollment or reset and verify retirement of the superseded representations. Verify privileged MFA under WORK-NFR-702. |

| Priority | Gap | Owner and verification |
| --- | --- | --- |
| Must | Apply consistent access policy to derivative clinical results and deferred errors. | Security verifies zero unauthorized disclosure under WORK-NFR-701. |
| Must | Reconstruct clinical corrections and associated values throughout applicable retention. | Quality reconstructs a corrected record after restoration under WORK-NFR-709. |
| Should | Recover acknowledged clinical writes and correlate each critical deferred handoff. | Operations verifies restoration and privacy-safe correlation under WORK-NFR-706 and WORK-NFR-711. |
| Could | Admit a versioned clinical exchange profile for an approved use. | Integration validates round trips and negative cases under WORK-NFR-717. |

| ADR candidate and owner | Options | Trade-off and verification | Status |
| --- | --- | --- | --- |
| WORK-ADR-706 · Record integrity | Keep immutable payloads with recorded versions or use an archive with durable version references. | Compare retrieval and recovery costs. Recover a predecessor after correction and failover. | Proposed |
| WORK-ADR-707 · Platform policy | Centralize target checks or distribute enforcement under shared boundary conformance. | Compare consistency and adapter autonomy. Verify allowed and denied direct reads, lists, counts and deferred results under WORK-AMB-716. | Proposed |
| WORK-ADR-708 · Integration | Retry with recipient deduplication or reconcile before authorized retry for selected event types. | Compare duplication risk, recovery delay and burden. Interrupt delivery after recipient action but before acknowledgement under WORK-AMB-719. | Proposed |
