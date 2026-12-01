<template>
  <div
    class="app-shell"
    :style="{ '--shell-header-height': `${effectiveHeaderHeight}px` }"
  >
    <a
      v-if="hasStudyWorkspace"
      id="skip-to-workspace"
      href="#canvas-workspace"
      class="skip-link"
      @click.prevent="focusSkipTarget('canvas-workspace')"
      >Skip to workspace</a
    >
    <a
      href="#main-content"
      class="skip-link"
      @click.prevent="focusSkipTarget('main-content')"
      >Skip to main content</a
    >

    <div
      v-if="isDemoBuild()"
      id="staff-demo-banner"
      class="shell-demo-banner"
      role="region"
      aria-label="Interactive demo navigation"
    >
      <p class="shell-demo-banner-copy">
        <strong>Demo Mode:</strong> Synthetic clinical workspace data. Changes
        stay in this browser session.
      </p>
      <nav class="shell-demo-banner-links" aria-label="Co-hosted demo surfaces">
        <a
          id="staff-demo-link-docs"
          href="/cadence-clinical/"
          class="shell-demo-banner-link"
        >
          Documentation Portal
        </a>
        <span class="shell-demo-banner-sep" aria-hidden="true">&middot;</span>
        <a
          id="staff-demo-link-participant"
          href="/cadence-clinical/subject-portal/"
          class="shell-demo-banner-link"
        >
          Participant Demo
        </a>
      </nav>
    </div>

    <component
      :is="loadedAuthChromeModule.AuthenticatedWorkspaceTopChrome"
      v-if="showAuthenticatedChrome"
      ref="authChromeRef"
      :overlay-state="overlayState"
      @menu-change="onMenuStateChange"
    >
      <template #theme-toggle>
        <ClinicalThemeToggle
          id="btn-theme-toggle"
          density="compact"
          :show-label="false"
        />
      </template>
    </component>

    <header v-else ref="publicHeaderRef" class="app-header">
      <div class="header-left">
        <router-link to="/login" class="brand-link">
          <span class="brand-mark" aria-hidden="true">◆</span>
          <div class="header-title-area">
            <span class="brand-title">Cadence Clinical</span>
          </div>
        </router-link>
      </div>

      <div class="header-controls">
        <router-link
          id="nav-public-plans"
          to="/plans"
          class="shell-control-btn"
        >
          Plans
        </router-link>
        <button
          v-if="!authStore.isDemoMode"
          id="btn-register"
          type="button"
          class="btn btn-sm btn-secondary"
          @click="handleRegister"
        >
          Start trial
        </button>
        <button
          id="btn-login"
          type="button"
          class="btn btn-sm btn-primary"
          @click="handleLogin"
        >
          Sign in
        </button>
        <ClinicalThemeToggle
          id="btn-theme-toggle"
          density="compact"
          :show-label="false"
        />
      </div>

      <div
        class="sr-only-status-alerts"
        role="status"
        aria-live="polite"
        aria-atomic="true"
      ></div>
    </header>

    <main
      id="main-content"
      class="shell-main"
      :class="{ 'shell-main-canvas': isCanvasRoute }"
      tabindex="-1"
    >
      <slot />
    </main>

    <component
      :is="loadedAuthChromeModule.AuthenticatedWorkspaceOverlays"
      v-if="
        loadedAuthChromeModule &&
        (showAuthenticatedChrome || overlayState.hasActivatedSignOutModal)
      "
      :overlay-state="overlayState"
    />
  </div>
</template>

<script setup>
import { computed, defineAsyncComponent, provide, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { useAuthStore } from "../stores/auth";
import { isDemoBuild } from "../utils/demoMode.js";
import { useAppShellChromeAndSession } from "./shell/useAppShellChromeAndSession.js";

const ClinicalThemeToggle = defineAsyncComponent(
  () => import("./ShellThemeToggle.vue")
);

provide("inAppShell", true);

const authStore = useAuthStore();
const route = useRoute();
const router = useRouter();
const publicHeaderRef = ref(null);
const authChromeRef = ref(null);

const isCanvasRoute = computed(
  () =>
    route?.name === "study" ||
    Boolean(route?.path && route.path.startsWith("/studies"))
);
const hasStudyWorkspace = computed(
  () =>
    route?.name === "study" &&
    typeof route?.params?.studyCode === "string" &&
    Boolean(route.params.studyCode.trim())
);

const {
  loadedAuthChromeModule,
  showAuthenticatedChrome,
  overlayState,
  effectiveHeaderHeight,
  focusSkipTarget,
  onMenuStateChange,
  handleLogin,
  handleRegister,
} = useAppShellChromeAndSession({
  authStore,
  route,
  router,
  publicHeaderRef,
  authChromeRef,
});
</script>

<style scoped>
.app-shell {
  display: flex;
  flex-direction: column;
  min-height: 100vh;
  background: var(--semantic-color-surface-muted);
  color: var(--text-main);
}

.skip-link {
  position: absolute;
  left: -9999px;
  top: auto;
  width: 1px;
  height: 1px;
  overflow: hidden;
}

.skip-link:focus {
  position: fixed;
  top: 8px;
  left: 16px;
  width: auto;
  height: auto;
  padding: 8px 14px;
  background: var(--semantic-color-surface-inverse);
  color: var(--semantic-color-text-inverse);
  border-radius: 6px;
  font-weight: 600;
  text-decoration: none;
  z-index: 100;
}

.shell-demo-banner {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px 16px;
  padding: 6px 20px;
  background-color: var(--semantic-color-warning-bg);
  color: var(--semantic-color-warning);
  border-bottom: 1px solid var(--semantic-color-warning);
  font-size: 0.8125rem;
  font-weight: 600;
}

.shell-demo-banner-copy {
  margin: 0;
}

.shell-demo-banner-links {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
}

.shell-demo-banner-link {
  display: inline-flex;
  align-items: center;
  min-height: var(--semantic-control-target-min, 24px);
  padding: 2px 6px;
  border-radius: var(--semantic-radius-sm, 6px);
  color: var(--semantic-color-warning);
  font-weight: 700;
  text-decoration: underline;
  text-underline-offset: 2px;
  white-space: nowrap;
}

.shell-demo-banner-link:hover {
  background-color: var(--semantic-color-warning-bg-badge);
}

.shell-demo-banner-sep {
  color: var(--semantic-color-warning);
}

.shell-main {
  flex: 1;
  width: 100%;
  min-width: 0;
  max-width: 1440px;
  margin: 0 auto;
  padding: 20px 24px;
  box-sizing: border-box;
}

.shell-main:focus:not(:focus-visible) {
  outline: none;
}

.shell-main.shell-main-canvas {
  max-width: none;
  padding: 0;
  overflow: visible;
}

@media (max-width: 640px) {
  .shell-main:not(.shell-main-canvas) {
    padding: 16px 12px;
  }
}
</style>

<style scoped src="./shell/appShellHeaderBase.css"></style>
