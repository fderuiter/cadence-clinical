# intelligence API

Generated from `docs/openapi/intelligence_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/ai/audit/runs` | AiAuditRuns | Every agent run in the tenant, newest first, as ledger metadata with its integrity check; auditors and inspectors only. |
| `POST` | `/api/v1/ai/biometrics/verify-liveness` | AiVerifyLiveness | Tests video frame payloads for anti-spoofing in temporary memory and returns signed liveness tokens. |
| `GET` | `/api/v1/ai/controls` | AiListControls | The tenant's AI kill switches and monthly token budgets. |
| `PUT` | `/api/v1/ai/controls/{scope}` | AiSetControl | Switches agents on or off for every task ('*') or one task, and sets the monthly token budget (agent_control.set). |
| `POST` | `/api/v1/ai/evaluation-runs` | AiRecordEvaluationRun | Stores a client's evaluation run record as imported after checking it against its task configuration version, set, criteria and case results (evaluation_run.record, ADR-2634); an imported run never backs a qualification. |
| `GET` | `/api/v1/ai/evaluation-runs/{runId}` | AiGetEvaluationRun | One stored evaluation run with its record, exactly as hashed. |
| `POST` | `/api/v1/ai/intent/route` | RouteAiIntent | Match a command-palette query against fixed patterns and return the navigation targets the caller's roles allow. |
| `GET` | `/api/v1/ai/plans/{planRef}` | AiGetPlan | A stored agent plan with its hash verified as read, its claims, citations and affected objects masked and titled for the caller, and dropped items by reason only. |
| `GET` | `/api/v1/ai/runs` | AiListMyRuns | The caller's latest agent runs from the interaction ledger, newest first. |
| `GET` | `/api/v1/ai/runs/{runId}` | AiGetMyRun | One of the caller's agent runs with its request, answer, usage and integrity hash. |
| `GET` | `/api/v1/ai/tasks` | AiListTasks | The agent task configuration versions in this deployment, with their content hashes and the tenant's qualification of each. |
| `GET` | `/api/v1/ai/tasks/{key}/evaluation-runs` | AiListEvaluationRuns | The stored evaluation runs of a task, newest first, optionally of one version. |
| `POST` | `/api/v1/ai/tasks/{key}/runs` | AiRunTask | Runs a qualified agent task in one study for the caller; returns the run, its outcome and the kernel Proposal it wrote (ADR-2633, K-AI-1). |
| `POST` | `/api/v1/ai/tasks/{key}/versions/{version}/evaluation-runs/execute` | AiExecuteEvaluationRun | Runs the task configuration version on its pinned evaluation set on the server, on the deterministic fake provider unless a real one is enabled, and stores the server-attested run (evaluation_run.record, ADR-2634). |
| `POST` | `/api/v1/ai/tasks/{key}/versions/{version}/qualification` | AiQualifyTask | Signs an Approved attestation over a task configuration version with an X-Sig-Token step-up token and qualifies it on a server-executed, accepted evaluation run (task_configuration.qualify, ADR-2631). |
| `POST` | `/api/v1/ai/tasks/{key}/versions/{version}/suspension` | AiSuspendTask | Takes a qualified task configuration version out of use until it is qualified again (task_configuration.suspend). |
