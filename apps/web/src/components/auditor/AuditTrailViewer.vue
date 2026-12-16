<template>
  <div class="audit-trail-viewer">
    <!-- 5-Column Filter Row -->
    <section
      class="auditor-filter-card"
      aria-label="Filter Regulatory Audit Trail"
    >
      <div class="auditor-filter-grid">
        <div class="auditor-filter-field">
          <label for="auditor-filter-actor" class="auditor-filter-label"
            >Actor</label
          >
          <input
            id="auditor-filter-actor"
            v-model="userIdInput"
            type="text"
            placeholder="Filter by Actor"
            class="filter-user-id auditor-filter-input"
            @input="onFilterChange"
          />
        </div>

        <div class="auditor-filter-field">
          <label for="auditor-filter-action" class="auditor-filter-label"
            >Action</label
          >
          <select
            id="auditor-filter-action"
            v-model="actionInput"
            class="filter-action-type auditor-filter-input"
            @change="onFilterChange"
          >
            <option value="">All Actions</option>
            <option value="APPROVE">APPROVE</option>
            <option value="LOCK">LOCK</option>
            <option value="UPDATE">UPDATE</option>
            <option value="INGEST">INGEST</option>
            <option value="SIGN_OFF">SIGN_OFF</option>
            <option value="ESIGN">ESIGN</option>
          </select>
        </div>

        <div class="auditor-filter-field">
          <label for="auditor-filter-scope" class="auditor-filter-label"
            >Scope</label
          >
          <select
            id="auditor-filter-scope"
            v-model="scopeInput"
            class="filter-scope auditor-filter-input"
            @change="onFilterChange"
          >
            <option value="">All Studies</option>
            <option value="ONC-2026-041">Study ONC-2026-041</option>
            <option value="CARD-2026-012">Study CARD-2026-012</option>
            <option value="CADENCE-101">Study CADENCE-101</option>
          </select>
        </div>

        <div class="auditor-filter-field">
          <label for="auditor-filter-start-date" class="auditor-filter-label"
            >Start Date</label
          >
          <input
            id="auditor-filter-start-date"
            v-model="startDateInput"
            type="date"
            class="filter-start-date auditor-filter-input"
            @change="onDateChange"
          />
        </div>

        <div class="auditor-filter-field">
          <label for="auditor-filter-end-date" class="auditor-filter-label"
            >End Date</label
          >
          <input
            id="auditor-filter-end-date"
            v-model="endDateInput"
            type="date"
            class="filter-end-date auditor-filter-input"
            @change="onDateChange"
          />
        </div>
      </div>
    </section>

    <!-- 6-Column Attributed Audit Trail Table -->
    <section
      class="auditor-table-card"
      aria-label="Attributed Kernel Audit Evidence"
    >
      <div class="auditor-table-wrap">
        <table class="auditor-table">
          <thead>
            <tr>
              <th scope="col">Recorded / Event Time (UTC &amp; IANA)</th>
              <th scope="col">Actor &amp; Authority</th>
              <th scope="col">Action &amp; Revision</th>
              <th scope="col">Before / After Change &amp; Reason</th>
              <th scope="col">Chain Hash</th>
              <th scope="col">Part 11 Signature Receipt</th>
            </tr>
          </thead>
          <tbody class="tabular-nums">
            <tr v-if="loading">
              <td colspan="6" class="auditor-table__empty">
                Loading live Kernel audit evidence and Core signature
                receipts...
              </td>
            </tr>
            <tr v-else-if="events.length === 0">
              <td colspan="6" class="auditor-table__empty">
                No audit trail logs match the specified criteria.
              </td>
            </tr>
            <template v-for="entry in events" v-else :key="entry.id">
              <tr
                class="auditor-table__row"
                :class="{
                  'auditor-table__row--expanded': isExpanded(entry.id),
                }"
              >
                <td class="auditor-table__cell">
                  <div class="auditor-table__primary">
                    {{ formatUtc(entry.recorded_at_utc) }}
                  </div>
                  <div class="auditor-table__sub">
                    {{ formatLocalIana(entry.recorded_at_utc) }}
                  </div>
                </td>
                <td class="auditor-table__cell">
                  <div class="auditor-table__primary user-id">
                    {{
                      entry.signature_receipt?.signer_display_name ||
                      entry.actor_id
                    }}
                  </div>
                  <div class="auditor-table__sub">
                    {{ formatAuthoritySub(entry) }}
                  </div>
                </td>
                <td class="auditor-table__cell">
                  <div class="auditor-table__primary">
                    {{ entry.action }}
                  </div>
                  <div class="auditor-table__sub">
                    Rev {{ entry.aggregate_version ?? entry.sequence }} ·
                    {{ entry.outcome || "Kernel" }}
                  </div>
                </td>
                <td class="auditor-table__cell">
                  <div class="auditor-table__primary">
                    {{ entry.changes_summary }}
                  </div>
                  <div
                    v-if="entry.reason_for_change"
                    class="auditor-table__sub part11-reason"
                  >
                    Reason: {{ entry.reason_for_change }}
                  </div>
                  <button
                    type="button"
                    class="auditor-table__expand-btn"
                    :aria-expanded="isExpanded(entry.id)"
                    @click="toggleRow(entry.id)"
                  >
                    {{
                      isExpanded(entry.id)
                        ? "Hide diff & hashes"
                        : "Inspect diff & hashes"
                    }}
                  </button>
                </td>
                <td class="auditor-table__cell auditor-table__mono">
                  {{ formatHashPrefix(entry.entry_hash) }}
                </td>
                <td class="auditor-table__cell">
                  <template v-if="entry.signature_receipt">
                    <div
                      :class="
                        entry.signature_receipt.verified
                          ? 'auditor-table__sig--verified'
                          : 'auditor-table__sig--tampered'
                      "
                    >
                      {{
                        entry.signature_receipt.verified
                          ? "HMAC Verified"
                          : "HMAC Tamper Detected"
                      }}
                    </div>
                    <div class="auditor-table__sub">
                      Receipt #{{
                        formatShortReceiptCode(
                          entry.signature_receipt.signature_id
                        )
                      }}
                    </div>
                  </template>
                  <template v-else>
                    <div class="auditor-table__sub">Unsigned event</div>
                  </template>
                </td>
              </tr>

              <!-- Inline Expanded Diff & Part 11 Receipt Row -->
              <tr v-if="isExpanded(entry.id)" class="auditor-table__detail-row">
                <td colspan="6">
                  <div class="auditor-detail-grid">
                    <div class="auditor-detail-block">
                      <span class="auditor-detail-label">Prior → New:</span>
                      <code class="auditor-table__mono">{{
                        formatBeforeAfter(entry)
                      }}</code>
                    </div>
                    <div class="auditor-detail-block">
                      <span class="auditor-detail-label">Chain Linkage:</span>
                      <code class="auditor-table__mono">
                        Prev {{ formatHashPrefix(entry.predecessor_hash) }} →
                        Hash {{ formatHashPrefix(entry.entry_hash) }}
                      </code>
                    </div>
                    <div
                      v-if="entry.signature_receipt"
                      class="auditor-detail-block auditor-detail-block--sig"
                    >
                      <span>
                        {{ entry.signature_receipt.signer_display_name }} ·
                        {{ entry.signature_receipt.intent }} · Rev
                        {{ entry.signature_receipt.target_revision }} ·
                        <strong
                          :class="
                            entry.signature_receipt.verified
                              ? 'auditor-table__sig--verified'
                              : 'auditor-table__sig--tampered'
                          "
                        >
                          {{
                            entry.signature_receipt.verified
                              ? "HMAC Verified"
                              : "Tampered"
                          }}
                        </strong>
                      </span>
                    </div>
                  </div>
                </td>
              </tr>
            </template>
          </tbody>
        </table>
      </div>
    </section>
  </div>
