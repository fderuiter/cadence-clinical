# beacon API

Generated from `docs/openapi/beacon_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `POST` | `/api/v1/beacon/amendments/reconsent` | BeaconAmendmentReconsent |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/consent-disclosures/audit` | BeaconQueryConsentDisclosureAudit |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/consent-disclosures/evaluate` | BeaconEvaluateConsentDisclosure |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/epro/defeated` |  |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/epro/quarantined` |  |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/epro/submissions` |  |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/consent/liveness-fallback` |  |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/eligibility` |  |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/reconsent` |  |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/participants/{participantKey}/revoke-eligibility` |  |  |
| `GET` | `/api/v1/beacon/studies/{studyKey}/templates` |  |  |
| `POST` | `/api/v1/beacon/studies/{studyKey}/templates` |  |  |
| `GET` | `/api/v1/beacon/subjects` | BeaconListSubjects |  |
| `POST` | `/api/v1/beacon/subjects` | BeaconCreateSubject |  |
| `GET` | `/api/v1/beacon/subjects/counts` | BeaconGetSubjectCounts |  |
| `GET` | `/api/v1/beacon/subjects/{subjectId}` | BeaconGetSubjectDetail |  |
| `POST` | `/api/v1/beacon/subjects/{subjectId}/consent` | BeaconRecordConsentLegacy |  |
| `POST` | `/api/v1/beacon/subjects/{subjectId}/consents` | BeaconRecordConsent |  |
| `PUT` | `/api/v1/beacon/subjects/{subjectId}/demographics` | BeaconUpdateDemographics |  |
| `DELETE` | `/api/v1/beacon/subjects/{subjectId}/demographics` | BeaconDeleteDemographics |  |
| `POST` | `/api/v1/beacon/subjects/{subjectId}/demographics/reveal` | BeaconRevealDemographics |  |
| `PATCH` | `/api/v1/beacon/subjects/{subjectId}/site` | BeaconAssignSubjectSite |  |
| `PATCH` | `/api/v1/beacon/subjects/{subjectId}/state` | BeaconUpdateSubjectState |  |
