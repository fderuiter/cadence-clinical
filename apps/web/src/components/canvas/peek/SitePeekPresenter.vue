<template>
  <div class="peek-presenter" data-testid="site-peek-presenter">
    <section class="peek-section" aria-labelledby="peek-site-context">
      <h3 id="peek-site-context" class="peek-section__heading">Context</h3>
      <dl class="peek-dl">
        <div v-if="data.studyCode" class="peek-dl__row">
          <dt>Study</dt>
          <dd class="peek-dl__value peek-tabular">{{ data.studyCode }}</dd>
        </div>
        <div
          v-if="data.siteName && data.siteName !== data.siteCode"
          class="peek-dl__row"
        >
          <dt>Site name</dt>
          <dd class="peek-dl__value">{{ data.siteName }}</dd>
        </div>
        <div v-if="institutionLabel" class="peek-dl__row">
          <dt>Institution</dt>
          <dd class="peek-dl__value">{{ institutionLabel }}</dd>
        </div>
        <div v-if="data.country" class="peek-dl__row">
          <dt>Country</dt>
          <dd class="peek-dl__value">{{ data.country }}</dd>
        </div>
        <div class="peek-dl__row">
          <dt>Site timezone</dt>
          <dd class="peek-dl__value">{{ data.timeZone }}</dd>
        </div>
      </dl>
    </section>

    <section class="peek-section" aria-labelledby="peek-site-readiness">
      <h3 id="peek-site-readiness" class="peek-section__heading">
        Startup readiness
      </h3>
      <dl class="peek-dl peek-tabular">
        <div v-if="data.greenlightSummary" class="peek-dl__row">
          <dt>Greenlight</dt>
          <dd class="peek-dl__value">{{ data.greenlightSummary }}</dd>
        </div>
        <div v-if="data.milestoneCount > 0" class="peek-dl__row">
          <dt>Milestones</dt>
          <dd class="peek-dl__value">
            {{ data.completedMilestoneCount }} of
            {{ data.milestoneCount }} completed
          </dd>
        </div>
      </dl>
      <p
        v-if="!data.greenlightSummary && data.milestoneCount === 0"
        class="peek-muted"
      >
        Site status is {{ data.statusLabel.toLowerCase() }}. Open site
        activation for full startup checklist details.
      </p>
    </section>

    <section class="peek-section" aria-labelledby="peek-site-monitoring">
      <h3 id="peek-site-monitoring" class="peek-section__heading">
        Monitoring visits
      </h3>
      <ul
        v-if="data.monitoringVisits.length > 0"
        class="peek-list peek-tabular"
      >
        <li
          v-for="visit in data.monitoringVisits"
          :key="visit.id"
          class="peek-list__item"
        >
          {{ visit.visitType }} · {{ visit.statusLabel }} ·
          {{ visit.timestampLabel }}
        </li>
      </ul>
      <p v-else class="peek-muted">
        No monitoring visits scheduled for this site ({{ data.timeZone }}).
      </p>
    </section>
  </div>
</template>

<script setup lang="ts">
import { computed } from "vue";
import type { SitePeekData } from "../../../composables/useEntityPeekQuery";
import "./peekPresenter.css";

const props = defineProps<{
  data: SitePeekData;
}>();

const institutionLabel = computed(() => {
  if (props.data.institutionName && props.data.institutionCode) {
    return `${props.data.institutionName} (${props.data.institutionCode})`;
  }
  return props.data.institutionName || props.data.institutionCode;
});
</script>
