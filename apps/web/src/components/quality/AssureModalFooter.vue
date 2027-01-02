<script setup lang="ts">
defineProps<{
  submitting?: boolean;
  submitLabel: string;
  submittingLabel?: string;
}>();

const emit = defineEmits<{
  (e: "cancel"): void;
}>();
</script>

<template>
  <div class="assure-modal-footer">
    <button type="button" class="assure-btn" @click="emit('cancel')">
      Cancel
    </button>
    <button
      type="submit"
      class="assure-btn assure-btn-primary"
      :disabled="submitting"
    >
      {{ submitting && submittingLabel ? submittingLabel : submitLabel }}
    </button>
  </div>
</template>
