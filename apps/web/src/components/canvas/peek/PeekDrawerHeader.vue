<template>
  <header class="entity-peek-header">
    <div class="entity-peek-header__top">
      <div class="entity-peek-header__titles">
        <h2 :id="titleId" class="entity-peek-header__title peek-tabular">
          {{ title }}
        </h2>
        <p v-if="subtitle" class="entity-peek-header__subtitle">
          {{ subtitle }}
        </p>
      </div>
      <div class="entity-peek-header__actions">
        <button
          v-if="!openedOverModal"
          type="button"
          class="entity-peek-header__dock-btn"
          :aria-pressed="docked ? 'true' : 'false'"
          data-testid="entity-peek-dock-btn"
          @click="$emit('toggle-docked')"
        >
          <span>{{ docked ? "Undock" : "Dock on desktop" }}</span>
        </button>
        <button
          type="button"
          class="entity-peek-header__close-btn"
          aria-label="Close drawer"
          @click="$emit('close')"
        >
          <X
            :size="16"
            :stroke-width="1.75"
            aria-hidden="true"
            focusable="false"
          />
        </button>
      </div>
    </div>
    <div v-if="historyCount > 0" class="entity-peek-header__back">
      <button
        type="button"
        class="entity-peek-header__back-btn"
        data-testid="entity-peek-back-btn"
        @click="$emit('step-back')"
      >
        <ChevronLeft
          :size="15"
          :stroke-width="1.75"
          aria-hidden="true"
          focusable="false"
        />
        <span>Previous ({{ historyCount }})</span>
      </button>
    </div>
  </header>
</template>

<script setup lang="ts">
import { ChevronLeft, X } from "lucide-vue-next";

defineProps<{
  titleId: string;
  title: string;
  subtitle: string;
  docked: boolean;
  openedOverModal: boolean;
  historyCount: number;
}>();

defineEmits<{
  (e: "toggle-docked"): void;
  (e: "close"): void;
  (e: "step-back"): void;
}>();
</script>
