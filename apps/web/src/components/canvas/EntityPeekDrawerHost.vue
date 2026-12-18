<template>
  <ClinicalDrawer
    :model-value="state.open"
    :title="drawerTitle"
    :subtitle="drawerSubtitle"
    width="480px"
    :docked="effectiveDocked"
    :overlay-class="'entity-peek-drawer-overlay'"
    :panel-class="'entity-peek-drawer-panel'"
    :close-on-backdrop="true"
    :close-on-escape="true"
    :restore-focus="restoreFocusTarget"
    fallback-focus="#btn-open-palette"
    @close="closePeek"
    @update:model-value="(val) => !val && closePeek()"
  >
    <template #header="{ close, titleId }">
      <PeekDrawerHeader
        :title-id="titleId"
        :title="drawerTitle"
        :subtitle="drawerSubtitle"
        :docked="Boolean(state.docked)"
        :opened-over-modal="Boolean(state.openedOverModal)"
        :history-count="state.history.length"
        @toggle-docked="toggleDocked"
        @close="close"
        @step-back="stepBack"
      />
    </template>

    <div
      v-if="resolved"
      class="entity-peek-host"
      data-testid="entity-peek-drawer"
    >
      <PeekDrawerStatePanel
        v-if="panelStateMode"
        :mode="panelStateMode"
        :preserved-scope-label="preservedScopeLabel"
        :error-message="errorMessage"
        @retry="onRetry"
      />
      <SubjectPeekPresenter
        v-else-if="payload?.category === 'subject'"
        :data="payload.data"
        @inspect-entity="onInspectNestedEntity"
      />
      <SitePeekPresenter
        v-else-if="payload?.category === 'site'"
        :data="payload.data"
      />
      <ProtocolPeekPresenter
        v-else-if="payload?.category === 'protocol'"
        :data="payload.data"
        @inspect-entity="onInspectNestedEntity"
      />
      <GenericPeekPresenter
        v-else
        :data="resolvedGenericData"
        :preserved-scope-label="preservedScopeLabel"
        :summary="resolved.summary"
      />
    </div>

    <template v-if="resolved?.fullViewLocation && accessState === 'ok'" #footer>
      <div class="entity-peek-footer">
        <router-link
          v-if="resolved.contextLinkLabel"
          v-slot="{ href, navigate }"
          custom
          :to="resolved.fullViewLocation"
        >
          <a
            :href="href"
            :data-testid="
              resolved.contextLinkTestId || 'entity-peek-context-link'
            "
            class="entity-peek-footer__cta"
            @click="onFollowContextLink($event, navigate)"
          >
            {{ resolved.contextLinkLabel }}
          </a>
        </router-link>
        <button
          v-else
          type="button"
          class="entity-peek-footer__cta"
          data-testid="entity-peek-full-view-btn"
          @click="openFullView"
        >
          Open full view
        </button>
        <p class="entity-peek-footer__hint">Esc to close and return focus</p>
      </div>
    </template>
  </ClinicalDrawer>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { getActivePinia } from "pinia";
import { useRoute, useRouter } from "vue-router";
import { ClinicalDrawer } from "ui/components";
import { resolveEntityPeek } from "../../canvas/entityPeekResolver";
import {
  closeGovernanceDrawers,
  deriveHydratedScope,
  derivePeekDrawerSubtitle,
  derivePeekDrawerTitle,
  formatPreservedScopeLabel,
  resolvePeekRestoreFocus,
} from "../../canvas/peek/peekHostHelpers";
import { resolveWorkspaceNavigationScope } from "../../canvas/paletteScope";
import { useActiveStudyScope } from "../../composables/useActiveStudyScope";
import {
  getEntityPeekTriggerEl,
  useEntityPeekDrawer,
} from "../../composables/useEntityPeekDrawer";
import { useEntityPeekQuery } from "../../composables/useEntityPeekQuery";
import { useStudyCanvasStore } from "../../stores/studyCanvas";
import GenericPeekPresenter from "./peek/GenericPeekPresenter.vue";
import PeekDrawerHeader from "./peek/PeekDrawerHeader.vue";
import PeekDrawerStatePanel from "./peek/PeekDrawerStatePanel.vue";
import ProtocolPeekPresenter from "./peek/ProtocolPeekPresenter.vue";
import SitePeekPresenter from "./peek/SitePeekPresenter.vue";
import SubjectPeekPresenter from "./peek/SubjectPeekPresenter.vue";
import "./peek/peekPresenter.css";

