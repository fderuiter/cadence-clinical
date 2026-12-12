---
name: cadence-parity-audit
description: Compare a frozen Cadence Clinical candidate against canonical clean-room requirements, preserve evidence, and route verified gaps.
license: MIT
---

# Cadence parity audit

Work from the checksum-verified baseline and the declared candidate revision.
Record the intended use, supported profiles, applicable obligations, exclusions
and evidence owners. Use the master comparison rubric and NFR matrix for each
scope. Stage C-1 assesses Platform, Core and Workspace. Stage C-2 covers
Blueprint, Folio, Atlas, Beacon and Assure. Stage C-3 covers Allocate, Vigil and Lens (backend-only; UI frozen).
Keep future-wave rows `Unassessed` on both axes.

## Axis A — Benchmark parity

| Status            | Evidence needed                                                                                                                     |
| ----------------- | ----------------------------------------------------------------------------------------------------------------------------------- |
| Implemented       | Every applicable mandatory assertion passes with implementation and executable evidence.                                            |
| Exceeds-Benchmark | Every mandatory assertion passes and automated comparative evidence proves a stronger outcome without weakening another obligation. |
| Partial           | Conforming implementation or core behavior is evidenced and mandatory assertions remain unimplemented, unverified or blocked.       |
| Missing           | Review establishes the absence of a conforming implementation.                                                                      |
| Divergent         | Evidence demonstrates a contradiction of an applicable mandatory contract. Cite an existing ADR and describe the contradiction.     |
| Cadence-Unique    | A separate production capability has no applicable benchmark counterpart. Record and protect it in the protection ledger.           |
| Unassessed        | Assessment is pending, including when existence has yet to be established.                                                          |

Use atomic positive, negative and boundary assertions, plus race, fault and replay
cases when applicable. Count Pass, Fail, Unverified and Blocked in the denominator.
Count Pass in the numerator. Exclude an obligation only with a recorded, approved
applicability rationale. A `critical_failure: true` caps parity status at
`Partial` or `Divergent`. Use Divergent for a demonstrated contradiction.
A blocked or unverified critical assertion also bars Implemented and Exceeds-Benchmark.

## Axis B — Engineering disposition

Use `Unassessed`, `Verified-Complete`, `Triaged-OutOfScope`,
`Triaged-Defer-PostV1`, `Triaged-IntentionalDiverge`, `Triaged-Accept`,
`Planned-ADR`, `In-Progress`, `Verified-CI` or `Closed-RTM`.
Classification describes evidence. Engineering disposition records the independent
delivery or closure decision. Link decisions to exact IDs in the ADR registry.

Apply the [out-of-scope register procedure](../triage/references/OUT-OF-SCOPE.md)
first. Allocate, Vigil and Lens UI has `ui_allowed: false` and is
`Triaged-Defer-PostV1` when triaged. The freeze applies to every UI row, including
unassessed rows. Tier 3 backend, security, regulated math and GxP APIs remain
eligible for P0 and P1.

| Priority | Scope                                                                                                                    |
| -------- | ------------------------------------------------------------------------------------------------------------------------ |
| P0       | Part 11, Annex 11, ALCOA+, ASVS L3 blinding and public-edge isolation, flagship journey gates and regulated math oracles |
| P1       | v1.0 executive scorecard differentiators and Tier 1 or Tier 2 pilot parity                                               |
| P2       | Advanced interoperability and standards parity, and Tier 3 backend enhancements                                          |
| P3       | Optional profiles and deferred Tier 3 UI                                                                                 |

Sort each priority band by descending composite score
`S = 4 × csa_risk_weight + 3 × tier_weight + 2 × scorecard_weight + dep_weight`.
Use High 3, Medium 2 and Low 1 for CSA risk. Use Foundation or Tier 1 weight 3,
Tier 2 weight 2, Tier 3 backend weight 1 and Tier 3 UI weight 0. Use Direct 2,
Supporting 1 and None 0 for scorecard contribution. Use 2 for dependencies in
two or more products, 1 for one product and 0 for a leaf. Record the rationale.
Prefer a demonstrated critical failure at equal scores, then sort by canonical ID.

## Evidence and Stage D

Supply repository-relative `code_evidence` and `test_evidence` paths. Record the
test case, observed outcome, revision and unverified assertions in the assessment
so another reviewer can reproduce it. Maintain `protection-ledger.json` for
Cadence-Unique and Exceeds-Benchmark outcomes, with the preserved invariant and
its automated regression guard. Cite a valid existing ADR for each divergence
and ambiguity disposition that claims an existing decision. Link an ADR only
when its decision addresses the outstanding question.

In feature PRs, edit only the relevant JSON ledger files
(`docs/parity/ledger/<product>.json` for your product's domain shard, plus
`docs/parity/protection-ledger.json` and `docs/parity/amb-disposition-register.json`
when applicable) and validate rendering with `node scripts/generate-parity-views.mjs --dry-run`.
Derived markdown views (`docs/parity/README.md`, `docs/parity/protection-ledger.md`,
and `docs/parity/01..03-*-parity-rtm.md`) are regenerated automatically post-merge
when `.github/workflows/repo-sync.yml` opens or updates the rolling sync PR
targeting `main`. To regenerate or verify
on-disk markdown views manually, run `node scripts/generate-parity-views.mjs` or
`node scripts/generate-parity-views.mjs --check`.

Route accepted Stage D work through `triage` → `cadence-adr` →
`domain-modeling` → `codebase-design` → `tdd` → `implement` →
`cadence-gxp-sync` → `code-review`. Promote requirement tags and production RTM
entries once Stage D implementation and verification are complete.
