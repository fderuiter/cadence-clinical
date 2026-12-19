# kernel_governance API

Generated from `docs/openapi/kernel_governance_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `POST` | `/api/v1/kernel/effectivities/{effectivityRef}/status` | KernelChangeEffectivityStatus | Transitions an effectivity's status in valid time with supporting approval artifact evidence (effectivity.change_status, K-TIME-5). |
| `GET` | `/api/v1/kernel/protocol-versions/{versionRef}/approval-readiness` | KernelGetProtocolApprovalReadiness | Evaluates read-only approval readiness, simulation report binding, and wire-masked explanation items for a protocol version prior to step-up authentication (K-PROT-2, K-SIM-5). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/approve` | KernelApproveProtocolVersion | Records a 21 CFR Part 11 Approved attestation bound to the frozen protocol content hash and approves the protocol version (protocol.approve). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/effectivities` | KernelDeclareEffectivity | Declares a Pending protocol-version effectivity for the whole study, a country, or one study site (effectivity.declare). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/fork` | KernelForkProtocolVersion | Forks an approved protocol version into the study's next numbered Draft protocol amendment with optional expected-current concurrency and fail-closed conformance validation (protocol.amend, CORE-FEAT-703). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/return-to-draft` | KernelReturnProtocolVersionToDraft | Returns an InReview protocol version to Draft, clearing its content hash so it can be revised (protocol.return_to_draft). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/submit-for-review` | KernelSubmitProtocolVersionForReview | Freezes a draft protocol version's content, computes its content hash, and moves it to InReview (protocol.submit_for_review). |
| `POST` | `/api/v1/kernel/protocol-versions/{versionRef}/withdraw` | KernelWithdrawProtocolVersion | Records a 21 CFR Part 11 Withdrawn attestation bound to the frozen protocol content hash and withdraws an InReview or Approved protocol version (protocol.withdraw). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/artifacts` | KernelListStudyArtifacts | Lists evidence artifacts registered for a study, newest first. |
| `POST` | `/api/v1/kernel/studies/{studyRef}/artifacts` | KernelRegisterStudyArtifact | Registers an immutable study evidence artifact version such as an ethics approval, regulatory approval, or CTA acknowledgement (artifact.register). |
| `GET` | `/api/v1/kernel/studies/{studyRef}/effectivities` | KernelListStudyEffectivities | Lists bitemporal protocol-version effectivities declared for a study. |
| `POST` | `/api/v1/kernel/study-sites/{studySiteRef}/activate` | KernelActivateStudySite | Activates a kernel study site once at least one protocol version is effective there (study_site.activate, K-TIME-4). |
