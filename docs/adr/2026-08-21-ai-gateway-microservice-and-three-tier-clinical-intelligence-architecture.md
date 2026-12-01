# ADR-2191: AI Gateway Microservice and Three-Tier Clinical Intelligence Architecture

- **ID:** ADR-2191
- **Date:** 2026-08-21
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Workspace
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** Process

> [!NOTE]
> **Superseded on 2026-12-01.** Workspace hosts governed proposal workflows. The target topology has no standalone AI gateway service. Current authority is recorded in [ADR-PLATFORM-20261201-product-taxonomy-and-branding](platform/2026-12-01-product-taxonomy-and-branding.md).

> [!NOTE]
> Partly superseded by [ADR-2610](2026-10-15-scaffold-services-become-modules-merge-or-are-deleted.md): the AI gateway runs as an in-process module in the composition host instead of a microservice (#5374). The feature decisions below stand, except
> where [ADR-2630](2026-10-20-ai-agents-act-through-proposals-in-one-governed-runtime.md) replaces them: the gateway's
> hosting and its `DRAFT_AI` record state give way to the Intelligence module and kernel Proposals.

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

As Cadence Clinical Research Software incorporates artificial intelligence across upstream clinical metadata management (MDR) and downstream electronic data capture (EDC), integrating third-party AI models introduces significant architectural risks: model obsolescence, unpredictable token costs, privacy non-compliance (HIPAA/GDPR PHI exposure), and GxP non-conformance (FDA 21 CFR Part 11). Direct, unmediated calls from clinical microservices (`apps/execution`, `apps/designer`, `apps/safety`) to cloud model providers violate microservice isolation boundaries, prevent centralized auditing, and risk accidental transmission of Protected Health Information (PHI). A unified, compliant, and cost-controlled AI architecture is required to satisfy **PRD-SYS-051**.

## 2. Decision Drivers & Constraints

- **Strict Privacy Air-Gap (HIPAA / GDPR / GxP)**: No unmasked PHI/PII may ever leave the VPC to external third-party cloud LLMs. Outbound prompts must be de-identified in-flight, and inbound completions must be unmasked seamlessly in memory.
- **Cost Predictability & Model Agnosticism**: Microservices must not bind to specific proprietary APIs (OpenAI, Anthropic). A unified 3-tier routing strategy (Tier 1: Local SLMs/Embeddings, Tier 2: Fast/Cost-Effective LLMs, Tier 3: Frontier Reasoning Models) must be managed centrally.
- **GxP 21 CFR Part 11 Auditability & HITL Governance**: AI cannot execute regulated clinical actions autonomously. All AI outputs must enter a `DRAFT_AI` state with model and prompt attribution and require human review and cryptographic electronic signature.
- **Microservice Decoupling & 100ms SLA**: Inter-service communication must use HMAC-authenticated REST endpoints adhering to the platform's hexagonal architecture.

## 3. Options Considered

### Option 1: **Option A (Selected): Dedicated `apps/ai_gateway` Microservice with Embedded Hexagonal LiteLLM Adapter and In-Flight `packages/deid` Air-Gap**: A standalone FastAPI microservice that encapsulates model routing, rate limiting, and prompt execution behind HMAC-authenticated endpoints. Inbound prompts are scrubbed in memory via `packages/deid`, holding surrogate token maps ephemerally during the request lifecycle. Standardized `AIAssistedRecordMixin` guarantees dual-attribution 21 CFR Part 11 audit records.

- **Overview:** **Option A (Selected): Dedicated `apps/ai_gateway` Microservice with Embedded Hexagonal LiteLLM Adapter and In-Flight `packages/deid` Air-Gap**: A standalone FastAPI microservice that encapsulates model routing, rate limiting, and prompt execution behind HMAC-authenticated endpoints. Inbound prompts are scrubbed in memory via `packages/deid`, holding surrogate token maps ephemerally during the request lifecycle. Standardized `AIAssistedRecordMixin` guarantees dual-attribution 21 CFR Part 11 audit records.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: **Option B: Embedded AI Router in API Gateway (`apps/gateway`)**: Integrating LLM calls and vector embeddings directly inside the OIDC reverse proxy.

- **Overview:** **Option B: Embedded AI Router in API Gateway (`apps/gateway`)**: Integrating LLM calls and vector embeddings directly inside the OIDC reverse proxy.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 3: **Option C: Shared Library Package Imported by Each Service**: Each microservice manages its own model credentials and LLM SDK calls.

- **Overview:** **Option C: Shared Library Package Imported by Each Service**: Each microservice manages its own model credentials and LLM SDK calls.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** **Option A**.
- **Justification:** Selected as primary architectural approach.
  A dedicated `apps/ai_gateway` microservice strictly adheres to Cadence architectural standards, isolates resource-heavy AI dependencies (tokenizers, ONNX runtimes, vector math), provides independent horizontal scaling for local GPU/CPU compute, and ensures a single point of enforcement for privacy de-identification and GxP audit logging.

## 5. Consequences & Trade-offs

- **Positive**: Full model provider independence; swapping models requires updating one gateway configuration without touching core clinical services.
- **Positive**: Zero PHI persistence on disk during external LLM inference due to ephemeral in-memory surrogate unmasking.
- **Positive**: Absolute FDA 21 CFR Part 11 audit compliance with dual attribution (`DRAFT_AI` -> `APPROVED_USER` via cryptographic e-signature).
- **Positive**: Cost optimization through strict tier routing (Tier 1 local embeddings for medical coding, Tier 2 fast models for RAG/OCR, Tier 3 frontier models for protocol digitization).
- **Negative**: Requires maintaining an additional microservice (`apps/ai_gateway`) and internal REST client contracts across calling apps.

## 6. Implementation & Verification

- Scaffold `apps/ai_gateway` with `AIEnginePort` and `LiteLLMAdapter`.
- Extend `packages/database/audit.py` and `packages/compliance` with `AIAssistedRecordMixin` and `AIGenerationManifest`.
- Wire `packages/deid` into `apps/ai_gateway` request lifespan middleware.
- Implement UI primitives (`<AiActionButton>`, `<AiSuggestionDrawer>`) in `packages/ui`.
- Verification through automated unit, integration, and GxP traceability tests under `apps/ai_gateway/tests/` and `packages/compliance/tests/`.
