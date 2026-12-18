<template>
  <ClinicalThemeToggle v-bind="$attrs" />
</template>

<script setup>
import { ClinicalThemeToggle } from "ui/components";

defineOptions({ inheritAttrs: false });
</script>
