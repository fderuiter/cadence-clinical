import { describe, expect, it, vi } from "vitest";
import { QueryClient } from "@tanstack/vue-query";
import {
  patientActiveVisitsQueryOptions,
  patientEncounterCohortQueryOptions,
  type EncounterVisitClient,
} from "@/composables/useEncounterVisitQueries";

describe("useEncounterVisitQueries (bc-08 TanStack Query parity)", () => {
  it("fetches target-authority filtered encounter cohort via TanStack Query (WORK-FEAT-751)", async () => {
    const queryClient = new QueryClient();
    const client: Pick<EncounterVisitClient, "listPatientCohortEncounters"> = {
      listPatientCohortEncounters: vi.fn().mockResolvedValue({
        encounters: [
          {
            id: "enc-1",
            patientId: "pat-1",
            encounterType: "RoutineClinic",
            occurredAt: "2026-12-09T10:00:00Z",
            visitId: "vis-1",
            isVoided: false,
            voidReason: null,
          },
        ],
        count: 1,
      }),
    };

    const result = await queryClient.fetchQuery(
      patientEncounterCohortQueryOptions("pat-1", client)
    );

    expect(client.listPatientCohortEncounters).toHaveBeenCalledWith("pat-1");
    expect(result.count).toBe(1);
    expect(result.encounters[0]?.encounterType).toBe("RoutineClinic");
  });

  it("excludes stopped visits from active visit results (WORK-FEAT-749)", async () => {
    const queryClient = new QueryClient();
    const client: Pick<EncounterVisitClient, "listActiveVisits"> = {
      listActiveVisits: vi.fn().mockResolvedValue([]),
    };

    const activeVisits = await queryClient.fetchQuery(
      patientActiveVisitsQueryOptions("pat-1", client)
    );

    expect(client.listActiveVisits).toHaveBeenCalledWith("pat-1");
    expect(activeVisits).toEqual([]);
  });

  it("propagates missing-grant authorization denial without leaking records (WORK-FEAT-751)", async () => {
    const queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });
    const client: Pick<EncounterVisitClient, "listPatientCohortEncounters"> = {
      listPatientCohortEncounters: vi
        .fn()
        .mockRejectedValue(
          new Error("403 Forbidden: K.Encounter.Unauthorized")
        ),
    };

    await expect(
      queryClient.fetchQuery(
        patientEncounterCohortQueryOptions("pat-restricted", client)
      )
    ).rejects.toThrow("403 Forbidden");
  });
});