</template>

<script setup lang="ts">
import { ref, watch } from "vue";
import type { AttributedAuditEntry } from "../../composables/useAuditorQueries";
import { useAuditorStore } from "../../stores/auditor";

defineProps<{
  events: ReadonlyArray<AttributedAuditEntry>;
  loading?: boolean;
}>();

const auditorStore = useAuditorStore();
const localTimeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

const userIdInput = ref(auditorStore.filters.user);
const actionInput = ref(auditorStore.filters.eventType);
const scopeInput = ref(auditorStore.filters.scope);
const startDateInput = ref(auditorStore.filters.dateRange.start);
const endDateInput = ref(auditorStore.filters.dateRange.end);

watch(
  () => auditorStore.filters,
  (newFilters) => {
    userIdInput.value = newFilters.user;
    actionInput.value = newFilters.eventType;
    scopeInput.value = newFilters.scope;
    startDateInput.value = newFilters.dateRange.start;
    endDateInput.value = newFilters.dateRange.end;
  },
  { deep: true }
);

function onFilterChange(): void {
  auditorStore.setFilters({
    user: userIdInput.value,
    eventType: actionInput.value,
    scope: scopeInput.value,
  });
}

function onDateChange(): void {
  auditorStore.setFilters({
    dateRange: {
      start: startDateInput.value,
      end: endDateInput.value,
    },
  });
}

