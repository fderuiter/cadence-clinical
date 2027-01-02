import { unwrapResponse } from "../client";
import type {
  KernelAssertionRetraction,
  KernelAssertionState,
  KernelEncounterObservations,
  KernelObservation,
  KernelObservationCorrection,
  KernelObservationGroupMembers,
  KernelObservationHistory,
  KernelObservationReview,
  KernelObservationState,
  KernelObservationVerification,
} from "./observations";
import { kernelClient, mutationHeaders, unversioned } from "./shared";

export function executeGetObservation(
  observationRef: string
): Promise<KernelObservation> {
  return unwrapResponse(
    kernelClient.GET("/api/v1/kernel/observations/{observationRef}", {
      params: { path: { observationRef: observationRef.trim() } },
    })
  );
}

export function executeGetObservationHistory(
  observationRef: string,
  asOfRevision?: number
): Promise<KernelObservationHistory> {
  return unwrapResponse(
    kernelClient.GET("/api/v1/kernel/observations/{observationRef}/history", {
      params: {
        path: { observationRef: observationRef.trim() },
        query: asOfRevision !== undefined ? { asOfRevision } : undefined,
      },
    })
  );
}

export function executeGetObservationGroupMembers(
  observationRef: string
): Promise<KernelObservationGroupMembers> {
  return unwrapResponse(
    kernelClient.GET("/api/v1/kernel/observations/{observationRef}/members", {
      params: { path: { observationRef: unversioned(observationRef) } },
    })
  );
}

export function executeGetEncounterObservations(
  encounterRef: string,
  options?: { skip?: number; take?: number }
): Promise<KernelEncounterObservations> {
  return unwrapResponse(
    kernelClient.GET("/api/v1/kernel/encounters/{encounterRef}/observations", {
      params: {
        path: { encounterRef: unversioned(encounterRef) },
        query: options,
      },
    })
  );
}

export function executeCorrectObservation({
  observationRef,
  enrollmentRef,
  value,
  expectedVersion,
  reason,
  idempotencyKey,
}: KernelObservationCorrection): Promise<KernelObservationState> {
  return unwrapResponse(
    kernelClient.POST(
      "/api/v1/kernel/observations/{observationRef}/corrections",
      {
        params: { path: { observationRef: unversioned(observationRef) } },
        body: {
          enrollment_ref: enrollmentRef,
          value,
          expected_version: expectedVersion,
        },
        headers: mutationHeaders(reason, idempotencyKey),
      }
    )
  );
}

export function executeVerifyObservation({
  observationRef,
  enrollmentRef,
  revision,
  assertionId,
  reason,
  idempotencyKey,
}: KernelObservationVerification): Promise<KernelAssertionState> {
  return unwrapResponse(
    kernelClient.POST(
      "/api/v1/kernel/observations/{observationRef}/verifications",
      {
        params: { path: { observationRef: unversioned(observationRef) } },
        body: {
          enrollment_ref: enrollmentRef,
          revision,
          ...(assertionId ? { assertion_id: assertionId } : {}),
        },
        headers: mutationHeaders(reason, idempotencyKey),
      }
    )
  );
}

export function executeReviewObservation({
  observationRef,
  enrollmentRef,
  revision,
  assertionId,
  reason,
  idempotencyKey,
}: KernelObservationReview): Promise<KernelAssertionState> {
  return unwrapResponse(
    kernelClient.POST("/api/v1/kernel/observations/{observationRef}/reviews", {
      params: { path: { observationRef: unversioned(observationRef) } },
      body: {
        enrollment_ref: enrollmentRef,
        revision,
        ...(assertionId ? { assertion_id: assertionId } : {}),
      },
      headers: mutationHeaders(reason, idempotencyKey),
    })
  );
}

export function executeRetractAssertion({
  assertionRef,
  enrollmentRef,
  assertionId,
  reason,
  idempotencyKey,
}: KernelAssertionRetraction): Promise<KernelAssertionState> {
  return unwrapResponse(
    kernelClient.POST("/api/v1/kernel/assertions/{assertionRef}/retraction", {
      params: { path: { assertionRef: unversioned(assertionRef) } },
      body: {
        enrollment_ref: enrollmentRef,
        ...(assertionId ? { assertion_id: assertionId } : {}),
      },
      headers: mutationHeaders(reason, idempotencyKey),
    })
  );
}
