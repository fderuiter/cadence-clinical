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
| GitHub Issues (forms in `.github/ISSUE_TEMPLATE/`)              | Public reports and legacy issue history. New reports sync into Linear (see below).   |
| Discussions                                                     | Feedback, questions, and raw ideas that are not committed work.                      |

Linear is a planning tool, not a validated GxP record. Qualification evidence stays in the
repository: the ledger row, its tests, the merged PR and the generated RTM and IQ/OQ/PQ outputs.
Internal review and acceptance receipts live in Linear as engineering evidence (see
[Review findings and acceptance receipts](#review-findings-and-acceptance-receipts)); they are not
regulatory sign-off. Never treat a Linear status as proof that a requirement is met.

### Public intake and rollout

GitHub Issues remain open for public reports. GitHub issue sync runs in one direction for new
issues: a new GitHub issue creates a linked CAD ticket, and a new CAD ticket never creates a GitHub
issue, so the internal backlog is not mirrored. Once a pair exists, updates to it flow both ways, so
anything written on a synced CAD ticket can reach the public report. Only the bug report form applies
GitHub labels (`type:bug`, `status:needs-triage`); these are intake labels, not Linear planning status.

Triage an imported report on its synced CAD ticket rather than creating a second one, and search CAD
for an existing ticket before creating work. When a report needs internal work, create a separate
native CAD ticket for that deliverable and link the public report from it. Keep internal context,
private links, sponsor details, trial or participant data, credentials and private test logs off
synced pairs and out of public GitHub. Do not close, edit or relabel a synced pair without accepting
its public effect.

Pull-request linking is separate from GitHub Issue sync. There is no automatic issue creation for
unlinked merges in this rollout. If the Free plan is at its 250 non-archived issue limit, preserve
new work as a draft for later filing. CAD auto-archives eligible closed issues after one month of
inactivity; do not delete history or open a GitHub issue as a substitute. Seed tickets and routine
cutover wait for the maintainer to confirm capacity.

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

Linear's native pull-request mapping is the only intended automated status path for linked PRs: it
moves an issue to In Progress or In Review as the table says, and is not a one-way state machine. Every other status
change, and the priority, project, milestone, labels, assignee and scope, belongs to the maintainer.

| State       | Meaning                                                                                                                                   |
| ----------- | ----------------------------------------------------------------------------------------------------------------------------------------- |
| Triage      | New blocking review findings and imported public reports. Review weekly.                                                                  |
| Backlog     | Accepted, not yet admitted. Next-horizon work lives here with a priority.                                                                 |
| Todo        | Now-horizon work that meets the Definition of Ready.                                                                                      |
| In Progress | Implementation has started. Opening a linked draft or open PR, or closing it unmerged, moves the issue here.                              |
| In Review   | A linked PR's review request, review activity, readiness for merge, or merge moves the issue here.                                        |
| Done        | Only the maintainer moves an issue here, after checking acceptance evidence. A merge never means Done.                                    |
| Verified    | GxP-critical only, and a separate manual maintainer decision: the ledger row reads Implemented with test evidence at the merged revision. |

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
capacity in the destination horizon. The Now and Next counts are triage rules, not enforced view caps.

### Requirement issues

A requirement slice is titled with its ledger ID first, for example
`CORE-NFR-703: Privileged human sessions`. Its body links the ledger shard and the spec file, restates
the ledger gap in plain words, and says what proves it done. When the PR merges, update the ledger
row's `parity_status`, `pr_ref` and `last_verified_sha` in the same PR or its follow-up.

## Linking pull requests

Put the actual Linear key in the PR title or description. Use `Fixes CAD-<number>` only when the
merge fulfils the ticket's acceptance criteria. Use `Refs CAD-<number>` for partial, contributing or
follow-up work. Either keyword links the PR and lets the native mapping move the ticket to In Progress
or In Review; neither marks it Done on merge. GitHub linkbacks can expose the linked ticket's details,
so link only public-safe CAD tickets from a public PR. A branch copied from the
issue can also link the PR, but does not replace an explicit closing or contributing reference.
GitHub issue closing references (for example, `Closes #123`) are separate and only close the public
report when appropriate.

This applies to planned human and agent work alike. If no ticket applies (for example, routine
unplanned dependency maintenance), or filing is temporarily blocked, explain why in the PR and
link any relevant public source. Never invent a key or repurpose an unrelated ticket. Before
requiring the link in CI, verify one real ticket-to-PR handoff and its state transitions.

## Review findings and acceptance receipts

Every pull request gets an independent behavioral review before merge. The review is one native
GitHub **Comment** review per batch, anchored to the reviewed head, with each finding marked
blocking, non-blocking or question and giving its location, effect and requested correction. Each
review ends with an explicit conclusion at the full current head and target: BLOCKED, INCOMPLETE or
ZERO OPEN BLOCKERS. A changed head needs a fresh conclusion. Reviews never approve or merge, and
silence never clears a finding.

File each blocking finding into CAD Triage with the **Review finding** template (PR and reviewed
commit, severity, what breaks and for whom, what proves the fix) after searching for an existing
ticket. The reviewer may push a fix to an open PR's branch and leave a handoff comment that lists the
fix, its commit and its test and asks the PR's author to review it. For a PR that has already merged,
the fix goes in one follow-up PR from `main`, which the reviewer carries until CI is green and then
hands to the maintainer to merge.

After the maintainer merges, the reviewer checks that the merge reached the intended branch, compares
the merged tree with the reviewed work, tests at the merged revision, and assesses each acceptance
criterion. The result is one receipt per ticket and merged revision, posted as an internal comment on
the ticket the PR delivers and on its parent where there is one, and read back after writing. A receipt
uses full commit IDs and a verdict of PASS (stated scope only), PARTIAL, FAIL or BLOCKED. A changed
result gets a new receipt that names the one it supersedes. Receipts never go on a public PR. A
receipt is evidence for the maintainer's decision, not acceptance: the maintainer decides acceptance
and moves the ticket to Done.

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
