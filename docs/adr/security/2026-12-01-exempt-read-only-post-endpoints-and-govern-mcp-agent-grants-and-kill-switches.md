# ADR-SECURITY-20261201-exempt-read-only-post-endpoints-and-govern-mcp-agent-grants-and-kill-switches: Exempt Read-Only POST Endpoints and Govern MCP Agent Grants and Kill Switches

- **Status:** Accepted
- **Date:** 2026-12-01
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-SYS-053, PRD-SYS-192

---

## 1. Context & Problem Statement

Under `ADR-2633`, the Intelligence MCP endpoint (`POST /api/v1/ai/mcp`) exposes governed read-only clinical kernel tools as `agent:mcp` intersected with the signed-in caller's grants (`K-AI-3`, `K-AI-6`), while `POST /api/v1/ai/intent/route` performs deterministic, non-mutating command-palette pattern routing. Three security and governance gaps prevented these read-only surfaces from operating safely as designed:

1. **Unseeded and Ungoverned `agent:mcp` Grants:** `GrantNodeVisibility` (`K-AUTH-4`) fails closed when an acting automation agent holds zero grants in the tenant, yet `DevelopmentDemoData` and `TrialOnboardingService` omitted a baseline read grant for `agent:mcp`, and `KernelTrustEndpoints.TryParseActor` rejected `AutomationAgent` targets or threw `ArgumentException` on `agent:mcp`.
2. **Blanket HTTP `POST` Write Blocks:** `AuditorWriteGuardMiddleware`, `ExpiredSubscriptionWriteGuardMiddleware` (`ADR-2604`), and `SubscriptionScopingGuardMiddleware` (`ADR-2605`) treated every HTTP `POST` route as a state-mutating write, blocking auditors (`403 FORBIDDEN_AUDITOR_READ_ONLY`) and expired-subscription workspaces (`403 K.Subscription.Expired`) from invoking read-only `POST` endpoints (`/api/v1/ai/mcp` and `/api/v1/ai/intent/route`).
3. **MCP Kill-Switch and Call-Log Gap:** `IntelligenceMcp.CallToolAsync` bypassed per-tenant `IAgentLedger.ControlsAsync` kill switches (`*` and `mcp`, `ADR-2630`) and discarded `AgentToolSession.Calls` without emitting payload-free accountability logs.

## 2. Decision Drivers & Constraints

- **Least-Privilege Requester-Bound Visibility (`K-AI-3`, `K-AI-6`, `K-AUTH-4`, `ADR-2633`):** `agent:mcp` must hold only read-capable authority (`simulation.run` without `enrollment.unblind` by default) and must never receive `with_grant_option` or executable (`Execute`/`Approve`) command capabilities or roles (`K-AI-1`).
- **Explicit Read-Only `POST` Opt-In (`PRD-SYS-053`, `PRD-SYS-192`, `ADR-2604`):** Write-guard exemptions must require explicit endpoint metadata (`AllowReadOnlyPostMetadata` via `.AllowReadOnlyPost()`) scoped strictly to HTTP `POST`, keeping `PUT`, `PATCH`, `DELETE`, and unmarked `POST` routes blocked for auditors and expired-subscription tenants.
- **Tenant Kill-Switch Parity & No-Write Tool Boundary (`ADR-2630`, `ADR-2633`):** `IntelligenceMcp` must honor `*` and `mcp` kill switches (`M.Intelligence.Agent.Disabled`) and log tool invocations without clinical payloads or arguments while keeping `Tools/` and `Mcp/` free of `IKernelCommandSender` or proposal-writer references.

## 3. Options Considered

### Option 1: Explicit `AllowReadOnlyPostMetadata`, Governed `AutomationAgent` Grants, and MCP Kill-Switch / Structured Logging (Selected)