function isExpanded(id: string): boolean {
  return auditorStore.expandedEntryIds.includes(id);
}

function toggleRow(id: string): void {
  auditorStore.toggleExpandedEntry(id);
}

function formatUtc(isoString?: string | null): string {
  if (!isoString) return "—";
  const parsed = new Date(isoString);
  if (Number.isNaN(parsed.getTime())) return isoString;
  return parsed.toISOString().replace("T", " ").slice(0, 19) + " UTC";
}

function formatLocalIana(isoString?: string | null): string {
  if (!isoString) return localTimeZone;
  const parsed = new Date(isoString);
  if (Number.isNaN(parsed.getTime())) return localTimeZone;
  try {
    const formatted = new Intl.DateTimeFormat("sv-SE", {
      timeZone: localTimeZone,
      year: "numeric",
      month: "2-digit",
      day: "2-digit",
      hour: "2-digit",
      minute: "2-digit",
      second: "2-digit",
      hour12: false,
    }).format(parsed);
    return `${formatted} ${localTimeZone}`;
  } catch {
    return `${formatUtc(isoString)} (${localTimeZone})`;
  }
}

function formatHashPrefix(hash?: string | null): string {
  if (!hash || hash.length < 12) return hash || "—";
  return `${hash.slice(0, 6)}...${hash.slice(-4)}`;
}

function formatShortReceiptCode(signatureId: string): string {
  const compact = signatureId.replace(/[^a-zA-Z0-9]/g, "").toUpperCase();
  return `P11-${compact.slice(-4) || "0000"}`;
}

function formatAuthoritySub(entry: AttributedAuditEntry): string {
  const parts: string[] = [];
  if (entry.delegated_client_id) {
    parts.push(`Client: ${entry.delegated_client_id}`);
  } else {
    parts.push(entry.actor_id);
  }
  if (entry.aggregate_type) {
    parts.push(entry.aggregate_type);
  }
  return parts.join(" · ");
}

function formatBeforeAfter(entry: AttributedAuditEntry): string {
  if (entry.old_value !== null || entry.new_value !== null) {
    const prior =
      entry.old_value === null ? "∅" : JSON.stringify(entry.old_value);
    const next =
      entry.new_value === null ? "∅" : JSON.stringify(entry.new_value);
    return `${prior} -> ${next}`;
  }
  return entry.changes_summary || entry.changes_raw || "No field diff recorded";
}
</script>
