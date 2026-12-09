# Independent implementation comparison rubric

Apply this rubric to a declared deployment, intended use, jurisdiction, supported profiles and frozen candidate. Compare observable outcomes to the canonical contracts. Reviewers use synthetic participants, independent fixtures and controlled test counterparts. Agree scope, criticality, applicability, workload and exclusions before execution. A suite comparison includes the applicable module cases, cross-boundary cases and each applicable matrix control.

| Observable criterion | Minimum evidence and canonical oracle | Critical when applicable |
| --- | --- | --- |
| Study definition and amendment | Release and register exact version, resolve pinned terms and dependencies, reject stale edits or incompatible input and retrieve predecessor unchanged. BLUE-WF-701, BLUE-WF-704, CORE-WF-701, CORE-WF-710 | Loss or reinterpretation of accepted design evidence |
| Setup, participant entry and withdrawal | Compare recruitment and membership outcomes, consent version, enrollment and assignment status. Race invitation reuse and withdrawal with queued work. ATLA-WF-702, BEAC-WF-702, BEAC-WF-703, BEAC-WF-707, FOLI-WF-701 | Unauthorized membership, capture or disclosure |
| Allocation and concealment | Race competing admissions and retries, inspect committed decisions and exercise masked and emergency views with granted and denied actors. ALLO-WF-702 through ALLO-WF-704, PLAT-FEAT-704 | Duplicate or invalid assignment, prohibited disclosure or missing required disclosure evidence |
| Care and clinical capture | Change context with a delayed response, correct a record, reconcile a disconnected write, compare exact version review and attestation. WORK-WF-701, WORK-WF-710, FOLI-WF-702 through FOLI-WF-704, BEAC-WF-705 | Cross-scope write or read, loss of an acknowledged record or broken in-scope signature linkage |
| Imaging, laboratory and telemetry | Compare staged and committed items, review and issue a corrected result, reconcile partial transfer and report dataset completeness. LENS-WF-701, LENS-WF-703 through LENS-WF-706 | Unauthorized delivery, clinically meaningful misassociation or materially false completeness |
| Monitoring and quality | Reproduce a cutoff and corrected evaluation. Retain failed evidence and verify release disposition binds the accepted revision. ASSU-WF-701, ASSU-WF-702, ASSU-WF-708 through ASSU-WF-710 | False approval or lost evidence affecting an in-scope regulated decision |
| Safety artifact and exchange | Validate a pinned case, invalid data and follow-up evidence. Keep local artifact result distinct from receiver outcome when an admitted receiver is exercised. VIGI-WF-701 through VIGI-WF-703, VIGI-NFR-714 | Clinically significant case corruption or a false submission acknowledgement |
| Trial file and retention | Verify completeness by cutoff, exact manifest, restricted copies, active holds, historical custody and recovery. ATLA-WF-707 through ATLA-WF-709, PLAT-NFR-702, PLAT-NFR-703 | Disposition under applicable hold, lost regulated history or unauthorized export |
| Shared controls | Exercise each applicable control and threshold in the NFR matrix, including scope across deferred work, scoped replay, recovery, telemetry privacy, accessibility and profile fidelity. PLAT-NFR-701 through PLAT-NFR-708, PLAT-FEAT-706 through PLAT-FEAT-708 | Any prohibited exposure, lost acknowledged clinical data or other critical outcome listed above |

## Execution and evidence

Expand criteria into named atomic assertions using canonical IDs. Record preconditions, exact expected and observed outcomes, dataset and profile, effective role and scope, case execution time, evidence location, evaluator and reproducibility steps. Include positive, negative and boundary cases, and race, fault and replay cases when behavior depends on concurrency or uncertain delivery. Logs, receipts, authorized history, manifests, accessibility results and measurements can substantiate outcomes. A screenshot may establish a visible state. Durable commit, delivery or retained integrity requires evidence from the respective boundary. Compare in-scope clinically meaningful values, units and associations under the approved profile. Record proposed alternatives as unresolved until the canonical owner selects the oracle.

