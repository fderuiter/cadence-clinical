# lens API

Generated from `docs/openapi/lens_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `POST` | `/api/v1/lens/central-labs/flags` | LensFlagLabObservation |  |
| `POST` | `/api/v1/lens/imaging/reviews` | LensRecordImagingReview |  |
| `GET` | `/api/v1/lens/labs/batch-status` | LensLabImportJobs |  |
| `GET` | `/api/v1/lens/labs/batch-status/{id}` | LensLabImportJob |  |
| `POST` | `/api/v1/lens/labs/convert-unit` | LensConvertLabUnit |  |
| `POST` | `/api/v1/lens/labs/import/commit` | LensLabImportCommit |  |
| `POST` | `/api/v1/lens/labs/import/dry-run` | LensLabImportPreview |  |
| `GET` | `/api/v1/lens/labs/loinc-catalog` | LensLoincCatalog |  |
| `POST` | `/api/v1/lens/labs/toxicity/evaluate` | LensEvaluateLabToxicity |  |
| `GET` | `/api/v1/lens/labs/toxicity/review-queue` | LensListStagedAeReviewQueue |  |
| `POST` | `/api/v1/lens/labs/toxicity/review/{review_id}/action` | LensActionStagedAeReview |  |
| `GET` | `/api/v1/lens/reference-ranges` | LensListReferenceRanges |  |
| `POST` | `/api/v1/lens/reference-ranges` | LensCreateReferenceRange |  |
| `GET` | `/api/v1/lens/reference-ranges/{id}` | LensGetReferenceRange |  |
| `PUT` | `/api/v1/lens/reference-ranges/{id}` | LensReviseReferenceRange |  |
| `DELETE` | `/api/v1/lens/reference-ranges/{id}` | LensDeleteReferenceRange |  |
| `POST` | `/api/v1/lens/reference-ranges/{id}/deactivate` | LensDeactivateReferenceRange |  |
| `POST` | `/api/v1/lens/telemetry` | LensRecordTelemetry |  |
