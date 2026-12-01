<script>
import { defineLazyOverlay } from "../../utils/lazyOverlay.js";

const OnboardingTour = defineLazyOverlay(() => import("../OnboardingTour.vue"));
const OnboardingChecklistDrawer = defineLazyOverlay(
  () => import("../OnboardingChecklistDrawer.vue")
);
const CommandPaletteOverlay = defineLazyOverlay(
  () => import("../CommandPaletteOverlay.vue")
);
const SignOutConfirmModal = defineLazyOverlay(
  () => import("./LazySignOutConfirmModal.js")
);
</script>

<script setup>
import { computed } from "vue";
import { useAuthStore } from "../../stores/auth";

const props = defineProps({
  overlayState: {
    type: Object,
    required: true,
  },
});

const authStore = useAuthStore();

const signOutModalOpen = computed({
  get: () => Boolean(props.overlayState.isSignOutConfirmOpen),
  set: (nextValue) => {
    const state = props.overlayState;
    state.isSignOutConfirmOpen = Boolean(nextValue);
  },
});

function onChecklistMountedOpen() {
  const state = props.overlayState;
  state.pendingChecklistOpen = false;
}

function closeCommandPalette() {
  const state = props.overlayState;
  state.isCommandPaletteOpen = false;
}
</script>

<template>
  <OnboardingTour
    v-if="
      overlayState.showOnboardingTour && overlayState.hasActivatedOnboardingTour
    "
    :active-tab="overlayState.activeTab"
  />
  <OnboardingChecklistDrawer
    v-if="authStore.isAuthenticated && overlayState.hasActivatedChecklistDrawer"
    :open-on-mount="overlayState.pendingChecklistOpen"
    @mounted-open="onChecklistMountedOpen"
  />
  <CommandPaletteOverlay
    v-if="authStore.isAuthenticated && overlayState.hasActivatedCommandPalette"
    :is-open="overlayState.isCommandPaletteOpen && authStore.isAuthenticated"
    @close="closeCommandPalette"
  />
  <SignOutConfirmModal
    v-if="overlayState.hasActivatedSignOutModal"
    id="shell-signout-confirm-modal"
    v-model="signOutModalOpen"
    @confirm="overlayState.confirmSignOut"
    @cancel="overlayState.cancelSignOut"
  />
</template>
