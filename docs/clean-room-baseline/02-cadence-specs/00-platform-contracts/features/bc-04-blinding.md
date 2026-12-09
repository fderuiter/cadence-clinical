# bc-04 Blinding and emergency disclosure

## PLAT-FEAT-704 Blinding and emergency disclosure

[RECOMMENDED STANDARD] The study policy owner classifies concealed fields and derived indicators. The restricted disclosure authority separately governs emergency requests.

1. The data-access boundary shall deny Folio, Cadence Atlas, Workspace and Beacon service identities all reads of treatment arm assignments and blinding keys, including direct reads, delegated calls, derived queries and deferred work. Ordinary products receive an authorized opaque assignment receipt only.
2. Blinded responses, counts, identifiers, exports, notifications, errors, events and telemetry shall reveal zero treatment-bearing values or indicators.
3. Emergency disclosure shall use a separately authenticated human identity and a dedicated restricted operation. Recheck effective study and subject authority, mandatory clinical justification, applicable approvals and a single-use signature attestation under PLAT-FEAT-703. No ordinary product service identity may exercise this operation.
4. The disclosure boundary shall commit the outcome and notification duties before disclosing the minimum approved fields to the approved requester for the approved interval. A restricted evidence store shall retain actor, subject, time, justification, approvals, attestation, policy version and decision. Ordinary projections remain blinded after disclosure.
5. The restricted workflow shall automatically notify the study-policy-designated safety and oversight recipients within 60 seconds of commitment or expose a failed notification to authorized oversight then. Use distinct operation identities for delivery retries. Notify through restricted messages that carry an opaque reference and no treatment information. A recipient shall reestablish current authority before opening the underlying evidence.

### Acceptance criteria

```gherkin
Scenario: Ordinary service reads blocked
  Given Folio, Cadence Atlas, Workspace and Beacon each have a valid service grant for a blinded study
  When each identity requests the treatment arm or blinding key at the data-access boundary
  Then each request returns zero restricted values and no delegated access is created

Scenario: Signed emergency disclosure
  Given the dedicated clinician is authorized for one subject and has supplied the clinical justification and required approvals
  When the clinician confirms a single-use attestation
  Then only approved fields are disclosed after the restricted record and notification duties commit

Scenario: Emergency attestation cannot be replayed
  Given an emergency attestation was consumed for one subject
  When an authorized requester repeats it after the disclosure reply is lost
  Then no additional disclosure is made and the failed attempt remains in restricted evidence

Scenario: Failure of evidence or authority
  Given the restricted evidence store is unavailable or subject authority has been withdrawn
  When the clinician attempts emergency disclosure
  Then no treatment information is returned

Scenario: Side channels remain blinded
  Given two authorized routine cases differ only by their treatment assignment
  When a blinded caller compares counts, exports, notifications, errors and telemetry
  Then none of those surfaces distinguishes the assignments
```
