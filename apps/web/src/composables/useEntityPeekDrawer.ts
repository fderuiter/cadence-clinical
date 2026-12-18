import { reactive, readonly } from "vue";
import { hasActiveModalFocusTrap } from "ui/composables";
import { registerEntityPeekHandler } from "ui/components";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";

export interface PeekItem {
  nodeRef: string;
  label?: string;
  studyCode?: string;
  triggerEl?: HTMLElement | null;
}

const state = reactive({
  open: false,
  docked: false,
  openedOverModal: false,
  current: null as PeekItem | null,
  history: [] as PeekItem[],
  triggerEl: null as HTMLElement | null,
});

let rawTriggerEl: HTMLElement | null = null;

export function getEntityPeekTriggerEl(): HTMLElement | null {
  return rawTriggerEl;
}

const cachePurgers = new Set<() => void>();
let registered = false;
let sessionCleanupsRegistered = false;

function resolveValidTriggerEl(
  candidate?: HTMLElement | null
): HTMLElement | null {
  if (candidate && candidate instanceof HTMLElement) {
    return candidate;
  }
  if (typeof document !== "undefined") {
    const active = document.activeElement;
    if (
      active instanceof HTMLElement &&
      active !== document.body &&
      active !== document.documentElement
    ) {
      return active;
    }
    const paletteBtn = document.getElementById("btn-open-palette");
    if (paletteBtn instanceof HTMLElement) {
      return paletteBtn;
    }
  }
  return null;
}

export function registerEntityPeekCachePurger(purger: () => void): () => void {
  if (typeof purger === "function") {
    cachePurgers.add(purger);
  }
  return () => {
    cachePurgers.delete(purger);
  };
}

export function purgeEntityPeekCaches() {
  for (const purger of cachePurgers) {
    try {
      purger();
    } catch {
      // Ignore cache clear failures during session teardown
    }
  }
}

export function resetEntityPeekDrawer() {
  state.open = false;
  state.docked = false;
  state.openedOverModal = false;
  state.current = null;
  state.history = [];
  state.triggerEl = null;
  rawTriggerEl = null;
  purgeEntityPeekCaches();
}

function ensureSessionCleanupsRegistered() {
  if (sessionCleanupsRegistered) return;
  sessionCleanupsRegistered = true;
  registerLogoutCleanup(resetEntityPeekDrawer);
  registerSessionCacheClearHandler(() => {
    resetEntityPeekDrawer();
  });
}

ensureSessionCleanupsRegistered();

export function openEntityPeekDrawer(item: PeekItem) {
  const rawRef = (item?.nodeRef || "").trim();
  if (!rawRef || rawRef.startsWith("masked:")) {
    return;
  }
  if (!state.open) {
    state.openedOverModal = hasActiveModalFocusTrap();
    const resolvedTrigger = resolveValidTriggerEl(item.triggerEl);
    rawTriggerEl = resolvedTrigger;
    state.triggerEl = resolvedTrigger;
  } else if (!rawTriggerEl && item.triggerEl) {
    const resolvedTrigger = resolveValidTriggerEl(item.triggerEl);
    rawTriggerEl = resolvedTrigger;
    state.triggerEl = resolvedTrigger;
  }
  if (state.current && state.current.nodeRef !== rawRef) {
    state.history = [...state.history.slice(-7), state.current];
  }
  state.current = {
    nodeRef: rawRef,
    label: item.label,
    studyCode: item.studyCode,
  };
  state.open = true;
}

export function closeEntityPeekDrawer() {
  state.open = false;
  state.openedOverModal = false;
}

export function stepBackEntityPeekDrawer() {
  const prev = state.history[state.history.length - 1];
  if (prev) {
    state.history = state.history.slice(0, -1);
    state.current = prev;
  } else {
    state.open = false;
  }
}

export function toggleEntityPeekDocked() {
  state.docked = !state.docked;
}

export function useEntityPeekDrawer() {
  ensureSessionCleanupsRegistered();
  if (!registered) {
    registerEntityPeekHandler((payload: Record<string, unknown>) => {
      const nodeRef =
        typeof payload?.nodeRef === "string" ? payload.nodeRef : "";
      const label =
        typeof payload?.label === "string" ? payload.label : undefined;
      const triggerEl =
        payload?.triggerEl instanceof HTMLElement ? payload.triggerEl : null;
      openEntityPeekDrawer({ nodeRef, label, triggerEl });
    });
    registered = true;
  }
  return {
    state: readonly(state),
    openPeek: openEntityPeekDrawer,
    closePeek: closeEntityPeekDrawer,
    resetPeek: resetEntityPeekDrawer,
    stepBack: stepBackEntityPeekDrawer,
    toggleDocked: toggleEntityPeekDocked,
  };
}
