<script setup lang="ts">
import { computed } from "vue";

import ClinicalInput from "../components/clinical/ClinicalInput.vue";
import type { ClinicalCodeOption, ClinicalFieldProps } from "./contracts";

const props = defineProps<
  ClinicalFieldProps & {
    modelValue: string | null;
    options: readonly ClinicalCodeOption[];
  }
>();
const emit = defineEmits<{ "update:modelValue": [value: string | null] }>();
const choices = computed(() =>
  props.options.map(({ code, label, disabled }) => ({
    value: code,
    label,
    disabled,
  }))
);

function selectCode(value: unknown) {
  if (value === "") {
    emit("update:modelValue", null);
  } else if (
    props.options.some((option) => option.code === value && !option.disabled)
  ) {
    emit("update:modelValue", String(value));
  }
}
</script>

<template>
  <ClinicalInput
    :id="id"
    :label="label"
    :model-value="modelValue ?? ''"
    :options="choices"
    :error="error"
    :disabled="disabled"
    :required="required"
    as="select"
    placeholder="Select an option"
    @update:model-value="selectCode"
  />
</template>
