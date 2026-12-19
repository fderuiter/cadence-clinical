# kernel_identity API

Generated from `docs/openapi/kernel_identity_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/kernel/identifier-types` | KernelListIdentifierTypes | Lists active configurable patient identifier types for the caller's tenant. |
| `POST` | `/api/v1/kernel/identifier-types` | KernelConfigureIdentifierType | Configures or updates a tenant-scoped patient identifier type validation and uniqueness policy (identifier_type.configure). |
| `POST` | `/api/v1/kernel/identity-vault/links` | KernelLinkParticipantToPerson | Links a study participant to a person across studies within approved jurisdictional residency (identity.link.cross_study). |
| `POST` | `/api/v1/kernel/identity-vault/participants/{participantId}/erase` | KernelEraseSiteLocalIdentity | Crypto-shreds a participant's site-local identifier after verifying fail-closed legal-hold clearance (identity.erase.site_local). |
| `POST` | `/api/v1/kernel/identity-vault/persons/{personId}/erase` | KernelErasePersonIdentity | Crypto-shreds a person's direct identifiers after verifying fail-closed legal-hold clearance (identity.erase.person). |
| `POST` | `/api/v1/kernel/identity-vault/persons/{personId}/links/reveal` | KernelRevealPersonLinks | Audits and reveals a person's cross-study linked participants, rejecting replayed idempotency keys (identity.reveal.links). |
| `GET` | `/api/v1/kernel/identity-vault/residency` | KernelGetIdentityResidency | Evaluates whether the caller's tenant data residency matches this deployment's active IdentityVault region. |
| `POST` | `/api/v1/kernel/patients` | KernelRegisterPatient | Registers a new patient with vault-sealed direct identifiers and blind-indexed search tokens (patient.register). |
| `POST` | `/api/v1/kernel/patients/consolidate` | KernelConsolidateDuplicatePatients | Consolidates a duplicate patient record into a surviving patient record while preserving moved-record provenance (patient.consolidate). |
| `GET` | `/api/v1/kernel/patients/search` | KernelSearchPatients | Searches active patients by blind-indexed name tokens or identifier values with INodeVisibility filtering before counting/pagination and returns pseudonymous candidates (patient.search). |
| `POST` | `/api/v1/kernel/patients/{participantId}/identifiers/{identifierId}/withdraw` | KernelWithdrawPatientIdentifier | Withdraws (voids) an active patient identifier with an audited reason, releasing its uniqueness slot (patient.identifier.withdraw). |
| `PUT` | `/api/v1/kernel/patients/{participantId}/preferred-identifier` | KernelSetPreferredPatientIdentifier | Promotes one active patient identifier to preferred while demoting any prior preferred identifier (patient.identifier.manage). |
| `POST` | `/api/v1/kernel/patients/{participantId}/reveal` | KernelRevealPatientIdentity | Audits and reveals a single patient's direct display name and active identifier values (identity.person.reveal). |
| `POST` | `/api/v1/kernel/privacy/dispositions` | KernelCreatePrivacyDisposition | Creates a tenant-scoped DSAR privacy disposition workflow record (privacy.disposition.manage). |
| `GET` | `/api/v1/kernel/privacy/dispositions/{dispositionId}` | KernelGetPrivacyDisposition | Retrieves a tenant-scoped DSAR privacy disposition record and its immutable verification receipt. |
| `POST` | `/api/v1/kernel/privacy/dispositions/{dispositionId}/complete` | KernelCompletePrivacyDisposition | Completes or refuses a DSAR privacy disposition with fail-closed legal-hold enforcement and a SHA-256 verification receipt (privacy.disposition.approve). |
| `GET` | `/api/v1/kernel/privacy/inventory` | KernelListPersonalFieldInventory | Lists tenant-scoped GDPR/HIPAA personal-field inventory entries. |
| `POST` | `/api/v1/kernel/privacy/inventory` | KernelRegisterPersonalFieldInventory | Registers or updates a tenant-scoped GDPR/HIPAA personal-field inventory entry (privacy.inventory.manage). |
