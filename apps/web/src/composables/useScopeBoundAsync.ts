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
  /** Optional caller-owned AbortController aborted when superseded by a same-epoch re-invocation. */
  controller?: AbortController;
  /** Optional external AbortSignal to link alongside the active workspace scope signal. */
  signal?: AbortSignal;
  /** Synchronous hook executed before awaiting network I/O to eagerly clear prior-patient state. */
  beforeAwait?: () => void;
  /** Optional entity-identity predicate checked alongside epoch and abort state. */
  isStillValid?: () => boolean;
}

export type ScopeBoundAsyncResult<T> =
  | { committed: true; aborted: false; epoch: number; value: T }
  | { committed: false; aborted: true; epoch: number };

/** Returns true when `error` represents a standard fetch/AbortController cancellation. */
export function isAbortError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  return (error as { name?: unknown }).name === "AbortError";
}

function linkSignals(
  scopeSignal: AbortSignal,
  extraSignals: Array<AbortSignal | undefined>
): { signal: AbortSignal; cleanup: () => void } {
  const activeExtras = extraSignals.filter((s): s is AbortSignal => Boolean(s));
  if (activeExtras.length === 0) {
    return { signal: scopeSignal, cleanup: () => {} };
  }
  const combined = new AbortController();
  const sources = [scopeSignal, ...activeExtras];
  const alreadyAborted = sources.find((s) => s.aborted);
  if (alreadyAborted) {
    combined.abort(alreadyAborted.reason);
    return { signal: combined.signal, cleanup: () => {} };
  }
  const listeners = sources.map((source) => {
    const handler = () => {
      if (!combined.signal.aborted) {
        combined.abort(source.reason);
      }
    };
    source.addEventListener("abort", handler, { once: true });
    return { source, handler };
  });
  return {
    signal: combined.signal,
    cleanup: () => {
      for (const { source, handler } of listeners) {
        source.removeEventListener("abort", handler);
      }
    },
  };
}

/**
 * Executes an async clinical loader bound to the active workspace scope epoch and AbortSignal.
 */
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

  const isCurrent = (): boolean =>
    isScopeEpochCurrent(epoch, pinia) &&
    !scopeSignal.aborted &&
    !linked.signal.aborted &&
    (isStillValid ? isStillValid() : true);

  beforeAwait?.();

  if (!isCurrent()) {
    linked.cleanup();
    return { committed: false, aborted: true, epoch };
  }

  try {
    const value = await task({ signal: linked.signal, epoch, isCurrent });
    if (!isCurrent()) {
      return { committed: false, aborted: true, epoch };
    }
    return { committed: true, aborted: false, epoch, value };
  } catch (error) {
    if (!isCurrent() || (isAbortError(error) && linked.signal.aborted)) {
      return { committed: false, aborted: true, epoch };
    }
    throw error;
  } finally {
    linked.cleanup();
  }
}

/**
 * Creates a sequential runner for a single clinical loader that aborts any prior in-flight
 * call from the same loader before starting a new scope-bound execution.
 */
export function createScopeBoundRunner() {
  let activeController: AbortController | null = null;

  return {
    cancel(): void {
      if (activeController && !activeController.signal.aborted) {
        activeController.abort("superseded-by-newer-request");
      }
      activeController = null;
    },
    async run<T>(
      options: Omit<ScopeBoundAsyncOptions, "controller">,
      task: (context: ScopeBoundAsyncContext) => Promise<T>
    ): Promise<ScopeBoundAsyncResult<T>> {
      if (activeController && !activeController.signal.aborted) {
        activeController.abort("superseded-by-newer-request");
      }
      const controller = new AbortController();
      activeController = controller;
      try {
        return await runInActiveClinicalScope({ ...options, controller }, task);
      } finally {
        if (activeController === controller) {
          activeController = null;
        }
      }
    },
  };
}
