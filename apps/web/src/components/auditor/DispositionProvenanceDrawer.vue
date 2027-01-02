<template>
  <ClinicalDrawer
    :is-open="Boolean(decision)"
    :teleport="false"
    size="md"
    title="Disposition Hold Provenance"
    subtitle="Retained legal-hold evaluation record from Cadence Core."
    close-label="Close disposition provenance drawer"
    @close="$emit('close')"
  >
    <div
      v-if="decision"
      class="provenance-drawer-body"
      data-testid="disposition-provenance-drawer"
    >
      <dl class="provenance-detail-list">
        <div class="provenance-detail-row">
          <dt>Scope</dt>
          <dd class="tabular-nums">
            {{ decision.scope }} · {{ decision.scope_key }}
          </dd>
        </div>
        <div class="provenance-detail-row">
          <dt>Record Class</dt>
          <dd>{{ decision.record_class }}</dd>
        </div>
        <div class="provenance-detail-row">
          <dt>Operation</dt>
          <dd>{{ decision.operation }}</dd>
        </div>
        <div class="provenance-detail-row">
          <dt>Decision</dt>
          <dd>
            <strong>{{ decision.decision }}</strong>
          </dd>
        </div>
        <div class="provenance-detail-row">
          <dt>Reason</dt>
          <dd>{{ decision.reason }}</dd>
        </div>
        <div class="provenance-detail-row">
          <dt>Evaluated By</dt>
          <dd>{{ decision.actor_id }}</dd>
        </div>
        <div class="provenance-detail-row">
          <dt>Decided At (UTC / Local)</dt>
          <dd>
            <ClinicalTimestamp
              :value="decision.decided_at_utc"
              :time-zone="localTimeZone"
            />
          </dd>
        </div>
      </dl>

      <section class="provenance-holds-block" aria-label="Matched Legal Holds">
        <h3 class="provenance-subsection-title">Matched Legal Hold Summary</h3>

        <p
          v-if="!decision.hold_summary_json"
          class="provenance-muted-note"
          data-testid="disposition-no-hold-summary"
        >
          No active legal holds matched this disposition evaluation.
        </p>

        <div
          v-else-if="parsedHolds.parseError"
          class="modal-error"
          role="alert"
        >
          Hold summary payload could not be parsed as structured JSON.
        </div>

        <ul
          v-else-if="parsedHolds.items.length > 0"
          class="provenance-hold-list"
          data-testid="disposition-parsed-holds"
        >
          <li
            v-for="(item, idx) in parsedHolds.items"
            :key="idx"
            class="provenance-hold-item"
          >
            <dl class="provenance-detail-list">
              <div
                v-for="[fieldLabel, fieldValue] in item.entries"
                :key="fieldLabel"
                class="provenance-detail-row"
              >
                <dt>{{ fieldLabel }}</dt>
                <dd class="tabular-nums">{{ fieldValue }}</dd>
              </div>
            </dl>
          </li>
        </ul>

        <p v-else class="provenance-muted-note">
          Hold summary payload was empty.
        </p>
      </section>
    </div>

    <template #footer>
      <button
        type="button"
        class="auditor-btn auditor-btn--secondary"
        @click="$emit('close')"
      >
        Close
      </button>
    </template>
  </ClinicalDrawer>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { ClinicalDrawer, ClinicalTimestamp } from "ui/components";
import type { KernelDispositionDecision } from "../../composables/useKernelProvenanceQueries";

const props = defineProps<{
  decision: KernelDispositionDecision | null;
}>();

defineEmits<{
  close: [];
}>();

const localTimeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

const HIDDEN_INTERNAL_KEYS = new Set(["hold_id", "tenant_id", "decision_id"]);

const FIELD_LABELS: Record<string, string> = {
  scope: "Scope",
  scope_key: "Scope Key",
  status: "Status",
  reason: "Hold Reason",
  placed_by: "Placed By",
  placed_at_utc: "Placed At (UTC)",
  released_by: "Released By",
  released_at_utc: "Released At (UTC)",
};

function formatFieldLabel(key: string): string {
  if (FIELD_LABELS[key]) return FIELD_LABELS[key];
  return key.replace(/_/g, " ").replace(/\b\w/g, (ch) => ch.toUpperCase());
}

function normalizeRecordEntries(
  record: Record<string, unknown>
): Array<[string, string]> {
  return Object.entries(record)
    .filter(
      ([key, val]) =>
        !HIDDEN_INTERNAL_KEYS.has(key) &&
        val !== null &&
        val !== undefined &&
        val !== ""
    )
    .map(([key, val]) => [
      formatFieldLabel(key),
      typeof val === "object" ? JSON.stringify(val) : String(val),
    ]);
}

const parsedHolds = computed(() => {
  const raw = props.decision?.hold_summary_json;
  if (!raw || !raw.trim()) {
    return {
      parseError: false,
      items: [] as Array<{ entries: Array<[string, string]> }>,
    };
  }
  try {
    const parsed = JSON.parse(raw) as unknown;
    if (Array.isArray(parsed)) {
      const items = parsed
        .filter(
          (item): item is Record<string, unknown> =>
            Boolean(item) && typeof item === "object" && !Array.isArray(item)
        )
        .map((item) => ({ entries: normalizeRecordEntries(item) }));
      return { parseError: false, items };
    }
    if (parsed && typeof parsed === "object") {
      const record = parsed as Record<string, unknown>;
      if (Array.isArray(record.holds)) {
        const items = record.holds
          .filter(
            (item): item is Record<string, unknown> =>
              Boolean(item) && typeof item === "object" && !Array.isArray(item)
          )
          .map((item) => ({ entries: normalizeRecordEntries(item) }));
        return { parseError: false, items };
      }
      return {
        parseError: false,
        items: [{ entries: normalizeRecordEntries(record) }],
      };
    }
    return { parseError: false, items: [] };
  } catch {
    return { parseError: true, items: [] };
  }
});
</script>
