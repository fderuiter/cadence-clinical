# Modernization and decision candidates

| Quarantined behavior | Independent alternative | Verification |
| --- | --- | --- |
| [QUARANTINED] Destructive removal can leave unattached change evidence. | Govern withdrawal, evidence retention and disposition as one lifecycle. | Reconstruct an authorized withdrawn record. CORE-FEAT-706. |
| [QUARANTINED] Equivalent input can alter the visible time of an existing revision without an attributable amendment. | Preserve original times. Treat replay and correction as distinct authorized interactions. | Replay and compare exact prior evidence. CORE-FEAT-704. |
| [QUARANTINED] Independent write and audit effects can diverge on interruption. | Gate acknowledgment on a recoverable outcome that includes evidence. | Interrupt each commitment boundary. CORE-FEAT-742. |
| [QUARANTINED] Submitted content can enter request diagnostics. | Emit approved classification and correlation values. | Check exported logs for injected synthetic values. CORE-NFR-709. |
| [QUARANTINED] Declared exchange coverage can drift from effective behavior. | Derive effective capability from the supported profile. | Compare enabled and disabled interactions. CORE-FEAT-711. |
| [QUARANTINED] Process start or store responsiveness can be mistaken for readiness. | Qualify each operation family against its dependencies. | Delay initialization while testing admission. CORE-FEAT-749. |
| [QUARANTINED] Movable release selection prevents reconstruction. | Pin approved release and configuration identity. | Reproduce a qualified installation. CORE-FEAT-756. |
| [QUARANTINED] A broad persistence boundary and provisioning authority can exceed runtime need. | Separate service reachability and privileges. | Exercise denied direct access. CORE-AMB-721. |
| [QUARANTINED] Destructive reset can be confused with routine restart. | Require independent disposition for state reset. | Rebuild disposable state and reconcile durable records. CORE-FEAT-752. |
| [QUARANTINED] Delivery can precede clinical commitment. | Qualify eligibility only after commit. | Force rollback and expect zero success events. CORE-FEAT-746. |
| [QUARANTINED] An interrupted bundle can appear successful without a retained write. | Tie each acknowledgment to its durable outcome. | Interrupt and reconcile each entry. CORE-WF-703. |
| [QUARANTINED] Legacy publication responses or presentation-derived dates can masquerade as authoritative release evidence. | Use structured publication status and independent release identity. | Test unknown response shape and valid freshness date with missing release pin. CORE-FEAT-773. |
| [QUARANTINED] A narrow connectivity hint can be read as a confirmed failure cause. | Preserve the verified classification and offer separate diagnostic guidance. | Compare bounded timeout and incompatible release responses. CORE-WF-709. |
| [QUARANTINED] Preview can change vocabulary authority and success-like feedback can mask a denial. | Require explicit authorized confirmation and a distinct safe denial outcome. | Repeat preview and exercise revoked package retrieval. CORE-FEAT-778 and CORE-FEAT-780. |
| [QUARANTINED] Surface-specific diagnostic severity and presentation can conceal conformance differences or reveal protected inputs. | Compare permitted issue tuples and record persisted outcomes independently. | Run paired assessments with altered issue order and denied detail. CORE-WF-708. |
| [QUARANTINED] Tenant routing can be mistaken for effective authority. | Evaluate access at each operation and disclosure boundary. | Use a valid route with a revoked retrieval grant. CORE-FEAT-728. |
| [QUARANTINED] Inferring a release from content can change governed validation outcomes. | Require a pinned assessment context and preserve its evidence. | Offer the same candidate under incompatible package and release combinations. CORE-FEAT-759. |

| MoSCoW | Gap |
| --- | --- |
| Must | Qualify tenant boundaries, controlled conformance, evidence recovery and applicable regulated signatures. CORE-AMB-702, CORE-AMB-705, CORE-AMB-706 and CORE-AMB-712. |
| Should | Qualify export consistency, effective capability, deployment reproducibility and privacy-safe operations. CORE-AMB-710, CORE-AMB-711 and CORE-AMB-716. |
| Could | Qualify additional notification profiles after delivery guarantees are approved. CORE-AMB-715. |
| Won't in this release scope | Assert general-purpose clinical bulk import or lossless USDM-to-FHIR transformation without a qualified contract. CORE-AMB-716 and CORE-AMB-720. |
| Must | Qualify historical reference identity, protected counts, vocabulary rights and clinical diagnostics before enabling controlled use. CORE-AMB-722, CORE-AMB-725 and CORE-AMB-726. |
| Should | Verify preparation replay, operational limits, alternate provider equivalence and accessible restriction and status feedback. CORE-AMB-725, CORE-AMB-728 and CORE-NFR-712. |
| Could | Qualify standards-based exchange of registry metadata against a separately selected profile. CORE-AMB-727 and CORE-NFR-711. |
| Won't in this release scope | Enable vocabulary redistribution, unqualified providers, participant data capture through reference services or clinical exchange beyond the approved R4 scope. CORE-AMB-724 through CORE-AMB-727. |

| Candidate | Owner and options | Trade-off and verification | Status |
| --- | --- | --- | --- |
| CORE-ADR-701 Retention and correction | Quality and study owners. Retained withdrawal or policy-driven archive. Immutable amendment with explicit replay. | Compare authorized reconstruction, access cost and evidence continuity. CORE-AMB-701 and CORE-AMB-703. | Open |
| CORE-ADR-702 Commit and delivery evidence | Record and delivery owners. Resolved. Atomic audit and regulated record commitment precedes acknowledgement. | Interrupt commitment and verify exactly one outcome on replay. |
| CORE-ADR-703 Export and paging consistency | Exchange owner. Qualified snapshot or bounded cutoff with restart and reconciliation. | Measure omissions and duplicates during concurrent writes. CORE-AMB-709 and CORE-AMB-716. | Open |
| CORE-ADR-704 Attachment retrieval | Attachment owner. Authorization at each fetch or scoped expiring links with an approved revocation bound. | Compare retrievability during authority loss and scan state changes. CORE-AMB-718. | Open |
| CORE-ADR-705 Deployment evolution | Release and quality owners. Qualified overlap or isolated cutover. | Exercise rollback after candidate writes and measure boundary failures. CORE-AMB-711. | Open |
| CORE-ADR-706 Clinical assessment policy | Conformance owner selects a fixed context or several independently qualified pins and defines unavailable-dependency treatment. | Compare blocking outcomes and repeatability across enabled contexts. CORE-AMB-722. | Open |
| CORE-ADR-707 Reference resolution | Terminology and registry stewards choose current-only or version-addressable reads and determine where explicitly attributed fallback is eligible. | Compare exact pins, outage outcomes, historical joins and replacement fidelity under both policies. CORE-AMB-725 and CORE-AMB-729. | Open |
| CORE-ADR-708 Deferred terminology authority | Platform authorization and licensing owners choose recipient entitlement or a permitted package-scoped delegation under applicable terms. | Test grant expiry, revocation, wrong package and distinct redistribution rights. CORE-AMB-726. | Open |
| CORE-ADR-709 Submission and notice recovery | Operations and notification owners choose logical deduplication within a declared window or separately reconciled attempts. | Exercise concurrent submissions and acknowledgment loss after preparation. CORE-AMB-728. | Open |
