# Workflows and contracts

## VIGI-WF-701 Intake and maintain a case

The processor enters content or decodes supported XML, obtains explicit validation if requested and submits a create or edit. Verify save, validation and export independently with the same missing mandatory field. An accepted mutation changes active content and produces attributable request activity. A local validation result carries no receiver status. Dependencies span VIGI-FEAT-701 through VIGI-FEAT-708, VIGI-FEAT-711 and VIGI-FEAT-719.

```mermaid
sequenceDiagram
  actor Processor
  participant Vigil
  opt Supported XML
    Processor->>Vigil: Decode one report
    Vigil-->>Processor: Editable candidate or rejection
  end
  Processor->>Vigil: Check supplied report
  Vigil-->>Processor: Explicit validation outcome
  Processor->>Vigil: Submit create or edit
  Vigil-->>Processor: Independent mutation outcome
```

## VIGI-WF-702 Prepare a local reporting artifact

An authorized operator encodes one supported report or requests a selected case presentation. Verify a local round trip for repeated sources and an independent round trip for identifiers, controlled values and releases, date precision, units, missingness and relationships before external use. Report transformation loss explicitly. Receiver integration requires approved acknowledgement, retransmission and correction semantics. See VIGI-FEAT-711 through VIGI-FEAT-713 and VIGI-AMB-701.

## VIGI-WF-703 Establish terminology

The reference operator submits supported reference data. The processor selects a supported release and language. Compare lookup, save, validation and export for known, unknown and wrong-release values. Reference load success, activation and case conformity are separate outcomes. See VIGI-FEAT-709 and VIGI-FEAT-710.

## VIGI-WF-704 Review a synthetic pair or disclosure candidate

The steward binds supplied report identities to a canonical pair. The analyst compares and inspects a recorded decision. Repeating a frozen valid decision preserves the outcome and basis. A separate disclosure request evaluates a masked rendered candidate, checks current dispositions and requires candidate-bound approval for release. After content changes, repeat review on the current artifact. Pair decisions and release decisions authorize no case mutation. See VIGI-FEAT-714 through VIGI-FEAT-717 and VIGI-FEAT-720 through VIGI-FEAT-725.

| Contract concern | Supported behavior and open guarantees |
| --- | --- |
| Queries | Active listing and selected retrieval are supported. Search filters, general sorting, pagination and stable traversal under mutation are open. |
| Granularity | Local conversion handles one report. Reference loading and synthetic pair batches have distinct policies. Regulatory batching and partial receipt handling are open. |
| Versions | Pin ICH E2B(R3) receiver profile and MedDRA edition and language before external use. Distinguish sender and worldwide identifiers from message identity. |
| Failure and compensation | Invalid local input yields rejection. Ambiguous mutation timeout, rollback, competing changes and partial writes need reconciliation policy. |
| Replay and ordering | Pair identity and content-bound approval support comparison and re-review. Request idempotency keys, message retries and event ordering await owner decisions. |
| Timing | Local exchange yields a synchronous outcome. Profile-specific timeouts, async deadlines, delivery SLAs and regulatory clocks remain open under VIGI-AMB-715 and VIGI-AMB-716. |
