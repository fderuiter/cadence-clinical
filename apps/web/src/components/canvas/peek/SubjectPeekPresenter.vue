<template>
  <div class="peek-presenter" data-testid="subject-peek-presenter">
    <section class="peek-section" aria-labelledby="peek-subject-context">
      <h3 id="peek-subject-context" class="peek-section__heading">Context</h3>
      <dl class="peek-dl">
        <div v-if="data.studyCode" class="peek-dl__row">
          <dt>Study</dt>
          <dd class="peek-dl__value peek-tabular">{{ data.studyCode }}</dd>
        </div>
        <div v-if="siteDisplayLabel" class="peek-dl__row">
          <dt>Site</dt>
          <dd class="peek-dl__value">
            <button
              v-if="data.siteRef"
              type="button"
              class="peek-inline-link"
              data-testid="subject-peek-site-link"
              @click="onInspectSite"
            >
              {{ siteDisplayLabel }}
            </button>
            <span v-else>{{ siteDisplayLabel }}</span>
          </dd>
        </div>
        <div class="peek-dl__row">
          <dt>Site timezone</dt>
          <dd class="peek-dl__value">{{ data.timeZone }}</dd>
        </div>
        <div v-if="data.protocolVersion" class="peek-dl__row">
          <dt>Protocol version</dt>
          <dd class="peek-dl__value peek-tabular">
            {{ data.protocolVersion }}
          </dd>
        </div>
      </dl>
    </section>

    <section class="peek-section" aria-labelledby="peek-subject-visits">
      <h3 id="peek-subject-visits" class="peek-section__heading">
        Recent visits
      </h3>
      <ul v-if="data.visits.length > 0" class="peek-list peek-tabular">
        <li
          v-for="visit in data.visits"
          :key="visit.id"
          class="peek-list__item"
        >
          {{ visit.name }} · {{ visit.statusLabel }} ·
          {{ visit.timestampLabel }}
        </li>
      </ul>
      <p v-else class="peek-muted">
        No scheduled or completed visits recorded yet ({{ data.timeZone }}).
      </p>
    </section>

    <section class="peek-section" aria-labelledby="peek-subject-attention">
      <h3 id="peek-subject-attention" class="peek-section__heading">
        Attention
      </h3>
      <p
        class="peek-attention"
        :class="{ 'peek-attention--clear': data.openQueryCount === 0 }"
      >
        {{ data.attentionSummary }}
      </p>
    </section>
  </div>
</template>

<script setup lang="ts">
import { computed } from "vue";
import type { SubjectPeekData } from "../../../composables/useEntityPeekQuery";
import "./peekPresenter.css";

const props = defineProps<{
  data: SubjectPeekData;
}>();

const emit = defineEmits<{
  inspectEntity: [
    payload: { nodeRef: string; label?: string; studyCode?: string },
  ];
}>();

const siteDisplayLabel = computed(() => {
  if (
    props.data.siteCode &&
    props.data.siteName &&
    props.data.siteName !== props.data.siteCode
  ) {
    return `${props.data.siteCode} · ${props.data.siteName}`;
  }
  return props.data.siteCode || props.data.siteName;
});

function onInspectSite() {
  if (!props.data.siteRef) return;
  emit("inspectEntity", {
    nodeRef: props.data.siteRef,
    label: props.data.siteCode || props.data.siteName || undefined,
    studyCode: props.data.studyCode || undefined,
  });
}
</script>
