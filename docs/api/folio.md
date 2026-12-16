# folio API

Generated from `docs/openapi/folio_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/folio/coding/synonyms` | FolioGetActiveSynonyms |  |
| `POST` | `/api/v1/folio/coding/synonyms/import` | FolioImportSynonyms |  |
| `GET` | `/api/v1/folio/coding/synonyms/jobs` | FolioGetSynonymImportJobs |  |
| `POST` | `/api/v1/folio/coding/synonyms/validate` | FolioValidateSynonyms |  |
| `DELETE` | `/api/v1/folio/coding/synonyms/{id}` | FolioDeactivateSynonym |  |
| `GET` | `/api/v1/folio/esource` | FolioListESource |  |
| `POST` | `/api/v1/folio/esource` | FolioAttestESource |  |
| `GET` | `/api/v1/folio/subjects` | FolioListEnrollments |  |
| `POST` | `/api/v1/folio/subjects/screen` | FolioScreenSubject |  |
| `POST` | `/api/v1/folio/subjects/status` | FolioTransitionSubjectStatus |  |
