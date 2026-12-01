# ADR-2338: System-Wide Hexagonal Architecture and Pytest-Archon Enforcement

- **ID:** ADR-2338
- **Date:** 2026-08-04
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** ADR-2233
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** Process

> [!NOTE]
> **Superseded on 2026-12-01.** .NET layering and architecture sentinels replace Python and Pytest-Archon architecture enforcement. Current authority is recorded in [ADR-2233](2026-09-02-migration-to-dotnet-10-architecture-and-standards.md).

Also known as: ADR-2156 (former number)

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Historically, our core microservices (specifically the Clinical Trial Metadata System [CTMS] and Execution engines) suffered from tight coupling where database ORM entities and database operations leaked into API routers and domain logic controllers. This leak of infrastructure details into pure clinical logic made the design fragile, raised regression risks, and increased friction when writing isolated unit tests. To satisfy system baseline requirements (such as standard compliance audit checks and security, traced under PRD-SYS-001) and promote clean separation of GxP boundaries, we need a standard decoupled architecture.

## 2. Decision Drivers & Constraints

- **Decoupled System Boundaries:** Domain business logic must remain independent of external technologies (e.g., SQLAlchemy/SQLModel or FastAPI).
- **Prevention of Architectural Regression:** We require an automated, build-time mechanism to prevent accidental import of framework or adapter libraries into core domain/application packages.
- **Standardized Exception Translation:** Database-specific exceptions must be caught and cleanly mapped to standard domain errors before crossing boundaries, satisfying PRD-SYS-001.

## 3. Options Considered

### Option 1: **Option A (Selected):** Implement Hexagonal (Ports and Adapters) Architecture and enforce import boundary rules via build-time `pytest-archon` testing.

- **Overview:** **Option A (Selected):** Implement Hexagonal (Ports and Adapters) Architecture and enforce import boundary rules via build-time `pytest-archon` testing.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: **Option B:** Maintain legacy layered structures without automated import checking, relying purely on manual code reviews.

- **Overview:** **Option B:** Maintain legacy layered structures without automated import checking, relying purely on manual code reviews.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** **Option A** because it formally separates the clinical engine's pure logic (**Domain**) from orchestration workflow logic (**Application**) and infrastructure technologies (**Adapter**), which complies with the operational verification rules of PRD-SYS-001.
- **Justification:** Selected as primary architectural approach.

Key implementations:

- Establishment of `packages/hexagonal` containing foundational types (e.g., `RepositoryPort`, `UseCasePort`), domain exceptions, and a `@map_database_exceptions` translator.
- Separation of `apps/ctms/` and `apps/execution/` into explicit `domain/`, `application/`, and `adapters/` packages.
- Enforcement of import rules using `pytest-archon` to programmatically assert boundary logic during unit tests, ensuring violations fail the build automatically.

## 5. Consequences & Trade-offs

- **Positive:** Clear operational boundaries, simplified testing with isolated unit mocks, and complete protection against framework lock-in or future regression under PRD-SYS-001.
- **Negative:** Introduces additional interface/abstraction layers (ports and adapters) which slightly increases the number of files and initial boilerplate code.

## 6. Implementation & Verification

- Target packages and files created and modified: `packages/hexagonal`, `apps/ctms/`, `apps/execution/`.
- Validation and Verification: `tests/test_hexagonal_architecture.py` enforces isolation constraints. GxP synchronization executed and confirmed via `uv run python scripts/sync_gxp.py` showing all tests successfully passing.
