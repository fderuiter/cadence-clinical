# kernel_validation API

Generated from `docs/openapi/kernel_validation_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `POST` | `/api/v1/kernel/library-items/{itemRef}/approve` | KernelApproveLibraryItem | Approves a draft library item version with an Approved attestation (library_item.approve). |
| `POST` | `/api/v1/kernel/rule-packs` | KernelDraftRulePack | Drafts a versioned RulePack library item from a JSON pack with required SHA-256 verification (library_item.draft). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/attention` | KernelGetStudyAttention | Lists a study's open proposals and active (Open or Investigating) validation findings in one attention read. |
| `GET` | `/api/v1/kernel/studies/{studyRef}/rule-packs` | KernelListStudyRulePacks | Lists rule-pack library items in the tenant and indicates which versions are pinned on the study. |
| `POST` | `/api/v1/kernel/studies/{studyRef}/rule-packs/{itemRef}/preview` | KernelPreviewStudyRulePack | Evaluates a draft or approved rule pack in memory over the study's current collection records without mutating state. |
| `PUT` | `/api/v1/kernel/studies/{studyRef}/standards` | KernelDeclareStudyRulePacks | Declares or updates the approved rule-pack library items pinned on a study (study.declare_standards). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/validation/findings` | KernelListStudyValidationFindings | Lists derived validation findings for a study, optionally filtered by stage, repeatable status, severity, rule pack or dataset. |
| `GET` | `/api/v1/kernel/validation/findings/{findingRef}` | KernelGetValidationFinding | Returns one derived validation finding and its structured provenance explanation. |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/accept` | KernelAcceptValidationFinding | Accepts an open or investigating validation finding with a Responsibility electronic signature (validation_finding.accept). |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/classify` | KernelClassifyValidationFinding | Classifies a detected validation finding (validation_finding.classify). |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/explain` | KernelExplainValidationFinding | Explains an open or investigating validation finding with an Approved electronic signature (validation_finding.explain). |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/investigate` | KernelInvestigateValidationFinding | Marks an open validation finding as under investigation (validation_finding.investigate). |
| `POST` | `/api/v1/kernel/validation/findings/{findingRef}/reopen` | KernelReopenValidationFinding | Withdraws an investigation, acceptance or explanation on a validation finding (validation_finding.reopen). |
| `POST` | `/api/v1/kernel/validation/studies/validate` | KernelValidateStudy | Evaluates a candidate study/protocol definition against structural, reference-integrity, and schedule conformance rules without persisting any durable state (CORE-FEAT-712). |
| `GET` | `/api/v1/kernel/work-queues` | KernelReadWorkQueues | Reads the caller's capability-keyed work queues in the current tenant or within a scope. |
| `POST` | `/api/v1/kernel/work-queues` | KernelDefineWorkQueue | Defines the next version of a capability-keyed work queue in the caller's tenant (work_queue.define). |
