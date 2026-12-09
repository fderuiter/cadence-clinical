# Legacy debt and modernization

| Quarantined behavior or evidence limitation | Consequence | Independent alternative |
| --- | --- | --- |
| [QUARANTINED] Mutable working journal entries coexist with custody evidence. | A history view can omit the original account of an event. | Preserve amendments independently of editable notes and reconstruct the original with ATLA-WF-705 and ATLA-NFR-703. |
| [QUARANTINED] Configurable disclosure details may appear in a broadly read journal. | A blinded reviewer could receive an allocation value indirectly. | Minimize the oversight event and check a separate grant for sensitive detail. Exercise ATLA-FEAT-760 and ATLA-FEAT-761. |
| [QUARANTINED] Some schedule and recruitment tests lack observable assertions. | The presence of tests can overstate verification. | Test allowed and denied transitions and concurrent edits against ATLA-WF-702 and ATLA-WF-703. |
| [QUARANTINED] Scans can continue after individual failures and repeated background work has been reported historically. | A partial batch may be mistaken for complete and repeated attempts may duplicate effects. | Reconcile logical effects with explicit accepted, completed, failed and unresolved states. Test a lost acknowledgement and interrupted runner under ATLA-WF-704. |
| [QUARANTINED] Historical append behavior with no current version is uncertain. | An operator could retrieve unintended content if current selection is ambiguous. | Model received content, assembled version and current pointer independently. Test zero, one and multiple retained versions using ATLA-FEAT-737 and ATLA-FEAT-741. |
| [QUARANTINED] Restore can accept the already-current revision. | Retries can create misleading revision history. | Resolve same-version restoration policy under ATLA-ADR-703 and verify explicit intent and replay. |
| [QUARANTINED] Search tests sampled settled state after convergence. | The interval after revocation can escape measurement. | Test every protected projection immediately and after convergence under ATLA-WF-706. |

| MoSCoW | Gap and evidence needed |
| --- | --- |
| Must | Isolation and blinding through derived artifacts and access changes. Complete version, signature, retention and release reconstruction. See ATLA-NFR-701, ATLA-NFR-703 and ATLA-NFR-704. |
| Must | Agree trial-file applicability, retention and holds before regulated use. Show coherent inspection delivery, custody and recovery. See ATLA-AMB-712 through ATLA-AMB-714. |
| Should | Demonstrate replay, stable reports and schedule semantics, supported format compatibility and objective operational budgets. See ATLA-AMB-702, ATLA-AMB-704, ATLA-AMB-706 and ATLA-AMB-715. |
| Could | Exercise advanced renditions and additional exchange profiles after the scope and workload are approved. See ATLA-AMB-715 and ATLA-AMB-716. |
| Won’t in current scope | Generate treatment assignments, submit safety cases or maintain primary clinical data capture. |

| Decision candidate | Owner and context | Options and consequences | Verification and status |
| --- | --- | --- | --- |
| ATLA-ADR-701 | Security and operations. Site scope and role overlap. | Use site as an explicit policy boundary, or resolve site via operation-specific grants with separate study-wide oversight. Explicit membership clarifies local checks. Operation-specific grants require greater coverage of each surface. | Exercise one local writer with study-wide reads and denied cross-site writes. Open. |
| ATLA-ADR-702 | Reporting and scheduling. Reproducibility of status and commitments. | Distinguish milestone and current-state totals. Choose whether changed anchors generate projections or await explicit reissuance of committed visits. Reissuance stabilizes already distributed schedules and requires reconciliation. | Compare corrected enrollment at two cutoffs and reschedule after an anchor change. Open. |
| ATLA-ADR-703 | Custody and quality. Version policy and evidence. | Reject restoration of current bytes or require explicit republication intent. Choose separate working notes and evidence views or a combined projection with independent policy enforcement. | Replay after timeout and reconstruct protected and editable histories. Open. |
| ATLA-ADR-704 | Operations. Logical effect identity. | Require caller-supplied identity or derive stable identity per source. Choose bounded automatic replay with effect detection or operator reconciliation for ambiguous results. | Interrupt before and after commit, repeat delivery and test revoked recipients. Open. |
| ATLA-ADR-705 | Search and security. Discovery consistency. | Use synchronous publication or deferred refresh with a freshness budget. Evaluate current grants at read or withhold affected results until the authorization view is current. | Measure lag and disclosure during failure and post-revocation under load. Open. |
| ATLA-ADR-706 | Trial records and quality. Review and expectation policy. | Keep version-bound reviews and decide whether replacement automatically submits a new review. Choose versioned expectation policies or signed periodic reconciliations. Apply regulated signing where required. | Test replacement, cutoff equality and readable version-bound evidence. Open. |
| ATLA-ADR-707 | Exchange and records. Inspection and disposition. | Offer revocable read-only access or controlled portable copies with recipient custody. Reject mixed-authority bundles or create an independently approved authorized subset. Choose shared or local hold evaluation with equivalent enforcement. | Revoke one manifest member, trace receipt, and race hold with purge. Open. |
