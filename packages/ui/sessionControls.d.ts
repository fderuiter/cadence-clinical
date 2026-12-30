export const DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS: number;
export const WORKSPACE_SESSION_CHANNEL: string;
export const WORKSPACE_SESSION_STORAGE_KEY: string;

export interface CrossTabSessionEvent {
  type: string;
  reason: string;
  originTabId: string;
  timestampUtc: string;
}

export interface CrossTabSessionBus {
  channelName: string;
  storageKey: string;
  tabId: string;
  start: () => void;
  broadcast: (event: {
    type?: string;
    reason?: string;
  }) => CrossTabSessionEvent | null;
  subscribe: (listener: (event: CrossTabSessionEvent) => void) => () => void;
  dispose: () => void;
  isStarted: () => boolean;
}

export function createCrossTabSessionBus(options?: {
  channelName?: string;
  storageKey?: string;
  tabId?: string;
  onEvent?: (event: CrossTabSessionEvent) => void;
  windowTarget?: Window | null;
  broadcastChannelCtor?: typeof BroadcastChannel | null;
  storage?: Storage | null;
}): CrossTabSessionBus;

export interface PrivilegedIdleMonitor {
  timeoutMs: number;
  start: () => void;
  stop: () => void;
  recordActivity: () => void;
  isRunning: () => boolean;
  getRemainingMs: () => number;
}

export function createPrivilegedIdleMonitor(options?: {
  timeoutMs?: number;
  throttleMs?: number;
  onIdle?: (context: { reason: string; idleMs: number }) => void;
  activityEvents?: readonly string[];
  windowTarget?: Window | null;
  documentTarget?: Document | null;
  now?: () => number;
  setTimeoutImpl?: typeof setTimeout;
  clearTimeoutImpl?: typeof clearTimeout;
}): PrivilegedIdleMonitor;
