import { queryOptions } from "@tanstack/vue-query";

/** Clinical encounter returned by the bc-08 cohort listing (WORK-FEAT-746, 747, 751, 752). */
export interface ClinicalEncounterDto {
  id: string;
  patientId: string;
  encounterType: string;
  occurredAt: string;
  visitId: string | null;
  isVoided: boolean;
  voidReason: string | null;
}

/** Clinical visit summary returned by bc-08 active visit queries (WORK-FEAT-749). */
export interface ClinicalVisitDto {
  id: string;
  patientId: string;
  startedAt: string;
  stoppedAt: string | null;
  isActive: boolean;
}

/** Filtered encounter cohort payload respecting target-level encounter-type authority (WORK-FEAT-751). */
export interface EncounterCohortDto {
  encounters: ClinicalEncounterDto[];
  count: number;
}

export interface EncounterVisitClient {
  listPatientCohortEncounters: (
    patientId: string
  ) => Promise<EncounterCohortDto>;
  listActiveVisits: (patientId: string) => Promise<ClinicalVisitDto[]>;
  recordEncounter: (payload: {
    patientId: string;
    encounterType: string;
    occurredAt: string;
    visitId?: string | null;
  }) => Promise<ClinicalEncounterDto>;
  updateVisitPeriod: (payload: {
    visitId: string;
    startedAt: string;
    stoppedAt: string | null;
  }) => Promise<ClinicalVisitDto>;
  voidEncounter: (payload: {
    encounterId: string;
    reason: string;
  }) => Promise<ClinicalEncounterDto>;
  restoreEncounter: (encounterId: string) => Promise<ClinicalEncounterDto>;
}

/**
 * TanStack Query options for Workspace bc-08 patient encounter cohort listing (WORK-FEAT-751).
 * Server state stays strictly in TanStack Query (Frontend Constitution) — never in Pinia.
 */
export function patientEncounterCohortQueryOptions(
  patientId: string,
  client: Pick<EncounterVisitClient, "listPatientCohortEncounters">
) {
  return queryOptions({
    queryKey: ["kernel", "bc08", "patient-encounters", patientId] as const,
    queryFn: () => client.listPatientCohortEncounters(patientId),
  });
}

/**
 * TanStack Query options for Workspace bc-08 active visits (WORK-FEAT-749).
 */
export function patientActiveVisitsQueryOptions(
  patientId: string,
  client: Pick<EncounterVisitClient, "listActiveVisits">
) {
  return queryOptions({
    queryKey: ["kernel", "bc08", "active-visits", patientId] as const,
    queryFn: () => client.listActiveVisits(patientId),
  });
}
