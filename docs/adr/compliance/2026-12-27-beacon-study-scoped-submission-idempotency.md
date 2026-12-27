# ADR-COMPLIANCE-20261227-beacon-study-scoped-submission-idempotency: Beacon Study-Scoped Submission Idempotency and Consent Uniqueness

- **ID:** ADR-COMPLIANCE-20261227-beacon-study-scoped-submission-idempotency
- **Date:** 2026-12-27
- **Last-Revised:** 2026-12-27
- **Status:** Accepted
- **Category:** compliance
- **Scope:** Beacon
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-116, ADR-2217, ADR-COMPLIANCE-20261209-beacon-participant-withdrawal-and-post-withdrawal-disposition
- **Enforced-By:** products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconConsentAtomicityPostgresTests.cs, products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconSubmissionIdempotencyMigrationPostgresTests.cs, products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconReconsentGatePostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

A participant device sends an idempotency key with each ePRO entry and each offline replay, so that a retry is stored once. Beacon looked the key up by tenant and participant and left out the study. When one participant key appears in two studies and the device reuses a key, the second study's submission was treated as a replay of the first. The device was told the submission had been received, and nothing was stored for the second study.

Three indexes that the Beacon model declares were also never created by any migration, so the database did not enforce them:

- one offline submission receipt per idempotency key
- one re-consent requirement per participant and revision
- the consent record lookup by study and participant

The declared re-consent index had a fault of its own. It left out the consent form, so a requirement for the main form at `v2.0` and one for an addendum at `v2.0` were the same row, and signing either one settled both.

## 2. Decision Drivers & Constraints

- **Data integrity (`PRD-DCT-001`, `PRD-SYS-001`):** A diary submission that is acknowledged must be stored.
- **Fail-closed consent (`PRD-SUB-007`, `PRD-SYS-179`):** One signature must not settle a requirement for a different form.
- **Existing evidence:** A migration must not change, merge or drop a stored clinical record.
- **Kernel boundary:** A participant key identifies a person within a study, so a key without the study does not identify a submission.

## 3. Options Considered

### Option 1: Keep the study-blind key and refuse a mismatch

- **Overview:** Compare the stored study on a key match and return a conflict.
- **Pros:**
  - ✅ No schema change.
- **Cons:**
  - ❌ A valid submission is refused, and the device cannot fix it because the entry already carries its key.

### Option 2: Add the study to the unique key - Selected

- **Overview:** The unique key becomes tenant, study, participant and idempotency key. The re-consent key becomes tenant, study, participant, form and revision.
- **Pros:**
  - ✅ Both submissions are stored, and a retry within one study is still stored once.
  - ✅ The new ePRO key contains every column of the old one, so rows that satisfied the old key satisfy the new one.
- **Cons:**
  - ❌ The migration cannot be rolled back once two studies share a key.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** It is the only option that stores what the participant sent. The database enforces the same rule that the service applies, so two concurrent requests cannot both pass.

## 5. Consequences & Trade-offs

- **Positive Impact:** Two studies can reuse a key without losing data, and the indexes the model declares exist in the database.
- **Negative Impact / Technical Debt:** The migration can stop on data that should not exist.
- **Mitigation Strategy:** Existing rows are handled as follows. No row is rewritten or dropped in any case.
  - **ePRO submissions:** Every stored row fits the new key, because the old key was stricter.
  - **Offline receipts and re-consent requirements:** No unique index existed, so a duplicate is possible in principle. If there is one, PostgreSQL stops the migration with a unique violation, nothing is applied, and an operator resolves the duplicate under a documented reason before running it again.
  - **Submissions already lost to a cross-study match:** They cannot be rebuilt from the database, because only the first study's copy was stored. The device holds the only other copy.
  - **Rollback:** It is refused once two studies share an ePRO key, because the old key would need one submission removed.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/beacon/Cadence.Products.Beacon` (`BeaconEproIngestionService`, `BeaconOfflineReplayService`, `BeaconEligibilityGate`, migration `20261227033347_ScopeSubmissionIdempotencyToStudy`).
- **Verification Plan:** PostgreSQL tests submit the same key in two studies, compare every index the model declares with the migrated database, require two forms with the same revision label separately, and run the migration up and down over stored rows, including a duplicate and a shared key.
- **Before migrating a database that holds data:** Run the query below as a role that bypasses row-level security, because a tenant-scoped role sees only its own rows. An empty result means that the migration will not stop.

```sql
SELECT 'offline receipt' AS kind, tenant_id, study_key, participant_key, "IdempotencyKey" AS duplicate, count(*)
FROM beacon.beacon_offline_submission_receipts
GROUP BY 2, 3, 4, 5 HAVING count(*) > 1
UNION ALL
SELECT 're-consent requirement', tenant_id, study_key, participant_key, "TemplateCode" || ' ' || "RequiredRevision", count(*)
FROM beacon.beacon_reconsent_requirements
GROUP BY tenant_id, study_key, participant_key, "TemplateCode", "RequiredRevision" HAVING count(*) > 1;
```
