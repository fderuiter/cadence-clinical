# kernel_observations API

Generated from `docs/openapi/kernel_observations_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `POST` | `/api/v1/kernel/assertions/{assertionRef}/retraction` | KernelRetractAssertion | Retracts a verification, review, answer or query assertion with the signed reason for change (assertion.retract). |
| `GET` | `/api/v1/kernel/encounters/{encounterRef}/observations` | KernelListEncounterObservations | Lists observations associated with a persisted clinical encounter, filtered by caller visibility and blinding. |
| `POST` | `/api/v1/kernel/enrollments/screen` | KernelScreenEnrollment | Registers a pseudonymous participant when needed and starts a screening enrollment at a study site (participant.screen). |
| `POST` | `/api/v1/kernel/enrollments/{enrollmentId}/status` | KernelChangeEnrollmentStatus | Transitions an enrollment along EnrollmentTransitions and assigns a gap-free enrollment number on Enrolled (enrollment.change_status). |
| `POST` | `/api/v1/kernel/enrollments/{enrollmentId}/withdraw` | KernelWithdrawParticipant | Withdraws a participant from an active enrollment with a signed attestation (participant.withdraw). |
| `POST` | `/api/v1/kernel/observations` | KernelRecordObservation | Records an observation for the participant of an enrollment (observation.record). |
| `POST` | `/api/v1/kernel/observations/groups` | KernelRecordObservationGroup | Atomically records a valueless observation group and its typed child members or nested groups (observation.record). |
| `GET` | `/api/v1/kernel/observations/{observationRef}` | KernelGetObservation | An observation with its revisions, the locks covering it, the assertions about it and its kernel audit entries. |
| `POST` | `/api/v1/kernel/observations/{observationRef}/corrections` | KernelCorrectObservation | Corrects an observation's value with the signed reason for change (observation.correct). |
| `GET` | `/api/v1/kernel/observations/{observationRef}/history` | KernelGetObservationHistory | Returns the predecessor-only revision history of an observation, optionally anchored at revision N via @N or asOfRevision. |
| `GET` | `/api/v1/kernel/observations/{observationRef}/members` | KernelListObservationGroupMembers | Lists the descendant members and nested child groups of an observation group. |
| `POST` | `/api/v1/kernel/observations/{observationRef}/reviews` | KernelReviewObservation | Records medical or source data review of the current revision of an observation with the signed reason for change (observation.review). |
| `POST` | `/api/v1/kernel/observations/{observationRef}/verifications` | KernelVerifyObservation | Verifies the current revision of an observation against source with the signed reason for change (observation.verify). |
