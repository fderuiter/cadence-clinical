<template>
  <div class="blueprint-drawer-actions">
    <button
      :id="submitId"
      type="submit"
      class="btn blueprint-primary-btn"
      :disabled="submitDisabled"
    >
      {{ pending ? pendingLabel : submitLabel }}
    </button>
    <button
      type="button"
      class="btn btn-secondary"
      :disabled="pending"
      @click="emit('close')"
    >
      Cancel
    </button>
  </div>
</template>

<script setup lang="ts">
defineProps<{
  submitId: string;
  submitLabel: string;
  pendingLabel: string;
  pending: boolean;
  submitDisabled: boolean;
}>();

const emit = defineEmits<{
  close: [];
}>();
</script>
