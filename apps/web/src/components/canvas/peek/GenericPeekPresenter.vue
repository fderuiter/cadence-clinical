<template>
  <div class="peek-presenter" data-testid="generic-peek-presenter">
    <section class="peek-section" aria-label="Context">
      <h3 class="peek-section__heading">Context</h3>
      <dl class="peek-dl">
        <div class="peek-dl__row">
          <dt>Record type</dt>
          <dd class="peek-dl__value">{{ data.kindLabel }}</dd>
        </div>
        <div v-if="data.studyCode" class="peek-dl__row">
          <dt>Study</dt>
          <dd class="peek-dl__value peek-tabular">{{ data.studyCode }}</dd>
        </div>
        <div v-if="data.siteCode" class="peek-dl__row">
          <dt>Site</dt>
          <dd class="peek-dl__value peek-tabular">{{ data.siteCode }}</dd>
        </div>
        <div v-if="preservedScopeLabel" class="peek-dl__row">
          <dt>Current scope</dt>
          <dd class="peek-dl__value peek-tabular">
            {{ preservedScopeLabel }}
          </dd>
        </div>
      </dl>
      <p v-if="summary" class="peek-body-copy">{{ summary }}</p>
    </section>
  </div>
</template>

<script setup lang="ts">
import type { GenericPeekData } from "../../../canvas/entityPeekFormatters";

defineProps<{
  data: GenericPeekData;
  preservedScopeLabel: string;
  summary: string;
}>();
</script>
