# Issue management

This is the canonical workflow for Cadence's backlog. The [project plan](PROJECT_PLAN.md)
owns delivery scope; [goals and priorities](GOALS_AND_PRIORITIES.md) owns product outcomes.
Feedback, questions, and early ideas belong in [Discussions](https://github.com/fderuiter/cadence-clinical/discussions).
Development remains maintainer-led; an issue does not invite unsolicited implementation PRs.
Report vulnerabilities privately through [SECURITY.md](../SECURITY.md).

## Where work is tracked

| Place                                                           | Holds                                                                                |
| --------------------------------------------------------------- | ------------------------------------------------------------------------------------ |
| Linear workspace `cadence-clinical`, team **CAD**               | Planned work: every Now and Next issue, review findings, and their projects.         |
| [Parity ledger](parity/README.md) (`docs/parity/ledger/*.json`) | Requirement status and evidence. The ledger, not Linear, decides when a row is done. |
| GitHub Issues (forms in `.github/ISSUE_TEMPLATE/`)              | Public bug reports and requests only. They sync one way into Linear Triage.          |
| Discussions                                                     | Feedback, questions, and raw ideas that are not committed work.                      |

Linear is a planning tool, not a validated GxP record. Qualification evidence stays in the
repository: the ledger row, its tests, the merged PR and the generated RTM and IQ/OQ/PQ outputs.
Never treat a Linear status as proof that a requirement is met.

## Vision and boundaries

Cadence is a pre-deployment modular monolith in one repository. Prove an approved protocol through
database lock using one synthetic medical-device study, with low-friction entry, authoritative
checks, discrepancy resolution, versioned study build, cross-module handoffs, and inspectable evidence.
Sequence PostgreSQL verification, one real Capture visit, Blueprint's approved build specification,
and consent, safety, and evidence journeys. Tests that exist but have not run are not qualification.

Billing and site finance, recruitment, downstream biostatistical analysis, repository extraction,
and production rollout before qualification are outside the current delivery scope. Preserve useful
constraints in the [insights archive](BACKLOG_INSIGHTS_ARCHIVE.md), rather than keeping speculative tickets open.

## Linear structure

### Projects and milestones

One Linear project per product in the [locked 2+8 product map](../AGENTS.md#locked-28-product-map),
plus **Platform and CI** for cross-product, CI and tooling work. Tier 3 (Allocate, Vigil, Lens)
shares one **Tier 3 (frozen)** project that stays in Backlog and only takes audit work.
Milestones mirror the loops of the parity queue (Loop 1 to Loop 5), and each Tier 1 and Tier 2
project also has a "Parity audit" milestone for rows that still read Unassessed.

### Workflow

`Triage → Backlog → Todo → In Progress → In Review → Done → Verified`, with `Canceled` and
`Duplicate` as closed states.

| State       | Meaning                                                                                        |
| ----------- | ---------------------------------------------------------------------------------------------- |
| Triage      | New intake, including GitHub Issues sync and review findings. Review weekly.                   |
| Backlog     | Accepted, not yet admitted. Next-horizon work lives here with a priority.                      |
| Todo        | Now-horizon work that meets the Definition of Ready.                                           |
| In Progress | A branch or draft PR exists (the GitHub integration moves it).                                 |
| In Review   | The PR is ready for review.                                                                    |
| Done        | The PR merged.                                                                                 |
| Verified    | GxP-critical only: the ledger row reads Implemented with test evidence at the merged revision. |

### Labels

Every triaged issue has exactly one label from each group. Groups are single-select in Linear.

| Group      | Labels                                                                                    |
| ---------- | ----------------------------------------------------------------------------------------- |
| Type       | Bug, Feature, Improvement, Chore, Docs, Security, Review finding                          |
| Product    | Core, Workspace, Blueprint, Folio, Atlas, Beacon, Assure, Allocate, Vigil, Lens, Platform |
| GxP impact | GxP-critical (ledger `csa_risk` High), GxP-relevant (Medium), Non-GxP (Low or none)       |

Plain labels add context without a group: `kernel`, `part-11`, `adr-needed`, `needs-info`, `stitch`.
Retired labels stay on historical issues; do not reuse their names.

### Priority and horizon

Use Linear's priority field. Urgent maps to a confirmed data loss, active security issue, outage, or a
hard qualification or release blocker with no workaround; High to a core vision milestone or a
materially broken clinical workflow; Medium to an aligned improvement or ordinary defect with a
workaround; Low to polish. Pre-deployment does not imply a production incident.

Horizon is the workflow state, not a label:

| Horizon | Linear state                      | Admission and limit                                                                                       |
| ------- | --------------------------------- | --------------------------------------------------------------------------------------------------------- |
| Now     | Todo, In Progress, In Review      | Immediate 1–2 iterations; at most 10 open issues. Every item meets the Definition of Ready.               |
| Next    | Backlog with a priority           | Upcoming 2–3 iterations; at most 15 open issues. State context, bounded scope, non-goals, open questions. |
| Later   | A project milestone or initiative | Directional, vision-aligned outcomes only. Do not file their speculative subtasks.                        |

There is no Icebox. Move uncommitted ideas to Discussions or cancel with a reason. Promotion requires
capacity in the destination horizon.

### Requirement issues

A requirement slice is titled with its ledger ID first, for example
`CORE-NFR-703: Privileged human sessions`. Its body links the ledger shard and the spec file, restates
the ledger gap in plain words, and says what proves it done. When the PR merges, update the ledger
row's `parity_status`, `pr_ref` and `last_verified_sha` in the same PR or its follow-up.

## Linking pull requests

Put the Linear key in the PR title or description: `Fixes CAD-<number>` closes the issue on merge,
`Refs CAD-<number>` links it without closing. Linear's branch names (`<user>/cad-<number>-<slug>`) link
automatically. Every PR that implements planned work carries a key; PRs from bots, dependency
updates and post-merge sync jobs do not need one.

## Definition of Ready

Now issues (Linear state Todo or later) must be independent, negotiable, valuable, estimable, small,
and testable. Their bodies include:

- [ ] Vision alignment and context, with source issue or discussion links.
- [ ] A bounded expected outcome, scope, and explicit non-goals.
- [ ] Binary, testable acceptance criteria written as checkboxes.
- [ ] Verified current code paths or symbols, with the inspected revision when useful.
- [ ] Unresolved dependencies and risks, if any, linked natively.
- [ ] A verification plan using the relevant unit, integration, browser, or manual checks.

Keep Now work to at most five working days. Size estimates are relative guides, not commitments.
Split larger outcomes into independently useful vertical slices; avoid arbitrary frontend/backend
splits. A Later parent remains a roadmap owner while a bounded child is promoted.

## Titles, provenance, and relationships

Use imperative or symptom-first titles without bracketed metadata; requirement slices start with their ledger ID. For a substantial rewrite,
preserve the untouched original body in a collapsed Original Issue Context block. Leave original
comments, repros, screenshots, stack traces, and external links intact.

Before consolidating, read the source body and comments and check current code, recent commits,
and PRs. Transfer each unique constraint to a surviving issue or a categorized archive entry,
including exact source and comment links. Link both directions before closure. Completed requires
proof that every acceptance criterion is satisfied on main; consolidation or deferral uses not planned.
Use duplicate only when the surviving acceptance is equivalent, not merely thematically related.

Use native parent/sub-issue links for decomposition and native blocked-by/blocking links for actual
prerequisites. A parent is not automatically a blocker. Do not introduce a cycle or close an unresolved
prerequisite merely because its scope moved into an epic. Transfer the scoped gate and verify the
replacement edge first. If an authenticated write surface cannot change native edges, retain them
and pause affected closures; keep their mapped owners visible in the archive. Use Linear's native
sub-issues and blocked-by relations; for a public GitHub issue, link it from the Linear issue.

## Maintainer cadence

Review Linear Triage weekly during active development: validate reality and vision, deduplicate, choose
metadata, and promote only within the caps. Record a blocker as a native blocked-by relation with a named
prerequisite. For `needs-info`, ask 1–3 focused questions and review after 14 days. Missing information merits
a final prompt or respectful disposition, not automatic closure based on age alone.

Review Later monthly for relevance and progress. Reuse or reopen an existing scoped source when
promoting a milestone; create a new issue only when no existing source describes that deliverable.
Check the GitHub issue forms and the Linear templates against live labels whenever this schema changes. Repository file changes go through
a dedicated branch and PR; generated qualification records remain integration-owner outputs.
