# bc-03 Regulated audit and signatures

## PLAT-FEAT-703 Regulated audit and signatures

[RECOMMENDED STANDARD] The assurance owner identifies regulated record classes and applicable signing controls. The record owner supplies stable record identity and revision. The evidence custodian and independently authorized verifier have separate authority.

1. The record authority shall commit each regulated creation, amendment or retirement together with its audit entry in one durable all-or-nothing outcome before publishing the new state or acknowledging success.
2. The audit authority shall record the actor, delegated client when applicable, scope, operation, event and recording instants, reason, predecessor and successor revision digests. It shall preserve original information and reject changes to committed entries.
3. The evidence authority shall assign consecutive positive sequence numbers in durable commit order within each tenant and regulated record chain. Concurrent commits against one expected revision yield one winner. A failed commit consumes no sequence position.
4. For entry $i$, the evidence authority shall compute $H_i=\operatorname{SHA256}(E(i,H_{i-1},A_i))$. $H_0$ is the digest of a domain tag and chain identity. $A_i$ is the immutable audit tuple. $E$ has a pinned canonical version, fixed field order, distinguishable absent values, and length-delimited canonical values. Timestamps use UTC and strings use normalized Unicode. A canonical version change is a prospectively recorded transition.
5. The evidence authority shall make the ordered entries and an authenticated checkpoint available to an independently authorized verifier. The checkpoint binds chain identity, count and final digest and is retained under independent integrity custody. The verifier shall reject a missing position, reordered stream, changed field, incorrect link or final count/digest mismatch, including tail truncation. Verify the checkpoint against the expected cutoff and independently held trust information.
6. The signing authority shall issue a scoped, expiring, single-use authorization bound to the verified signer, displayed signature meaning, mandatory reason, record identity and reviewed revision digest. The confirmation shall consume it atomically with signature and audit commitment. A superseded revision, changed signed intent, expired authorization or consumed authorization shall fail without creating a signature.
7. The evidence authority shall preserve readable signer name, meaning, reason and signing time and verifiable exact-revision linkage across export and restoration.
8. The records custodian shall soft-retire regulated study and clinical records and preserve read-only retrieval of the full revision and audit history. An active or unconfirmed legal hold shall block disposition. Apply approved disposition only to eligible copies or data outside that no-physical-deletion invariant, and retain the decision. Audit retention shall be at least as long as subject record retention.

PLAT-AMB-703 and CORE-ADR-702 govern this binding. An identical currently authorized retry after lost acknowledgement returns the original receipt and recording time.

### Acceptance criteria

```gherkin
Scenario: Commit survives a lost acknowledgement
  Given revision 4 and entry 12 committed together and the success reply was lost
  When the authorized writer repeats the same scoped operation and content
  Then the original receipt and recording time return and the chain still has 12 entries

Scenario: Evidence commitment fails
  Given the custodian cannot persist entry 13 for an amendment to revision 4
  When the writer submits the amendment
  Then no successor becomes visible and no success is acknowledged

Scenario: Signature authorization is consumed once
  Given an authorized signer confirmed revision 4 with a stated meaning and reason
  When two simultaneous deliveries reuse the consumed authorization
  Then both are rejected and exactly one linked signature remains

Scenario: Signing a superseded revision
  Given a signing authorization references revision 4 and revision 5 has committed
  When the signer confirms the earlier intent
  Then the service accepts no signature on either revision

Scenario: Hold wins over disposition
  Given a legal hold becomes effective before copy disposition commits
  When the custodian attempts the disposition
  Then the copy is retained and authorized reviewers can retrieve all revisions and their audit history

Scenario: Tail omission is detected
  Given an independent checkpoint covers positions 1 through 12
  When a verifier receives positions 1 through 11 with internally valid links
  Then the verifier rejects the copy because its terminal count and digest do not match the checkpoint

Scenario: Altered or reordered evidence
  Given an authenticated checkpoint covers 12 entries
  When the verifier receives the same entries with one changed reason or positions 8 and 9 interchanged
  Then verification fails at the changed digest or first out-of-order sequence position
```