const route = useRoute();
const router = useRouter();
const { activeStudyCode } = useActiveStudyScope();
const activeCanvasStore = computed(() => {
  const pinia = getActivePinia();
  return pinia ? useStudyCanvasStore(pinia) : null;
});
const { state, openPeek, closePeek, stepBack, toggleDocked } =
  useEntityPeekDrawer();

const effectiveDocked = computed(
  () => Boolean(state.docked) && !state.openedOverModal
);
const workspaceScope = computed(() =>
  resolveWorkspaceNavigationScope(
    route,
    activeCanvasStore.value,
    undefined,
    activeStudyCode.value
  )
);
const effectiveStudyCode = computed(
  () => state.current?.studyCode || workspaceScope.value.studyCode || ""
);
const currentNodeRef = computed(() => state.current?.nodeRef || "");
const currentFallbackLabel = computed(() => state.current?.label || "");

const baseResolved = computed(() =>
  currentNodeRef.value
    ? resolveEntityPeek(
        currentNodeRef.value,
        (route?.query || {}) as Record<string, unknown>,
        {
          studyCode: effectiveStudyCode.value,
          workspaceScope: workspaceScope.value,
        }
      )
    : null
);
const entityCategory = computed(
  () => baseResolved.value?.entityCategory ?? "generic"
);
const kindLabel = computed(
  () => baseResolved.value?.kindLabel ?? "Clinical record"
);
const queryEnabled = computed(() =>
  Boolean(state.open && currentNodeRef.value)
);

const {
  data: payload,
  isPending,
  isError,
  error,
  refetch,
} = useEntityPeekQuery({
  nodeRef: currentNodeRef,
  category: entityCategory,
  studyCode: effectiveStudyCode,
  fallbackLabel: currentFallbackLabel,
  kindLabel,
  enabled: queryEnabled,
});

const accessState = computed(() => payload.value?.data.accessState ?? "ok");
const panelStateMode = computed<
  "loading" | "error" | "masked" | "unauthorized" | null
>(() => {
  if (isPending.value) return "loading";
  if (isError.value) return "error";
  if (accessState.value === "masked" || accessState.value === "unauthorized") {
    return accessState.value;
  }
  return null;
});

const resolved = computed(() => {
  if (!currentNodeRef.value) return null;
  const hydrated = deriveHydratedScope(
    payload.value,
    effectiveStudyCode.value,
    workspaceScope.value.siteId || ""
  );
  return resolveEntityPeek(
    currentNodeRef.value,
    (route?.query || {}) as Record<string, unknown>,
    {
      studyCode: hydrated.studyCode,
      siteCode: hydrated.siteCode,
      workspaceScope: workspaceScope.value,
    }
  );
});

const resolvedGenericData = computed(() => {
  if (payload.value?.category === "generic") return payload.value.data;
  return {
    accessState: "ok" as const,
    title: resolved.value?.title || "Record Inspector",
    kindLabel: resolved.value?.kindLabel || "Clinical record",
    statusLabel: "",
    studyCode: effectiveStudyCode.value,
    siteCode: "",
  };
});

const drawerTitle = computed(() =>
  derivePeekDrawerTitle(
    payload.value,
    state.current?.label,
    resolved.value?.title,
    resolved.value?.kindLabel
  )
);

const drawerSubtitle = computed(() =>
  derivePeekDrawerSubtitle(payload.value, resolved.value?.kindLabel)
);

const errorMessage = computed(() =>
  error.value instanceof Error && error.value.message
    ? error.value.message
    : "The clinical service did not respond. Retry to reload this record."
);

const preservedScopeLabel = computed(() =>
  formatPreservedScopeLabel(
    workspaceScope.value,
    (route?.query || {}) as Record<string, unknown>
  )
);

const restoreFocusTarget = () =>
  resolvePeekRestoreFocus(getEntityPeekTriggerEl());
const onRetry = () => {
  void refetch();
};
const onInspectNestedEntity = (next: {
  nodeRef: string;
  label?: string;
  studyCode?: string;
}) => openPeek(next);

function onFollowContextLink(
  event: MouseEvent,
  navigate: (e?: MouseEvent) => Promise<unknown>
) {
  closeGovernanceDrawers();
  void navigate(event);
  closePeek();
}

function openFullView() {
  if (!resolved.value?.fullViewLocation) return;
  closeGovernanceDrawers();
  router.push(resolved.value.fullViewLocation);
  closePeek();
}
</script>

<style scoped>
:deep(.entity-peek-drawer-overlay) {
  z-index: 10005; /* deid-ignore: CSS stacking z-index, not a postal code */
}
:deep(.entity-peek-drawer-panel) {
  box-shadow: var(--shadow-drawer-right, var(--shadow-drawer-left));
}
</style>