| Result | Evidence rule | Points |
| --- | --- | --- |
| Pass | Reproducible evidence satisfies the entire atomic assertion. | 1 |
| Fail | Evidence contradicts the assertion. | 0 |
| Unverified | Evidence absent, incomplete, stale or unreproducible. | 0 |
| Blocked | In-scope test lacks a prerequisite, confirmed binding or owner decision. | 0 |
| Not applicable | Reviewer accepts a predeclared, reasoned exclusion tied to intended use, jurisdiction or profile. | Excluded |

Let $N$ be the total of Pass, Fail, Unverified and Blocked assertions, and let $P$ be the number of Pass assertions. Report parity coverage as $100P/N$ percent for $N>0$. An empty scope yields no score. Give counts and percentage per module and across shared boundaries, plus the list and rationale of exclusions. Compute the suite percentage from assertion counts using stable assertion identities so reused evidence does not inflate the score. Any claimed deployment profile has its own denominator and result.

## Comparison disposition

- **Critical failure** when evidence shows an applicable critical failure condition. A percentage cannot override this result.
- **Incomplete** when any applicable assertion is unverified or blocked and no critical failure has been observed. Missing critical evidence blocks a parity conclusion.
- **Differences identified** when comparison is complete and at least one noncritical assertion failed.
- **Parity demonstrated for declared scope** when every applicable assertion passed and at least one assertion was applicable.

Record every gap with the linked canonical requirement or ambiguity ID, the affected scope, consequence, accountable owner and evidence needed to close it. For unsupported behavior outside the declared comparison, require explicit applicability disposition and report the exclusion. Retain failed runs when rerunning after a change. The comparison outcome is independent of human release approval for the specification snapshot.

## Requirement-level classification

For each in-scope canonical Feature or NFR ID, expand the frozen revision into mandatory assertions and separately record any applicability exclusions with rationale and reviewer approval. Record implementation paths and specific automated test names, reproducible execution evidence, frozen candidate revision, observed outcome and owner. Missing or stale execution evidence leaves the affected assertion Unverified. A prerequisite failure leaves it Blocked. An agreed exclusion cannot be used to reclassify a failed in-scope assertion.

| Classification | Decision rule |
| --- | --- |
| Implemented | All applicable mandatory assertions pass with executable implementation and automated proof. |
| Partial | Conforming core behavior is evidenced, and at least one mandatory assertion lacks implementation or verification, including blocked evidence, without proof of a contradictory outcome. |
| Missing | Review finds no conforming implementation. A claimed implementation whose existence is evidenced but whose conformance is unverified is provisional Partial. Where existence cannot yet be established, leave the classification pending and report its evidence state as Unverified. |
| Divergent | Observed behavior contradicts at least one applicable mandatory contract, including a demonstrated critical failure. Record the affected contract and route for ADR disposition or remediation. |
| Cadence-Unique | A production capability has no applicable benchmark counterpart. Give it a separate ledger reference and protect it through regression assertions. |
| Exceeds-Benchmark | All applicable mandatory assertions pass and automated comparative evidence demonstrates a strictly stronger security, GxP or functional outcome without weakening another mandatory obligation. |

Apply Divergent first when contrary behavior is proven, then Missing when absence is established, then Partial for mixed or incomplete evidence, then Exceeds-Benchmark when superiority is proven, then Implemented when full conformance alone is proven. A critical assertion that is Failed, Blocked or Unverified prevents both Implemented and Exceeds-Benchmark. A critical failure also retains the suite override above. Use Cadence-Unique only for a separate capability without a canonical match. If its underlying behavior extends a canonical requirement, classify that requirement independently.

Preserve the assertion-level denominator and critical-failure override above. At requirement level, include every canonical ID with at least one applicable obligation, including pending Unverified, Partial, Missing and Divergent items. Count only Implemented and Exceeds-Benchmark in the coverage numerator. Exclude wholly non-applicable IDs after review and report them separately. Report Cadence-Unique separately outside the benchmark denominator. Report all classification totals and any unresolved evidence states.

The Protection Ledger shall record capability, canonical or separate reference, scope, owner, evidence and automated protection assertions for each Cadence-Unique and Exceeds-Benchmark outcome. Stage D shall preserve the proven capability and block downgrades. Before Stage D work, review Missing, Partial and Divergent candidates through triage and the OUT-OF-SCOPE register, including intended use and commercial tier. A divergence requires documented disposition. Apply the risk and test-depth policy in the master NFR matrix.
