<script setup lang="ts">
import { useId } from "vue";

import { auditDisplay } from "./audit-display";
import type { ClinicalAuditEntry } from "./audit-display";

defineProps<{ title: string; entries: readonly ClinicalAuditEntry[] }>();
const titleId = useId();
const integrityLabels = {
  verified: "Audit chain verified",
  failed: "Audit chain verification failed",
  pending: "Audit chain not yet verified",
} satisfies Record<ClinicalAuditEntry["integrity"], string>;
</script>

<template>
  <section :aria-labelledby="titleId" class="clinical-audit">
    <h2 :id="titleId">{{ auditDisplay(title) }}</h2>
    <p v-if="entries.length === 0">No recorded changes.</p>
    <ol v-else>
      <li v-for="entry in entries" :key="entry.key">
        <h3>
          {{ auditDisplay(entry.actionLabel) }} ·
          {{ auditDisplay(entry.recordLabel) }}
        </h3>
        <dl>
          <dt>Recorded by</dt>
          <dd>{{ auditDisplay(entry.actorName) }}</dd>
          <dt>Effective at</dt>
          <dd>
            <time :datetime="auditDisplay(entry.validAt)">{{
              auditDisplay(entry.validAt)
            }}</time>
          </dd>
          <dt>Recorded at</dt>
          <dd>
            <time :datetime="auditDisplay(entry.recordedAt)">{{
              auditDisplay(entry.recordedAt)
            }}</time>
          </dd>
          <dt>Revision</dt>
          <dd>{{ auditDisplay(entry.revision) }}</dd>
          <template v-if="entry.reason">
            <dt>Reason</dt>
            <dd>{{ auditDisplay(entry.reason) }}</dd>
          </template>
          <dt>Integrity</dt>
          <dd>{{ integrityLabels[entry.integrity] }}</dd>
        </dl>
      </li>
    </ol>
  </section>
</template>

<style scoped>
.clinical-audit {
  color: var(--semantic-color-text);
  background: var(--semantic-color-surface);
  font-variant-numeric: var(--semantic-font-variant-numeric-tabular);
  overflow-wrap: anywhere;
}

li + li {
  margin-top: 16px;
  padding-top: 8px;
  border-top: 1px solid var(--semantic-color-border);
}

dl {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr);
  gap: 8px 16px;
}

dt {
  color: var(--semantic-color-text-muted);
}

dd {
  margin: 0;
}
</style>
