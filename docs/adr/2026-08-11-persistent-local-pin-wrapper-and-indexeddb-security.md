# ADR-2360: Persistent Local PIN Wrapper and Secure Offline IndexedDB Encryption

- **ID:** ADR-2360
- **Date:** 2026-08-11
- **Last-Revised:** 2026-12-28
- **Status:** Amended
- **Category:** legacy
- **Scope:** Folio
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 5

> [!NOTE]
> **Amended (2026-12-01, 2026-12-27, 2026-12-28).** The dated amendments of [2026-12-01](#amendment-2026-12-01), [2026-12-27](#amendment-2026-12-27) and [2026-12-28](#amendment-2026-12-28) define how to apply this decision. The last is proposed with the change that adds it, and merging that change accepts it.

- **Authors:** @jules
- **Deciders:** @jules, @fderuiter

---

## 1. Context & Problem Statement

When internet connectivity is lost, the eCOA Subject Portal (`apps/subject-portal`) transitions seamlessly into Offline Capture Mode. During this time, user inputs and clinical diary data must be preserved securely in local browser storage. Per **PRD-EDC-007**, this data must be encrypted locally in IndexedDB using AES-GCM.
To achieve secure key-wrapping, key derivation, and multi-user isolation on shared devices without exposing raw master keys or session keys to local storage, we require a persistent local PIN wrapper mechanism.

## 2. Decision Drivers & Constraints

- **Compliance:** Support 21 CFR Part 11 and EU Annex 11 requirements for local data security and transaction non-repudiation (**Trace-9**).
- **Security:** Ensure zero plain-text storage of master keys or session keys in browser storage (**PRD-EDC-007**).
- **Usability:** Allow subjects to unlock and decrypt their offline queue using a user-supplied 4-digit PIN, even across browser reloads or network restarts.
- **Robustness:** Resolve synchronization and conflict states on reconnection while guaranteeing data integrity (**PRD-EDC-008**).

## 3. Options Considered

### Option 1: Plaintext Local Key Storage

Store the derived AES-GCM session key directly in local storage.

- _**Pros:**_
  - Simple to implement and requires no PIN interaction.
- _**Cons:**_
  - ❌ Fails to satisfy security requirements under GxP / Part 11.
  - ❌ Allows any unauthorized user or extension with local storage access to decrypt patient records.

### Option 2: PIN-Wrapped Persistent Local Key Storage (Selected)

Leverage a 4-digit user PIN to wrap the cryptographic master key, storing only the wrapped key and verification salt in browser persistent storage.

- _**Pros:**_
  - ✅ Securely derives the decryption key from PIN on-demand.
  - ✅ Eliminates the risk of plain-text cryptographic keys being exposed in persistent storage.
  - ✅ Correctly implements local IndexedDB security in alignment with **PRD-EDC-007**.
- _**Cons:**_
  - Requires user interaction to supply the PIN to unlock the sync queue.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Choosing Option 2 guarantees compliance with **PRD-EDC-007** and **Trace-9** requirements. The cryptographic master key is wrapped and securely persisted, and the active session key is maintained purely in-memory.

## 5. Consequences & Trade-offs

- **Positive Impact:** Full compliance with 21 CFR Part 11 and EU Annex 11 security guidelines. Strong data security on shared patient devices.
- **Negative Impact / Technical Debt:** Added client-side cryptographic overhead during PIN validation and key derivation.
- **Mitigation Strategy:** Leverage Web Crypto API native primitives for fast, standardized PBKDF2/AES-GCM encryption on modern mobile and desktop browsers.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `apps/subject-portal`
  - `packages/ui`
- **Verification Plan:**
  - Verified via ESLint / `make lint` cleanups to prevent style regressions.
  - Verified via frontend unit and integration tests (`pnpm -r test`) ensuring `pin-wrapper.test.js` covers both success and failure execution branches.

## Amendment (2026-12-01)

Retain durable encryption for local clinical staging only inside approved workflows. Revalidate scope and revision through Core whenever Folio data is replayed.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.

## Amendment (2026-12-27)

These rules apply to the participant portal's offline store (BEAC-NFR-702, BEAC-NFR-714).

- Everything in a queued submission that the participant wrote or that identifies them is stored only encrypted. That includes the signing reason and the answers the server returns after resolving a conflict. When no key is in memory, resolved answers are left out.
- Unlocking and offline signing share one count of wrong PINs, stored in the participant's own database. The fifth wrong PIN pauses both.
- A pending PIN reset names the participant who asked for it. Any other marker is discarded and erases nothing.
- When a session with no PIN goes idle, the portal empties its stores and shows a lock that only a fresh sign-in opens, including after a reload. The encrypted database stays on the device.

## Amendment (2026-12-28)

Proposed by the change that adds it. @fderuiter accepts it by merging that change.

Until now, five wrong PINs left only a PIN reset, which erases the answers a participant has not sent. This amendment adds a way back that keeps them.

- After five wrong PINs, a fresh online sign-in by the same participant, still assigned to the study recorded at their last sign-in before the pause, gives five new tries.
- The sign-in never opens the vault. The key is still wrapped by the PIN alone, and the encryption is unchanged.
- Fresh means that the password was entered for this sign-in. The portal asks the identity provider for it (`prompt=login`) and then checks the ID token: `auth_time` must be later than the last one this device recorded for the participant, and at most two minutes before the token was issued. Both times are the identity provider's, so changing the device's clock has no effect. A session that was already open keeps its old `auth_time` and gives nothing.
- The record of the last sign-in is kept in the participant's own database, beside the count. One transaction spends the sign-in and clears the count, so each sign-in gives new tries once.
- A participant can get three sets of new tries in a row, which allows 20 wrong PINs in all. The right PIN starts that count again. After the third set only a PIN reset is left, with its warning. A limit is needed because someone who knows the account password could otherwise keep guessing the PIN and read answers that were never sent.
- Offline, the pause holds as before. A token without `auth_time` gives nothing. Keycloak puts the claim in the ID token through its default `basic` client scope, so a realm must keep that scope on the participant client.

These checks run on the device. They stop someone who uses the portal, not someone who copies its database and guesses the PIN elsewhere. That limit is unchanged.
