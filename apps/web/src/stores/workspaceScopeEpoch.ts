import { readonly, ref, type Ref } from "vue";
import { getActivePinia, type Pinia } from "pinia";

export type WorkspaceScopeEpochListener = (
  epoch: number,
  signal: AbortSignal
) => void;

interface WorkspaceScopeEpochState {
  epoch: number;
  epochRef: Ref<number>;
  controller: AbortController;
  listeners: Set<WorkspaceScopeEpochListener>;
}

const epochStateByPinia = new WeakMap<Pinia, WorkspaceScopeEpochState>();
const globalEpochListeners = new Set<WorkspaceScopeEpochListener>();
const fallbackEpochState: WorkspaceScopeEpochState = {
  epoch: 1,
  epochRef: ref(1),
  controller: new AbortController(),
  listeners: new Set(),
};

function getOrCreateEpochState(pinia?: Pinia): WorkspaceScopeEpochState {
  const active = pinia ?? getActivePinia();
  if (!active) {
    return fallbackEpochState;
  }
  let state = epochStateByPinia.get(active);
  if (!state) {
    state = {
      epoch: 1,
      epochRef: ref(1),
      controller: new AbortController(),
      listeners: new Set(),
    };
    epochStateByPinia.set(active, state);
  }
  return state;
}

/** Monotonic scope epoch incremented on every study, site, subject, visit, or persona transition. */
export function getWorkspaceScopeEpoch(pinia?: Pinia): number {
  return getOrCreateEpochState(pinia).epoch;
}

/** AbortSignal tied to the current workspace scope epoch; aborted immediately on scope switch or clear. */
export function getWorkspaceScopeSignal(pinia?: Pinia): AbortSignal {
  return getOrCreateEpochState(pinia).controller.signal;
}

/** Returns true iff the captured epoch is still the active workspace scope epoch. */
export function isScopeEpochCurrent(epoch: number, pinia?: Pinia): boolean {
  return getOrCreateEpochState(pinia).epoch === epoch;
}

/** Read-only reactive ref reflecting the active workspace scope epoch for TanStack Query keys and watchers. */
export function useWorkspaceScopeEpochRef(
  pinia?: Pinia
): Readonly<Ref<number>> {
  return readonly(getOrCreateEpochState(pinia).epochRef);
}

/**
 * Subscribes to workspace scope epoch transitions.
 * When `pinia` is provided, listens only to that Pinia instance; when omitted, listens globally across
 * Pinia instances (safe for module-level subscribers such as the TanStack Query entity peek client).
 */
export function onWorkspaceScopeEpochChange(
  listener: WorkspaceScopeEpochListener,
  pinia?: Pinia
): () => void {
  if (pinia) {
    const state = getOrCreateEpochState(pinia);
    state.listeners.add(listener);
    return () => {
      state.listeners.delete(listener);
    };
  }
  globalEpochListeners.add(listener);
  return () => {
    globalEpochListeners.delete(listener);
  };
}

/** Advances the scope epoch, aborts in-flight requests bound to the superseded scope, and notifies listeners. */
export function advanceWorkspaceScopeEpoch(pinia?: Pinia): {
  epoch: number;
  signal: AbortSignal;
} {
  const state = getOrCreateEpochState(pinia);
  const previousController = state.controller;
  state.epoch += 1;
  state.epochRef.value = state.epoch;
  state.controller = new AbortController();
  if (!previousController.signal.aborted) {
    previousController.abort("workspace-scope-changed");
  }
  const nextEpoch = state.epoch;
  const nextSignal = state.controller.signal;
  for (const listener of state.listeners) {
    try {
      listener(nextEpoch, nextSignal);
    } catch {
      // Keep epoch notification resilient if one subscriber throws.
    }
  }
  for (const listener of globalEpochListeners) {
    try {
      listener(nextEpoch, nextSignal);
    } catch {
      // Keep epoch notification resilient if one subscriber throws.
    }
  }
  return { epoch: nextEpoch, signal: nextSignal };
}
