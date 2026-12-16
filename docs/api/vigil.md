# vigil API

Generated from `docs/openapi/vigil_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/vigil/cec/dossiers/{id}` | VigilGetCecDossierDirect |  |
| `POST` | `/api/v1/vigil/cec/dossiers/{id}/chair-adjudicate` | VigilChairAdjudicateDossierDirect |  |
| `POST` | `/api/v1/vigil/icsr/render` | VigilRenderIcsrReport |  |
| `POST` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec/dossiers` | VigilRegisterCecDossier |  |
| `GET` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec/dossiers/{dossierId}` | VigilGetCecDossier |  |
| `POST` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/cec/dossiers/{dossierId}/chair-adjudicate` | VigilChairAdjudicateDossier |  |
| `POST` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/safety-cases` | VigilRegisterSafetyCase |  |
| `GET` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/safety-cases/{caseId}` | VigilGetSafetyCase |  |
| `POST` | `/api/v1/vigil/studies/{studyKey}/sites/{siteKey}/safety-cases/{caseId}/reconciliation` | VigilReconcileSae |  |
