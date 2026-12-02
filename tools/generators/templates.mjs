export const templates = {
  module: () => ({
    path: "index.ts",
    source: `// Export only this module's public contracts here.\nexport {};`,
  }),
  component: (name) => ({
    path: `components/${name}.vue`,
    source: `
<script setup lang="ts">
defineProps<{ label: string }>();
</script>

<template>
  <span>{{ label }}</span>
</template>`,
  }),
  composable: (name) => ({
    path: `composables/use${name}.ts`,
    source: `
import { computed, ref } from "vue";

export function use${name}() {
  const value = ref("");
  const isEmpty = computed(() => value.value.trim().length === 0);
  return { value, isEmpty };
}`,
  }),
  workflow: (name) => ({
    path: `domain/${name}Workflow.ts`,
    source: `
export type ${name}State =
  | { status: "idle" }
  | { status: "running" }
  | { status: "completed"; revision: string }
  | { status: "failed"; message: string };

export type ${name}Event =
  | { type: "start" }
  | { type: "confirm"; revision: string }
  | { type: "reject"; message: string };

export function transition${name}(state: ${name}State, event: ${name}Event): ${name}State {
  if (state.status === "idle" && event.type === "start") {
    return { status: "running" };
  }
  if (state.status === "running" && event.type === "confirm") {
    return { status: "completed", revision: event.revision };
  }
  if (state.status === "running" && event.type === "reject") {
    return { status: "failed", message: event.message };
  }
  return state;
}`,
  }),
  "form-field": (name) => ({
    path: `components/${name}.vue`,
    source: `
<script setup lang="ts">
import { ClinicalTextField } from "ui/clinical";

defineProps<{ id: string; label: string; modelValue: string }>();
const emit = defineEmits<{ "update:modelValue": [value: string] }>();
</script>

<template>
  <ClinicalTextField
    :id="id"
    :label="label"
    :model-value="modelValue"
    @update:model-value="emit('update:modelValue', $event)"
  />
</template>`,
  }),
  "api-adapter": (name) => ({
    path: `api/${name}Adapter.ts`,
    source: `
export interface ${name}Port<TResult> {
  load(signal: AbortSignal): Promise<TResult>;
}

export function create${name}Adapter<TResult>(
  request: (signal: AbortSignal) => Promise<TResult>
): ${name}Port<TResult> {
  return { load: request };
}`,
  }),
};
