# kernel_trust API

Generated from `docs/openapi/kernel_trust_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `POST` | `/api/v1/kernel/accounts` | KernelCreateDelegatedAccount | Atomically creates a delegated account with an initial role assignment within the administrator's privilege ceiling (account.create). |
| `GET` | `/api/v1/kernel/accounts/{accountId}/lockout` | KernelGetAccountLockout | Evaluates an account's timed lockout status deterministically against IClock (account.lockout.read). |
| `POST` | `/api/v1/kernel/accounts/{accountId}/lockout` | KernelRecordAccountLockout | Records a timed lockout window on an account (account.security_state.update). |
| `POST` | `/api/v1/kernel/accounts/{accountId}/unlock` | KernelClearAccountLockout | Clears an account lockout and resets failed attempts when authorized for the stored role (account.lockout.clear). |
| `GET` | `/api/v1/kernel/grants` | KernelListGrants | Queries canonical grants and delegations with bitemporal valid_at and known_at evaluation (K-TIME-1). |
| `POST` | `/api/v1/kernel/grants` | KernelIssueGrant | Issues a canonical bitemporal grant to an actor within a scope (grant.issue). |
| `POST` | `/api/v1/kernel/grants/{grantRef}/delegate` | KernelDelegateGrant | Delegates authority bounded by a parent grant carrying withGrantOption (grant.delegate). |
| `POST` | `/api/v1/kernel/grants/{grantRef}/revoke` | KernelRevokeGrant | Ends a grant or delegation's bitemporal validity at effective_at without erasing prior periods (grant.revoke). |
| `GET` | `/api/v1/kernel/qualification-requirements` | KernelListQualificationRequirements | Queries canonical qualification requirements with bitemporal valid_at and known_at evaluation (K-TIME-1). |
| `POST` | `/api/v1/kernel/qualification-requirements` | KernelDefineQualificationRequirement | Defines a bitemporal qualification requirement gating a capability within a scope (qualification_requirement.define). |
| `POST` | `/api/v1/kernel/qualification-requirements/{requirementRef}/retire` | KernelRetireQualificationRequirement | Retires a qualification requirement at effective_at while preserving earlier periods (qualification_requirement.retire). |
| `GET` | `/api/v1/kernel/qualifications` | KernelListQualifications | Queries canonical qualifications with bitemporal valid_at and known_at evaluation (K-TIME-1). |
| `POST` | `/api/v1/kernel/qualifications` | KernelRecordQualification | Records an artifact-backed bitemporal qualification for an actor (qualification.record). |
| `POST` | `/api/v1/kernel/qualifications/{qualificationRef}/revoke` | KernelRevokeQualification | Ends a qualification's bitemporal validity at effective_at (qualification.revoke). |
| `GET` | `/api/v1/kernel/roles` | KernelListRoles | Lists canonical roles defined in the caller's tenant (role.list). |
| `POST` | `/api/v1/kernel/roles` | KernelDefineRole | Defines an immutable capability bundle role in the caller's tenant (role.define). |
| `GET` | `/api/v1/kernel/roles/{roleRef}` | KernelGetRole | Retrieves a single canonical role by NodeRef, UUID, or code in the caller's tenant (role.read). |
