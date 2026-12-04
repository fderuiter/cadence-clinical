# Cadence Allocate

| Attribute          | Value                                                                      |
| ------------------ | -------------------------------------------------------------------------- |
| **Tier**           | Tier 3 — **Contract Freeze (0% new UI)**                                   |
| **UI Freeze Gate** | Locked until Tier 1 external pilot readiness (0% delivery capacity for UI) |
| **Schema**         | `allocate` (PostgreSQL, forced tenant RLS + RESTRICTIVE blinding RLS)      |
| **Staff API**      | `/api/v1/allocate` (hosted in `Cadence.Platform.Host`)                     |
| **Contracts**      | `products/allocate/Cadence.Products.Allocate.Contracts`                    |
| **Module**         | `products/allocate/Cadence.Products.Allocate`                              |

## Mission & Tier 3 Contract Freeze

Cadence Allocate owns randomization scheme execution, blinded participant treatment assignment, clinical supply kit custody (receipt, dispense, reconciliation), and strictly governed emergency unblinding.

Per the locked 2+8 product map and ADR taxonomy, **Cadence Allocate is under Tier 3 Contract Freeze**:

- **Zero new UI** is permitted in `apps/web`, `apps/subject-portal`, or `packages/ui` until Tier 1 external pilot readiness is achieved.
- Only frozen, blinded-safe public contracts (`Cadence.Products.Allocate.Contracts`), isolated backend services, and database-enforced blinding barriers are delivered in this phase.

Per **K-TRUTH-1**, **K-SCOPE-1**, **K-XS-1**, and **K-XS-2**, Cadence Core owns canonical study/participant identity and audit integrity. Allocate persists exclusively in schema `allocate` using strongly typed kernel identifiers (`ClinicalTenantId`, `ClinicalStudyId`, `ClinicalSiteId`, `ClinicalParticipantId`) with zero cross-schema SQL joins and zero references from sibling products to `Cadence.Products.Allocate` internals.

## Blinded-Safe Public Contracts

All general-purpose contracts in `Cadence.Products.Allocate.Contracts` are strictly blinded:

- `RandomizationReceipt` and `BlindedAllocationSummary` expose only opaque `AllocationId`, `KitReference`, `StratumKey`, `SequenceNumber`, `AuditBlockHash`, and `AllocatedAtUtc`. They carry **zero** treatment arm codes, arm labels, or drug identity fields.
- Emergency unblinding uses dedicated contracts (`EmergencyUnblindingRequest`, `EmergencyUnblindingReceipt`) gated behind explicit `allocate.unblind.emergency` authority.

## PostgreSQL Blinding Role & RLS Isolation

Database-layer blinding isolation is enforced independently of application code:

1. **Dedicated Blinding Role (`cadence_allocate_role`):** Created as `NOLOGIN NOSUPERUSER NOBYPASSRLS`. Only members of `cadence_allocate_role` receive `USAGE` on schema `allocate` and DML privileges on `allocate.*` tables.
2. **Explicit Revocation:** `REVOKE ALL` on schema `allocate`, all tables, and all sequences from `PUBLIC` and all non-Allocate runtime roles (`cadence_app`, `cadence_platform_app`, `cadence_folio_role`, `cadence_atlas_role`, `cadence_beacon_role`, `cadence_assure_role`, `cadence_workspace_role`).
3. **Forced Tenant RLS + RESTRICTIVE Blinding Policy:**
   - Every table in schema `allocate` (`audit_log_entries` and all 5 domain tables) enforces `GxPTenantRlsSql.EnableForTenantColumn("allocate", table)` (`FORCE ROW LEVEL SECURITY`).
   - Sensitive blinding tables (`allocate_treatment_arms`, `allocate_randomization_allocations`, `allocate_unblinding_events`) additionally enforce an `AS RESTRICTIVE` PostgreSQL RLS policy (`allocate_blinding_role_barrier`) requiring BOTH `pg_has_role(current_user, 'cadence_allocate_role', 'MEMBER')` AND `current_setting('cadence.blinding_scope', true) = 'allocate'`.
4. **Insert-Only Immutability Triggers:** PostgreSQL triggers on `allocate_randomization_allocations` and `allocate_unblinding_events` reject `UPDATE` and `DELETE` with `integrity_constraint_violation` (`23000`).

## Emergency Unblinding Governance (21 CFR Part 11)

Emergency unblinding is fail-closed and requires all of the following:

- Authenticated, tenant-scoped caller with explicit `allocate.unblind.emergency` capability evaluated by `IGxPAuthorityEvaluator`.
- Non-empty `StepUpVerificationToken`, `ClinicalJustification`, `ReasonForChange`, and `SignerDisplayName`.
- Cryptographic 21 CFR Part 11 e-signature receipt issued via `IGxPESignatureService.Sign(...)` bound to the allocation digest and revision.
- Immutable Merkle-chained audit record appended via `IGxPMerkleAuditService`.
