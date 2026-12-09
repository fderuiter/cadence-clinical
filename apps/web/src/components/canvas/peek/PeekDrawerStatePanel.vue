<template>
  <div
    v-if="mode === 'loading'"
    class="entity-peek-state"
    role="status"
    aria-live="polite"
    data-testid="entity-peek-loading"
  >
    <p class="entity-peek-state__title">Loading clinical record…</p>
    <p v-if="preservedScopeLabel" class="entity-peek-state__detail">
      {{ preservedScopeLabel }}
    </p>
    <div class="entity-peek-skeleton" aria-hidden="true">
      <div class="entity-peek-skeleton__bar entity-peek-skeleton__bar--lg" />
      <div class="entity-peek-skeleton__bar entity-peek-skeleton__bar--md" />
      <div class="entity-peek-skeleton__bar entity-peek-skeleton__bar--sm" />
    </div>
  </div>

  <div
    v-else-if="mode === 'error'"
    class="entity-peek-state"
    role="alert"
    data-testid="entity-peek-error"
  >
    <p class="entity-peek-state__title">Unable to load clinical details</p>
    <p class="entity-peek-state__detail">{{ errorMessage }}</p>
    <button
      type="button"
      class="entity-peek-retry-btn"
      data-testid="entity-peek-retry-btn"
      @click="$emit('retry')"
    >
      Try again
    </button>
  </div>

  <div
    v-else
    class="entity-peek-state"
    role="status"
    aria-live="polite"
    data-testid="entity-peek-restricted"
  >
    <p class="entity-peek-state__title">
      {{
        mode === "masked"
          ? "Blinded or masked clinical record"
          : "Restricted clinical record"
      }}
    </p>
    <p class="entity-peek-state__detail">
      Your active role or study blinding boundary does not permit viewing
      protected details for this record.
    </p>
  </div>
</template>

<script setup lang="ts">
defineProps<{
  mode: "loading" | "error" | "masked" | "unauthorized";
  preservedScopeLabel: string;
  errorMessage: string;
}>();

defineEmits<{
  (e: "retry"): void;
}>();
</script>
