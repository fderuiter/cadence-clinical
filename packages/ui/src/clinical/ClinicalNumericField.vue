<script setup lang="ts">
import { computed } from "vue";

import ClinicalInput from "../components/clinical/ClinicalInput.vue";
import type { ClinicalFieldProps } from "./contracts";
import { numericMissingLabels, parseClinicalNumeric } from "./field-values";
import type { ClinicalNumericValue, NumericAbsence } from "./field-values";

const props = defineProps<
  ClinicalFieldProps & {
    modelValue: ClinicalNumericValue;
    unit: string;
    decimalPlaces: number;
    allowedAbsences?: readonly NumericAbsence[];
  }
>();
const emit = defineEmits<{
  "update:modelValue": [value: ClinicalNumericValue];
}>();

const labelWithUnit = computed(() => `${props.label} (${props.unit})`);
const text = computed(() =>
  "text" in props.modelValue ? props.modelValue.text : ""
);
const absent = computed(() => props.modelValue.kind in numericMissingLabels);
const selection = computed(() => (absent.value ? props.modelValue.kind : ""));
const choices = computed(() =>
  (props.allowedAbsences ?? []).map((value) => ({
    value,
    label: numericMissingLabels[value],
  }))
);
const errorText = computed(
  () =>
    props.error ??
    (props.modelValue.kind === "invalid"
      ? `Enter a number with up to ${props.decimalPlaces} decimal places.`
      : undefined)
);

function selectAbsence(value: unknown) {
  const choice = choices.value.find((option) => option.value === value);
  emit(
    "update:modelValue",
    choice ? { kind: choice.value } : { kind: "empty" }
  );
}
</script>

<template>
  <ClinicalInput
    :id="id"
    :label="labelWithUnit"
    :model-value="text"
    :error="errorText"
    :disabled="disabled || absent"
    :required="required && !absent"
    inputmode="decimal"
    tabular-nums
    @update:model-value="
      emit(
        'update:modelValue',
        parseClinicalNumeric(String($event), decimalPlaces)
      )
    "
  />
  <ClinicalInput
    v-if="choices.length"
    :id="`${id}-absence`"
    :label="`${label} availability`"
    :model-value="selection"
    :options="choices"
    :disabled="disabled"
    as="select"
    placeholder="Value recorded"
    @update:model-value="selectAbsence"
  />
</template>
