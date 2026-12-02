<script setup lang="ts">
import ClinicalInput from "../components/clinical/ClinicalInput.vue";
import type { ClinicalFieldProps } from "./contracts";

defineProps<
  ClinicalFieldProps & {
    modelValue: string;
    maxLength?: number;
    multiline?: boolean;
    hint?: string;
    format?: (text: string) => string;
  }
>();
const emit = defineEmits<{ "update:modelValue": [value: string] }>();
defineSlots<{ validation?(props: { message: string }): unknown }>();
</script>

<template>
  <ClinicalInput
    :id="id"
    :label="label"
    :model-value="modelValue"
    :as="multiline ? 'textarea' : 'input'"
    :maxlength="maxLength"
    :hint="hint"
    :error="error"
    :disabled="disabled"
    :required="required"
    @update:model-value="emit('update:modelValue', String($event))"
    @blur="format && emit('update:modelValue', format(modelValue))"
  >
    <template v-if="error && $slots.validation" #after-input>
      <slot name="validation" :message="error" />
    </template>
  </ClinicalInput>
</template>
