<script setup>
import { useData } from "vitepress/dist/client/theme-default/composables/data";
import VPNavMenuGroup from "vitepress/dist/client/theme-default/components/VPNavMenuGroup.vue";
import VPNavMenuLink from "vitepress/dist/client/theme-default/components/VPNavMenuLink.vue";

defineProps({
  screen: {
    type: Boolean,
    default: false,
  },
});

const { theme } = useData();
</script>

<template>
  <nav
    v-if="theme.nav"
    :aria-label="theme.navMenuLabel || 'Main Navigation'"
    class="VPNavMenu"
    :class="screen ? 'VPNavScreenMenu' : 'VPNavBarMenu'"
  >
    <template v-for="item in theme.nav" :key="JSON.stringify(item)">
      <VPNavMenuLink v-if="'link' in item" :item="item" :screen="screen" />
      <component
        :is="item.component"
        v-else-if="'component' in item"
        v-bind="item.props"
        :screen-menu="screen || undefined"
      />
      <VPNavMenuGroup v-else :item="item" :screen="screen" />
    </template>
  </nav>
</template>

<style scoped>
.VPNavBarMenu {
  display: none;
}

@media (min-width: 768px) {
  .VPNavBarMenu {
    display: flex;
    align-items: center;
  }
}
</style>
