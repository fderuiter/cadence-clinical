<script setup lang="ts">
import { computed } from "vue";

import ClinicalInput from "../components/clinical/ClinicalInput.vue";
import type { ClinicalFieldProps } from "./contracts";
import { parseClinicalDate } from "./field-values";
import type { ClinicalDateValue } from "./field-values";

const props = defineProps<
  ClinicalFieldProps & { modelValue: ClinicalDateValue }
>();
const emit = defineEmits<{ "update:modelValue": [value: ClinicalDateValue] }>();
const text = computed(() =>
  "text" in props.modelValue ? props.modelValue.text : ""
);
const errorText = computed(
  () =>
    props.error ??
    (props.modelValue.kind === "invalid"
      ? "Enter a valid date using one of the formats shown."
      : undefined)
);
</script>

<template>
  <ClinicalInput
    :id="id"
    :label="label"
    :model-value="text"
    :error="errorText"
    :disabled="disabled"
    :required="required"
    hint="Enter YYYY, YYYY-MM, or YYYY-MM-DD."
    :maxlength="10"
    tabular-nums
    @update:model-value="
      emit('update:modelValue', parseClinicalDate(String($event)))
    "
  />
</template>
