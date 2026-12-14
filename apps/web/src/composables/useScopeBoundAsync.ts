import type { Pinia } from "pinia";
import {
  getWorkspaceScopeEpoch,
  getWorkspaceScopeSignal,
  isScopeEpochCurrent,
} from "../stores/workspaceScopeEpoch";

export interface ScopeBoundAsyncContext {
  signal: AbortSignal;
  epoch: number;
  isCurrent: () => boolean;
}

export interface ScopeBoundAsyncOptions {
  pinia?: Pinia;
  controller?: AbortController;
  signal?: AbortSignal;
  beforeAwait?: () => void;
  isStillValid?: () => boolean;
}

export type ScopeBoundAsyncResult<T> =
  | { committed: true; aborted: false; epoch: number; value: T }
  | { committed: false; aborted: true; epoch: number };

export const isAbortError = (error: unknown): boolean =>
  Boolean(
    error &&
    typeof error === "object" &&
    (error as { name?: unknown }).name === "AbortError"
  );

function linkSignals(
  scopeSignal: AbortSignal,
  extras: Array<AbortSignal | undefined>
): { signal: AbortSignal; cleanup: () => void } {
  const sources = [
    scopeSignal,
    ...extras.filter((s): s is AbortSignal => Boolean(s)),
  ];
  if (sources.length === 1) return { signal: scopeSignal, cleanup: () => {} };
  const combined = new AbortController();
  const aborted = sources.find((s) => s.aborted);
  if (aborted) {
    combined.abort(aborted.reason);
    return { signal: combined.signal, cleanup: () => {} };
  }
  const onAbort = (s: AbortSignal) => () => {
    if (!combined.signal.aborted) combined.abort(s.reason);
  };
  const listeners = sources.map((s) => {
    const h = onAbort(s);
    s.addEventListener("abort", h, { once: true });
    return [s, h] as const;
  });
  return {
    signal: combined.signal,
    cleanup: () =>
      listeners.forEach(([s, h]) => s.removeEventListener("abort", h)),
  };
}

export async function runInActiveClinicalScope<T>(
  options: ScopeBoundAsyncOptions,
  task: (context: ScopeBoundAsyncContext) => Promise<T>
): Promise<ScopeBoundAsyncResult<T>> {
  const {
    pinia,
    controller,
    signal: callerSignal,
    beforeAwait,
    isStillValid,
  } = options;
  const epoch = getWorkspaceScopeEpoch(pinia);
  const scopeSignal = getWorkspaceScopeSignal(pinia);
  const linked = linkSignals(scopeSignal, [controller?.signal, callerSignal]);
  const isCurrent = () =>
    isScopeEpochCurrent(epoch, pinia) &&
    !scopeSignal.aborted &&
    !linked.signal.aborted &&
    (!isStillValid || isStillValid());

  beforeAwait?.();
  if (!isCurrent()) {
    linked.cleanup();
    return { committed: false, aborted: true, epoch };
  }

  try {
    const value = await task({ signal: linked.signal, epoch, isCurrent });
    return isCurrent()
      ? { committed: true, aborted: false, epoch, value }
      : { committed: false, aborted: true, epoch };
  } catch (error) {
    if (!isCurrent() || (isAbortError(error) && linked.signal.aborted)) {
      return { committed: false, aborted: true, epoch };
    }
    throw error;
  } finally {
    linked.cleanup();
  }
}

export function createScopeBoundRunner() {
  let active: AbortController | null = null;
  const abortActive = () => {
    if (active && !active.signal.aborted)
      active.abort("superseded-by-newer-request");
    active = null;
  };
  return {
    cancel: abortActive,
    async run<T>(
      options: Omit<ScopeBoundAsyncOptions, "controller">,
      task: (context: ScopeBoundAsyncContext) => Promise<T>
    ): Promise<ScopeBoundAsyncResult<T>> {
      abortActive();
      const controller = new AbortController();
      active = controller;
      try {
        return await runInActiveClinicalScope({ ...options, controller }, task);
      } finally {
        if (active === controller) active = null;
      }
    },
  };
}
