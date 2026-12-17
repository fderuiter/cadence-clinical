import { defineStore } from "pinia";

export interface DateRange {
  start: string;
  end: string;
}

export interface AuditorFilters {
  dateRange: DateRange;
  user: string;
  eventType: string;
  scope: string;
  entityType?: string;
  documentId?: string;
}

export interface InspectionSession {
  expiresAt: string;
}

/**
 * Ephemeral UI-only store for the Regulatory Auditor & Inspection workspace.
 * Clinical server state (Kernel audit evidence, per-schema integrity verification,
 * and Core signature receipts) lives exclusively in TanStack Query (`useAuditorQueries.ts`).
 */
export const useAuditorStore = defineStore("auditor", {
  state: () => ({
    inspectionSession: {
      expiresAt: "2026-12-31T23:59:59Z",
    } as InspectionSession | null,
    selectedStudyId: "ONC-2026-041",
    filters: {
      dateRange: {
        start: "",
        end: "",
      },
      user: "",
      eventType: "",
      scope: "",
      entityType: "",
      documentId: "",
    } as AuditorFilters,
    expandedEntryIds: [] as string[],
  }),
  actions: {
    setFilters(newFilters: Partial<AuditorFilters>) {
      this.filters = { ...this.filters, ...newFilters };
    },
    resetFilters() {
      this.filters = {
        dateRange: { start: "", end: "" },
        user: "",
        eventType: "",
        scope: "",
        entityType: "",
        documentId: "",
      };
    },
    toggleExpandedEntry(entryId: string) {
      if (this.expandedEntryIds.includes(entryId)) {
        this.expandedEntryIds = this.expandedEntryIds.filter(
          (id) => id !== entryId
        );
      } else {
        this.expandedEntryIds = [...this.expandedEntryIds, entryId];
      }
    },
  },
});
