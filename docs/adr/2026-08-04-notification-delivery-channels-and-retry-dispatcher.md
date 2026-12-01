# ADR-2334: Notification Delivery Channels and Retry Dispatcher

- **ID:** ADR-2334
- **Date:** 2026-08-04
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** 2026-08-04-notification-delivery-channels-and-retry-dispatcher.md
- **Scope:** Cross-Cutting
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 4

> [!NOTE]
> **Amended (2026-12-01).** The [dated amendment](#amendment-2026-12-01) defines how to apply this decision.

Also known as: ADR-054 (former number)

- **Authors:** @fpderutier
- **Deciders:** @fpderutier

---

## 1. Context & Problem Statement

The Cadence Clinical platform requires reliable asynchronous delivery of notifications across multiple independent channels: in-app, email, and webhooks. Storing notifications without processing delivery state blocks integration and visibility. Additionally, failed deliveries should be retried following a bounded exponential backoff policy without blocking other notifications, while maintaining full GxP-compliant audit trails and diagnostic tracking.

This decision implements requirements under Trace-8.

## 2. Decision Drivers & Constraints

- **Driver 1:** Reliability and fault isolation across different delivery channels (in-app, email, and webhooks).
- **Driver 2:** Bounded exponential backoff and diagnostics tracking for transient failure recovery.
- **Driver 3:** Clean integration with the standalone Notifications microservice lifecycle.
- **Driver 4:** Compliance with §2.2 FDA 21 CFR Part 11 auditing and role-based visibility.

## 3. Options Considered

### Option 1: Synchronous Delivery on Creation

- **Overview:** Send email, webhook, and in-app updates directly during the HTTP request thread in POST `/api/v1/notifications`.
- _**Pros:**_
  - ✅ Simplest implementation, no database updates or dispatcher worker needed.
- _**Cons:**_
  - ❌ Webhook timeouts or SMTP latency directly block or fail user creation requests.
  - ❌ No automatic retries or error persistence.

### Option 2: Asynchronous Dispatcher with Channel-Level Persistence

- **Overview:** Store individual delivery attempts/tasks in a separate relational table `notification_deliveries`. A background async worker handles independent dispatching, retries, and backoff scheduling.
- _**Pros:**_
  - ✅ High reliability and absolute separation of concerns.
  - ✅ Failed webhooks or slow SMTP servers do not impact core performance.
  - ✅ Precise retry scheduling and error/diagnostic logging.
- _**Cons:**_
  - ❌ Slight increase in architectural/schema complexity.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** An independent, asynchronous delivery mechanism is essential for enterprise-grade clinical environments. It allows fine-grained audit control, decoupled retry attempts, and prevents external service outages from affecting core workflows.

## 5. Consequences & Trade-offs

- **Positive Impact:** Fine-grained monitoring, robust fault tolerance, and independent retry schedules per channel.
- **Negative Impact / Technical Debt:** Additional table and a background loop task running on the server lifespan.
- **Mitigation Strategy:** Leverage `aiosmtplib` and `httpx` async clients inside structured tasks, and automatically create the tables via SQLAlchemy upon startup.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/notifications`
- **Verification Plan:** Unit tests with mocked external SMTP and webhook HTTP connections to verify success, failures, retries, and bounded backoff.

## Amendment (2026-12-01)

Keep asynchronous notification delivery, retry and idempotency as Workspace capabilities. Use a durable outbox with authorized data and stable clinical references.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.