- **Overview:**
  - Seed an idempotent tenant-wide `simulation.run` grant (`withGrantOption: false`, no `enrollment.unblind`) for `Actor.AutomationAgent("mcp")` in `DevelopmentDemoData` and `TrialOnboardingService`, safely parse `AutomationAgent` targets in `KernelTrustEndpoints.TryParseActor` without throwing `ArgumentException`, and reject `with_grant_option` or `ProposalCapabilities.IsExecutable` capabilities/roles on `AutomationAgent` grants and delegations with `422 K.Authority.GrantTargetInvalid`.
  - Introduce `AllowReadOnlyPostMetadata` and `.AllowReadOnlyPost()` in `Cadence.Security.DependencyInjection`, exempting only `POST` requests carrying that metadata in `AuditorWriteGuardMiddleware`, `ExpiredSubscriptionWriteGuardMiddleware`, and `SubscriptionScopingGuardMiddleware`, and attach `.AllowReadOnlyPost()` to `MapIntelligenceMcp` and `MapIntentEndpoints`.
  - Enforce `IAgentLedger.ControlsAsync` kill switches for `*` and `mcp` in `IntelligenceMcp.CallToolAsync` and emit payload-free `[LoggerMessage]` entries from `AgentToolSession.InvokeAsync`.
- **Pros:**
  - Restores caller-bounded MCP visibility for seeded and onboarded tenants while keeping blinded evidence masked unless both `agent:mcp` and the requester hold `enrollment.unblind`.
  - Admits auditors and read-only expired-subscription workspaces to non-mutating `POST` routes without relaxing `PUT`, `PATCH`, `DELETE`, or mutating `POST` enforcement.
  - Enforces tenant kill switches and structured accountability logs while preserving `IntelligenceToolBoundaryTests`.
- **Cons:**
  - Existing unseeded tenants remain fail-closed on MCP reads until an administrator issues a read grant to `agent:mcp` via `POST /api/v1/kernel/grants`.

### Option 2: Path-Prefix Allowlists in Write Guards and Implicit `agent:mcp` Bypass in `GrantNodeVisibility`

- **Overview:** Hardcode `/api/v1/ai/mcp` and `/api/v1/ai/intent/route` inside `Cadence.Security` middlewares and bypass `agent:mcp` grant resolution inside `GrantNodeVisibility`.
- **Pros:**
  - Requires no tenant seed updates.
- **Cons:**
  - Violates `K-AUTH-4` and `K-AI-6` by preventing tenant administrators from scoping, revoking, or separately governing `enrollment.unblind` on `agent:mcp`, and couples `Cadence.Security` to module route strings.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 preserves bitemporal kernel grant governance (`K-AUTH-4`, `K-AI-6`), keeps write-guard exemptions explicit and method-scoped on endpoint metadata (`AllowReadOnlyPostMetadata`), and brings `POST /api/v1/ai/mcp` into full kill-switch and call-log alignment with `ADR-2630` and `ADR-2633`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Outside MCP clients and command-palette routing work for auditors and expired-subscription tenants up to caller visibility, blinded records remain masked by default, malformed or executable `AutomationAgent` grant requests fail deterministically with `422 K.Authority.GrantTargetInvalid`, and tenant kill switches (`*` or `mcp`) immediately halt MCP tool execution.
- **Negative Impact / Technical Debt:** Future non-mutating `POST` endpoints must explicitly declare `.AllowReadOnlyPost()`.
- **Mitigation Strategy:** Verified by `IntelligenceMcpTests`, `KernelApiHostTests`, `CommercialAndOnboardingUnitTests`, `ExpiredSubscriptionStandaloneServicesTests`, `RouteAuthorizationTests`, and `IntelligenceToolBoundaryTests`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/security`, `packages/kernel`, `apps/intelligence`, `apps/kernel-api`, `docs/adr/security/`.
- **Verification Plan:** Build `Cadence.sln` with warnings-as-errors, run `Cadence.UnitTests`, `Cadence.ArchitectureTests`, and `Cadence.Kernel.ConsumerTests`, and validate all `cadence check` quality sentinels (`adrs`, `openapi`, `markdown`, `readmes`, `permission-matrix`, `security`, `deid`, `rtm`).
