# assure API

Generated from `docs/openapi/assure_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/assure/binders/{binderId}/proofs` | AssureGetBinderProofs |  |
| `GET` | `/api/v1/assure/capas` | AssureListCapas |  |
| `POST` | `/api/v1/assure/capas` | AssureOpenCapa |  |
| `POST` | `/api/v1/assure/capas/{capaId}/close` | AssureCloseCapa |  |
| `GET` | `/api/v1/assure/ctq` | AssureListCtq |  |
| `POST` | `/api/v1/assure/ctq` | AssureRegisterCtq |  |
| `POST` | `/api/v1/assure/inspection-binder` | AssureAssembleInspectionBinder |  |
| `GET` | `/api/v1/assure/inspection-binders` | AssureListInspectionBinders |  |
| `GET` | `/api/v1/assure/inspection-binders/{binderId}` | AssureGetInspectionBinder |  |
| `GET` | `/api/v1/assure/inspection-binders/{binderId}/download` | AssureDownloadInspectionBinder |  |
| `GET` | `/api/v1/assure/inspection-binders/{binderId}/proofs` | AssureGetInspectionBinderProofs |  |
| `GET` | `/api/v1/assure/inspection-binders/{binderId}/verify` | AssureVerifyInspectionBinder |  |
| `GET` | `/api/v1/assure/kri/evaluations` | AssureListKriSignalEvaluations |  |
| `POST` | `/api/v1/assure/kri/evaluations` | AssureEvaluateKriSignals |  |
| `GET` | `/api/v1/assure/kri/evaluations/{evaluationId}/reviews` | AssureListKriSignalReviews |  |
| `POST` | `/api/v1/assure/kri/evaluations/{evaluationId}/reviews` | AssureRecordKriSignalReview |  |
| `GET` | `/api/v1/assure/kri/mappings` | AssureListKriMeasureMappings |  |
| `POST` | `/api/v1/assure/kri/mappings` | AssureCreateKriMeasureMapping |  |
| `GET` | `/api/v1/assure/kri/policies` | AssureListKriPolicies |  |
| `POST` | `/api/v1/assure/kri/policies` | AssureCreateKriPolicy |  |
| `POST` | `/api/v1/assure/lock` | AssureLockStudy |  |
| `POST` | `/api/v1/assure/lock-readiness` | AssureEvaluateLockReadiness |  |
| `GET` | `/api/v1/assure/release-dispositions` | AssureListReleaseDispositions |  |
| `POST` | `/api/v1/assure/release-dispositions` | AssureRecordReleaseDisposition |  |
