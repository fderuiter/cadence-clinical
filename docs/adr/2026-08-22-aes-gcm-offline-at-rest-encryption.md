# ADR-2389: Shared AES-GCM Offline At-Rest Encryption and Key Derivation Contract

- **ID:** ADR-2389
- **Date:** 2026-08-22
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Beacon, Folio
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 5

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

Also known as: ADR-099 (former number)

- **Authors:** @jules
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Pursuant to **FDA 21 CFR Part 11** and **PRD-EDC-007**, patient-entered eCOA diary and survey answers must be encrypted at rest in local IndexedDB storage during disconnected/offline mode. Plaintext exposure of clinical observations or patient pseudonymized identifiers at-rest poses data privacy and regulatory compliance risks.

## 2. Decision Drivers & Constraints

- **Driver 1:** Secure at-rest storage for disconnected ePRO captures using standardized, byte-exact AES-GCM.
- **Driver 2:** Deterministic, cross-language cryptographic compatibility between browser-side Web Crypto and server-side Python libraries.
- **Driver 3:** No persistent storage of raw Keycloak tokens or raw symmetric keys.

## 3. Options Considered

### Option 1: AES-CBC or Fernet

- **Overview:** Standard AES block ciphers.
- _**Cons:**_ Lack of built-in authenticated data (AAD) support; Fernet has no native Web Crypto subtle API equivalent in standard browsers without massive third-party packages.

### Option 2: AES-GCM (Selected)

- **Overview:** Authenticated encryption with associated data (AEAD) using Galois/Counter Mode.
- _**Pros:**_
  - ✅ Universally supported by browser Web Crypto and Python `cryptography` libraries.
  - ✅ High performance and hardware acceleration.
  - ✅ Built-in authenticity verification (tags) and AAD binding.

## 4. Decision Outcome

- **Chosen Option:** Option 2 (AES-GCM)
- **Justification:** Chosen for native compatibility, high security, and perfect suitability for browser-based offline capture.

## 5. Consequences & Trade-offs

- **Positive Impact:** Answers are protected at rest; tamper attempts are immediately rejected on decryption.
- **Negative Impact:** Key derivation and encryption/decryption are asynchronous, requiring split transactions in IndexedDB.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/security`, `packages/ui`, `apps/subject-portal`, `apps/interop`
- **Verification Plan:** Verified through pytest and vitest suites verifying byte-identical decryption across languages.

## Amendment (2026-12-01)

Retain authenticated encryption for genuinely permitted offline data. Beacon rechecks live scope on every retried submission and Core remains the evidence authority.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
