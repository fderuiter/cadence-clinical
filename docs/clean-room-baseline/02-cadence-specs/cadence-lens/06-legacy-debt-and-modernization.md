# Legacy debt and modernization

| Quarantined observation | Impact and independent alternative |
| --- | --- |
| [QUARANTINED] Imaging recovery can leave material in different custody locations and a failed transformation may leave unresolved cleanup. | Use a single scoped reconciliation reference and isolate unresolved objects. Test faults in primary and compensating actions. |
| [QUARANTINED] Some access changes can lack an authenticated actor reference. | Attribute human and service decisions separately and verify reconstruction of each. |
| [QUARANTINED] Native retrieval paths can interpret empty accessions differently or produce different no-match results. | Validate selectors and issuer scope before lookup. Declare profile-specific empty and conflict outcomes. |
| [QUARANTINED] Broad default peer admission, recoverable administrative credentials and exceptional transport trust make configuration itself a disclosure path. | Admit peers and operations explicitly. Protect credential handling and reject untrusted destinations. |
| [QUARANTINED] Capacity recycling can remove older inventory. | Resolve lifecycle disposition separately from admission. Reject incoming work before violating a hold. |
| [QUARANTINED] Deferred acceptance or local store feedback may be mistaken for remote completion. | Maintain independent acceptance, presentation, commitment and delivery outcomes. Reconcile a lost acknowledgement. |
| [QUARANTINED] A fetch error can lack a series-specific failure state and worklist state can persist in navigation history. | Show per-series failure and retain only approved presentation state. Test revocation and history disclosure. |
| [QUARANTINED] Intake retry coverage may be limited to a single submission and remote processing may outlive a replay timeout. | Reconcile stable scoped identity across attempts and report unknown completion distinctly. |
| [QUARANTINED] Replacement laboratory work may display earlier values as though freshly captured. | Expose prior content as historical context and require a fresh attributable capture decision. |
| [QUARANTINED] Storage of a laboratory artifact can succeed without publication, and illustrative presentation settings may be inactive. | Expose storage and issue states independently. Advertise only active report capabilities. |
| [QUARANTINED] A generic manual review walkthrough can omit configured staged or automatic paths. Broad exchange grants can exceed facility boundaries. | Show effective review policy and bind every interaction to explicit scope and current version. |
| [QUARANTINED] Display unit labels may be insufficient for coded exchange. | Validate the active terminology and report loss where a clinical quantity cannot be represented. |
| [QUARANTINED] Telemetry reuse based on size and modification time can miss changed content. | Verify reuse against content integrity and scoped input version. |
| [QUARANTINED] Differing telemetry headers can trigger inferred values, and local row distinctness and inconsistent interval endpoints can obscure genuine observations. | Pin compatibility and selection rules, disclose conversions, verify distinct observation identity independently from row equality. |

| Priority | Gap and acceptance |
| --- | --- |
| Must | Demonstrate current authorization, signed custody reconstruction and hold compliance through archival, release and restoration. LENS-AMB-713 through LENS-AMB-715. |
| Must | Pin interoperability profiles and achieve independent round-trip verification before advertising support. LENS-AMB-703, LENS-AMB-707 and LENS-AMB-716. |
| Should | Verify delivery bridge, restart, page consistency and uncertain completion. LENS-AMB-708, LENS-AMB-710 and LENS-AMB-711. |
| Could | Add further approved profiles and delivery status detail once end-to-end evidence exists. |
| Outside current scope | Diagnostic interpretation, treatment routing, device calculation internals and analytic inference from telemetry. |

| Candidate | Owner | Options and trade-off | Validation and disposition |
| --- | --- | --- | --- |
| LENS-ADR-701 | Imaging data steward | Reject, append or controlled replacement for occupied destinations. Append retains inventory but can conflict at object identity. Replacement requires retention and protected versions. | Race two conflicting receipts against held inventory. Open under LENS-AMB-702. |
| LENS-ADR-702 | Access and transfer owners | Reject a changed selection or deliver a permitted subset with a safe manifest. Subsets reduce reruns and complicate reconciliation. | Revoke a grant after selection and check all returned bytes, attributes and counts. Open under LENS-AMB-713. |
| LENS-ADR-703 | Integration and interoperability owners | Reconcile using durable scoped keys or verify destination state before creating a new attempt. Key retention and lookup reliability affect recovery. | Lose responses after receiver commit and compare receiver effects and reports. Open under LENS-AMB-711. |
| LENS-ADR-704 | Laboratory quality owner | Pin in-progress work to its submission policy or migrate explicitly and requalify prior decisions. Explicit migration adds review overhead and allows policy transitions. | Change a unit policy between stages. Open under LENS-AMB-705. |
| LENS-ADR-705 | Telemetry steward | Select half-open intervals or preserve separately named mode behavior. A single convention improves concatenation while named modes may preserve partner compatibility. | Use adjacent and overlapping windows with tied timestamps and late records. Open under LENS-AMB-709. |
