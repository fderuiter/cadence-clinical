# Clinical Kernel ADRs (`kernel`)

Architectural Decision Record inventory for **0. Clinical Kernel (K001–K037)**. Use the [decision register](../README.md) for active decisions by product scope.

- [ADR Hub](../index.md) · [ADR Template](../TEMPLATE.md) · [Frozen Legacy Decisions](../legacy-index.md#0-clinical-kernel-k001k037)
- Scaffold a new decision in this shard with `pnpm cadence scaffold adr --domain kernel "<title>"`.
- Entries below use `# ADR-KERNEL-YYYYMMDD-<slug>: <title>` and are sorted alphabetically by filename.

## Decisions

- [ADR-KERNEL-20261128-consolidate-delegation-of-authority-onto-kernel-grants-and-unify-protocol-training-in-knowledge: Consolidate Delegation of Authority onto Kernel Grants and Unify Protocol Training in Knowledge](2026-11-28-consolidate-delegation-of-authority-onto-kernel-grants-and-unify-protocol-training-in-knowledge.md) (2026-11-28)
- [ADR-KERNEL-20261128-index-clinical-entities-across-kernel-and-module-search-contributors-and-route-noderef-scopes: Index clinical entities across kernel and module search contributors and route NodeRef scopes](2026-11-28-index-clinical-entities-across-kernel-and-module-search-contributors-and-route-noderef-scopes.md) (2026-11-28)
- [ADR-KERNEL-20261128-synchronous-query-projection-milestone-lock-readiness-and-asymmetric-database-lock-certificates: Synchronous Query Projection, Milestone Lock Readiness, and Asymmetric Database Lock Certificates](2026-11-28-synchronous-query-projection-milestone-lock-readiness-and-asymmetric-database-lock-certificates.md) (2026-11-28)
- [ADR-KERNEL-20261128-targeted-sdv-flags-medical-review-assertions-and-closeout-readiness: Targeted SDV Flags, Medical Review Assertions, and Closeout Readiness](2026-11-28-targeted-sdv-flags-medical-review-assertions-and-closeout-readiness.md) (2026-11-28)
- [ADR-KERNEL-20261130-index-outbox-history-and-batch-parent-scope-walks-for-activity-projection: Index Outbox History and Batch Parent Scope Walks for Activity Projection](2026-11-30-index-outbox-history-and-batch-parent-scope-walks-for-activity-projection.md) (2026-11-30)
- [ADR-KERNEL-20261209-atlas-document-version-custody-placement-and-review-races: Atlas Document Version Custody, Placement Grant Parity, and Review Race Resolution](2026-12-09-atlas-document-version-custody-placement-and-review-races.md) (2026-12-09)
- [ADR-KERNEL-20261209-atlas-reporting-cutoffs-and-committed-visit-reissuance: Atlas Bi-Temporal Reporting Cutoffs and Committed Visit Reissuance](2026-12-09-atlas-reporting-cutoffs-and-committed-visit-reissuance.md) (2026-12-09)
- [ADR-KERNEL-20261209-beacon-membership-binding-and-roster-import-semantics: Beacon Identity-to-Membership Binding and Idempotent Roster Import Semantics](2026-12-09-beacon-membership-binding-and-roster-import-semantics.md) (2026-12-09)
- [ADR-KERNEL-20261209-blueprint-schedule-cardinality-and-batch-atomicity: Blueprint Schedule Cardinality, Acyclicity, and Atomic Batch Mutations](2026-12-09-blueprint-schedule-cardinality-and-batch-atomicity.md) (2026-12-09)
- [ADR-KERNEL-20261209-bounded-audit-evidence-retrieval-and-retention: Bounded Audit Evidence Retrieval, Envelope v2, and Retention Invariance](2026-12-09-bounded-audit-evidence-retrieval-and-retention.md) (2026-12-09)
- [ADR-KERNEL-20261209-clinical-notification-subscription-profiles-and-matching: Clinical Notification Subscription Profiles and Grant-Checked Matching](2026-12-09-clinical-notification-subscription-profiles-and-matching.md) (2026-12-09)
- [ADR-KERNEL-20261209-context-bound-fail-closed-protocol-conformance-gate: Context-Bound Fail-Closed Protocol Conformance Gate](2026-12-09-context-bound-fail-closed-protocol-conformance-gate.md) (2026-12-09)
- [ADR-KERNEL-20261209-observation-amendment-parity-projection-over-revisions: Observation Amendment Parity Projection Over ADR-2621 Revisions](2026-12-09-observation-amendment-parity-projection-over-revisions.md) (2026-12-09)
- [ADR-KERNEL-20261209-version-bound-signature-linkage-and-export-manifestation: Version-Bound Electronic Signature Linkage and Export Manifestation](2026-12-09-version-bound-signature-linkage-and-export-manifestation.md) (2026-12-09)
- [ADR-KERNEL-20261210-scoped-idempotency-and-semantic-payload-canonicalization: Scoped Idempotency Keys, Semantic Payload Canonicalization, and Receipt Preservation](2026-12-10-scoped-idempotency-and-semantic-payload-canonicalization.md) (2026-12-10)
- [ADR-KERNEL-20261213-unambiguous-time-offset-and-dst-semantics: Unified Temporal Value Contracts, Companion Offset/IANA Columns, and Lossless FHIR Precision Mapping](2026-12-13-unambiguous-time-offset-and-dst-semantics.md) (2026-12-13)
- [ADR-KERNEL-20261221-terminology-binding-codelist-subsets-and-cdisc-mapping: Protocol Codelist Subsets on TerminologyBinding and Fail-Closed CDISC Terminology Governance](2026-12-21-terminology-binding-codelist-subsets-and-cdisc-mapping.md) (2026-12-21)
- [ADR-KERNEL-20261227-compiled-forms-keep-structure-and-item-value-format: Compiled Forms Keep Their Structure, and Collection Items State a Value Format](2026-12-27-compiled-forms-keep-structure-and-item-value-format.md) (2026-12-27)
- [ADR-KERNEL-20261227-protocol-decisions-commit-as-one: Protocol Decisions Commit as One and Name the Revision They Were Made On](2026-12-27-protocol-decisions-commit-as-one.md) (2026-12-27)
- [ADR-KERNEL-20261227-query-assertions-join-the-module-command: Query Assertions Join the Module Command That States Them](2026-12-27-query-assertions-join-the-module-command.md) (2026-12-27)
- [ADR-KERNEL-20261230-deferred-notification-delivery-and-outbox-requeue-semantics: Deferred Notification Per-Recipient Delivery Semantics and Authorized Outbox Requeue](2026-12-30-deferred-notification-delivery-and-outbox-requeue-semantics.md) (2026-12-30)
