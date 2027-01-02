# atlas API

Generated from `docs/openapi/atlas_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `POST` | `/api/v1/atlas/delegation/grant` |  |  |
| `POST` | `/api/v1/atlas/delegation/revoke` |  |  |
| `GET` | `/api/v1/atlas/delegation/studies/{studyKey}/sites/{siteKey}` |  |  |
| `POST` | `/api/v1/atlas/documents` |  |  |
| `GET` | `/api/v1/atlas/documents/studies/{studyKey}` |  |  |
| `GET` | `/api/v1/atlas/documents/studies/{studyKey}/completeness` | AtlasGetDocumentCompleteness |  |
| `GET` | `/api/v1/atlas/documents/{documentId}` |  |  |
| `GET` | `/api/v1/atlas/documents/{documentId}/content` | AtlasDownloadDocumentContent |  |
| `POST` | `/api/v1/atlas/documents/{documentId}/sign-off` | AtlasSignOffDocument |  |
| `GET` | `/api/v1/atlas/documents/{documentId}/signature-evidence` | AtlasGetDocumentSignatureEvidence |  |
| `GET` | `/api/v1/atlas/monitoring/studies/{studyKey}/visits` |  |  |
| `POST` | `/api/v1/atlas/monitoring/visits` |  |  |
| `POST` | `/api/v1/atlas/monitoring/visits/{visitId}/report` |  |  |
| `POST` | `/api/v1/atlas/sites/{siteId}/activate` | AtlasActivateSite |  |
| `GET` | `/api/v1/atlas/sites/{siteId}/compliance-status` | AtlasGetSiteComplianceStatus |  |
| `POST` | `/api/v1/atlas/startup/greenlight` | AtlasEvaluateSiteGreenlight |  |
| `POST` | `/api/v1/atlas/startup/greenlight/certify` | AtlasCertifySiteGreenlight |  |
| `GET` | `/api/v1/atlas/startup/studies/{studyKey}/sites/{siteKey}/greenlight` |  |  |
| `POST` | `/api/v1/atlas/webhooks/etmf` | AtlasEtmfCompletenessWebhook |  |
| `POST` | `/api/v1/atlas/webhooks/etmf/batch` | AtlasEtmfCompletenessBatchWebhook |  |
