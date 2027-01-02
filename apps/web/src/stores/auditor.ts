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

/**
 * Ephemeral UI-only store for the Regulatory Auditor & Inspection workspace.
 * Clinical server state (Kernel audit evidence, per-schema integrity verification,
 * Core signature receipts, and persisted inspection binders) lives exclusively in
 * TanStack Query (`useAuditorQueries.ts`). Live session expiry comes from `authStore.tokenExpiresAt`.
 */
export const useAuditorStore = defineStore("auditor", {
  state: () => ({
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
