import { readonly, ref, type Ref } from "vue";
import { getActivePinia, type Pinia } from "pinia";

export type WorkspaceScopeEpochListener = (
  epoch: number,
  signal: AbortSignal
) => void;

interface EpochState {
  epoch: number;
  epochRef: Ref<number>;
  controller: AbortController;
  listeners: Set<WorkspaceScopeEpochListener>;
}

const newState = (): EpochState => ({
  epoch: 1,
  epochRef: ref(1),
  controller: new AbortController(),
  listeners: new Set(),
});

const byPinia = new WeakMap<Pinia, EpochState>();
const globalListeners = new Set<WorkspaceScopeEpochListener>();
const fallback = newState();

function stateFor(pinia?: Pinia): EpochState {
  const active = pinia ?? getActivePinia();
  if (!active) return fallback;
  let state = byPinia.get(active);
  if (!state) {
    state = newState();
    byPinia.set(active, state);
  }
  return state;
}

export const getWorkspaceScopeEpoch = (pinia?: Pinia): number =>
  stateFor(pinia).epoch;

export const getWorkspaceScopeSignal = (pinia?: Pinia): AbortSignal =>
  stateFor(pinia).controller.signal;

export const isScopeEpochCurrent = (epoch: number, pinia?: Pinia): boolean =>
  stateFor(pinia).epoch === epoch;

export const useWorkspaceScopeEpochRef = (
  pinia?: Pinia
): Readonly<Ref<number>> => readonly(stateFor(pinia).epochRef);

export function onWorkspaceScopeEpochChange(
  listener: WorkspaceScopeEpochListener,
  pinia?: Pinia
): () => void {
  const target = pinia ? stateFor(pinia).listeners : globalListeners;
  target.add(listener);
  return () => {
    target.delete(listener);
  };
}

export function advanceWorkspaceScopeEpoch(pinia?: Pinia): {
  epoch: number;
  signal: AbortSignal;
} {
  const state = stateFor(pinia);
  const prev = state.controller;
  const epoch = ++state.epoch;
  state.epochRef.value = epoch;
  state.controller = new AbortController();
  if (!prev.signal.aborted) prev.abort("workspace-scope-changed");
  const { signal } = state.controller;
  for (const set of [state.listeners, globalListeners]) {
    for (const listener of set) {
      try {
        listener(epoch, signal);
      } catch {
        // Isolate subscriber errors.
      }
    }
  }
  return { epoch, signal };
}
