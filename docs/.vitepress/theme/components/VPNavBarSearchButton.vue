<script setup>
import { createSearchTranslate } from "vitepress/dist/client/theme-default/support/translation";

const props = defineProps({
  text: {
    type: String,
    default: "",
  },
  ariaLabel: {
    type: String,
    default: "",
  },
});

const defaultTranslations = {
  button: {
    buttonText: "Search",
  },
};

const translate = createSearchTranslate(defaultTranslations);
</script>

<template>
  <button type="button" class="DocSearch DocSearch-Button">
    <span class="DocSearch-Button-Container">
      <span
        class="vpi-search vp-icon DocSearch-Search-Icon"
        aria-hidden="true"
      />
      <span class="DocSearch-Button-Placeholder">{{
        props.text || translate("button.buttonText")
      }}</span>
    </span>
    <span class="DocSearch-Button-Keys" aria-hidden="true">
      <kbd class="DocSearch-Button-Key" />
      <kbd class="DocSearch-Button-Key" />
    </span>
  </button>
</template>
