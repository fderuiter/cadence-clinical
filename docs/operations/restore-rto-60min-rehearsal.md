# 60-Minute Critical Operations Restore Rehearsal (`WORK-NFR-707`)

## Objective

Verify that Cadence Workspace and Clinical Kernel critical operations can be restored from a consistent backup (authoritative clinical records, audit Merkle chain, and integrity checksums) within the normative **60-minute Recovery Time Objective (RTO)** before every release and on a quarterly Annex 11 cadence.

## Automated Verification Procedure

1. **Domain & Orchestration Verification:** Execute `RestoreRehearsalService` unit verification (`tests/Cadence.UnitTests/Kernel/AccessMessagingResilienceTests.cs`) proving:
   - Authorized pre-release and quarterly rehearsals complete within the 60-minute (`TimeSpan.FromMinutes(60)`) budget with verified acknowledged revisions and intact Merkle audit chain.
   - Any restore exceeding 60 minutes fails closed with `K.Resilience.RtoBudgetExceeded`.
   - Unauthorized callers are denied with `K.Resilience.Unauthorized`.
2. **Executable Rehearsal Script:** Run `node scripts/verify-restore-rto.mjs` (pre-release) and `node scripts/verify-restore-rto.mjs --quarterly` (quarterly Annex 11 cadence) to emit structured JSON recovery evidence containing `startedAt`, `completedAt`, `elapsedMs`, `targetRtoMs` (`3600000`), `withinRto`, `verifiedAcknowledgedRevisions`, and `snapshotSha256`.

## Evidence Record

- **Pre-release exercise:** Executed via `node scripts/verify-restore-rto.mjs` and `AccessMessagingResilienceTests.WorkNfr707_RestoreRehearsal_MeetsSixtyMinuteRtoRejectsOverrunAndUnauthorized`.
- **Quarterly Annex 11 exercise:** Supported via `--quarterly` flag and `RestoreExerciseKind.QuarterlyAnnex11`.
