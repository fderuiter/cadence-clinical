# ADR-2264: Pydantic v2 for Domain Models

- **ID:** ADR-2264
- **Date:** 2023-01-03
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** ADR-2443
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** The Python-specific runtime and its associated tooling were retired with the .NET 10 baseline. See [ADR-2443](2026-09-25-decommission-legacy-python-services-and-default-dotnet10-runtime.md).

## Status

Superseded.

## Context

The platform manages highly sensitive clinical metadata that transitions across multiple system boundaries, specifically translating upstream CDISC USDM schemas to downstream eCRF structures. We need a reliable mechanism to strictly type, parse, and validate data structures within the Python runtime to prevent silent failures and ensure domain model integrity.

## Decision

We decided to mandate the use of Pydantic v2 for all domain models, CDISC schemas, and data validation layers (leveraging the official CDISC USDM standard package as an external dependency). This enforces strict type-checking and automated runtime validation across the entire Cadence Clinical monorepo.

## Alternatives Considered

- **Standard Library Dataclasses:** Native to Python but lack powerful built-in validation, recursive type-checking, and out-of-the-box JSON serialization tailored for API endpoints.
- **Marshmallow:** An excellent validation library, but Pydantic provides significantly tighter integration with modern type hints, FastAPI, and IDE tooling.

## Trade-offs

- **Positive:** Pydantic v2 offers exceptional parsing performance (via Rust core), strict schema enforcement, and seamless integration with the FastAPI framework. It ensures that any malformed data is caught immediately at the service boundary.
- **Negative:** Strict validation can reject loosely formatted payloads from legacy systems. Refactoring models and handling complex nested validation logic can occasionally introduce developer friction.
