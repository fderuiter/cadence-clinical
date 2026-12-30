export const DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS = 900_000;
export const WORKSPACE_SESSION_CHANNEL = "cadence-workspace-session";
export const WORKSPACE_SESSION_STORAGE_KEY = "cadence-workspace-session:event";

function resolveLocalStorage(explicitStorage) {
  if (explicitStorage !== undefined) {
    return explicitStorage;
  }
  try {
    if (typeof window !== "undefined" && window.localStorage) {
      return window.localStorage;
    }
  } catch {
    // Ignore storage access errors in restricted sandboxes.
  }
  return null;
}

function generateTabId() {
  if (
    typeof crypto !== "undefined" &&
    typeof crypto.randomUUID === "function"
  ) {
    return `tab-${crypto.randomUUID()}`;
  }
  return `tab-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
}

function sanitizeCrossTabEvent(raw) {
  if (!raw || typeof raw !== "object") {
    return null;
  }
  const type = typeof raw.type === "string" ? raw.type.trim() : "";
  const originTabId =
    typeof raw.originTabId === "string" ? raw.originTabId.trim() : "";
  const timestampUtc =
    typeof raw.timestampUtc === "string" ? raw.timestampUtc.trim() : "";
  if (!type || !originTabId || !timestampUtc) {
    return null;
  }
  const reason =
    typeof raw.reason === "string" && raw.reason.trim()
      ? raw.reason.trim()
      : type;
  return {
    type,
    reason,
    originTabId,
    timestampUtc,
  };
}

/**
 * Creates an opt-in, host-namespaced cross-tab session convergence bus using
 * `BroadcastChannel` with a `localStorage` `storage` event fallback.
 *
 * Only token-free `{ type, reason, originTabId, timestampUtc }` envelopes are
 * ever transmitted or written to storage.
 */
export function createCrossTabSessionBus(options = {}) {
  const channelName =
    typeof options.channelName === "string" && options.channelName.trim()
      ? options.channelName.trim()
      : WORKSPACE_SESSION_CHANNEL;
  const storageKey =
    typeof options.storageKey === "string" && options.storageKey.trim()
      ? options.storageKey.trim()
      : `${channelName}:event`;
  const tabId =
    typeof options.tabId === "string" && options.tabId.trim()
      ? options.tabId.trim()
      : generateTabId();
  const windowTarget =
    options.windowTarget !== undefined
      ? options.windowTarget
      : typeof window !== "undefined"
        ? window
        : null;
  const broadcastChannelCtor =
    options.broadcastChannelCtor !== undefined
      ? options.broadcastChannelCtor
      : typeof BroadcastChannel !== "undefined"
        ? BroadcastChannel
        : null;
  const storage = resolveLocalStorage(options.storage);

  const listeners = new Set();
  if (typeof options.onEvent === "function") {
    listeners.add(options.onEvent);
  }

  let channel = null;
  let started = false;
  const seenEvents = new Set();

  function rememberEvent(signature) {
    if (seenEvents.has(signature)) {
      return false;
    }
    seenEvents.add(signature);
    if (seenEvents.size > 100) {
      const oldest = seenEvents.values().next().value;
      if (oldest) {
        seenEvents.delete(oldest);
      }
    }
    return true;
  }

  function dispatchIncoming(raw) {
    const payload = sanitizeCrossTabEvent(raw);
    if (!payload || payload.originTabId === tabId) {
      return;
    }
    const signature = `${payload.originTabId}|${payload.timestampUtc}|${payload.type}|${payload.reason}`;
    if (!rememberEvent(signature)) {
      return;
    }
    for (const listener of listeners) {
      try {
        listener(payload);
      } catch {
        // Isolate listener failures so every tab subscriber converges.
      }
    }
  }

  function handleStorageEvent(event) {
    if (!event || event.key !== storageKey || !event.newValue) {
      return;
    }
    try {
      dispatchIncoming(JSON.parse(event.newValue));
    } catch {
      // Ignore malformed storage payloads.
    }
  }

  function start() {
    if (started) {
      return;
    }
    started = true;
    if (typeof broadcastChannelCtor === "function") {
      try {
        channel = new broadcastChannelCtor(channelName);
        channel.onmessage = (event) => {
          dispatchIncoming(event?.data);
        };
      } catch {
        channel = null;
      }
    }
    if (windowTarget && typeof windowTarget.addEventListener === "function") {
      windowTarget.addEventListener("storage", handleStorageEvent);
    }
  }

  function broadcast(event) {
    const payload = sanitizeCrossTabEvent({
      type: event?.type || "logout",
      reason: event?.reason || event?.type || "USER_LOGOUT",
      originTabId: tabId,
      timestampUtc: new Date().toISOString(),
    });
    if (!payload) {
      return null;
    }
    if (channel && typeof channel.postMessage === "function") {
      try {
        channel.postMessage(payload);
      } catch {
        // Fall through to storage fallback.
      }
    }
    if (storage && typeof storage.setItem === "function") {
      try {
        storage.setItem(storageKey, JSON.stringify(payload));
        if (typeof storage.removeItem === "function") {
          storage.removeItem(storageKey);
        }
      } catch {
        // Ignore quota/sandbox errors.
      }
    }
    return payload;
  }

  function subscribe(listener) {
    if (typeof listener === "function") {
      listeners.add(listener);
    }
    return () => {
      listeners.delete(listener);
    };
  }

  function dispose() {
    if (!started) {
      return;
    }
    started = false;
    if (channel && typeof channel.close === "function") {
      try {
        channel.close();
      } catch {
        // Ignore channel close errors.
      }
    }
    channel = null;
    if (
      windowTarget &&
      typeof windowTarget.removeEventListener === "function"
    ) {
      windowTarget.removeEventListener("storage", handleStorageEvent);
    }
  }

  return {
    channelName,
    storageKey,
    tabId,
    start,
    broadcast,
    subscribe,
    dispose,
    isStarted: () => started,
  };
}

const DEFAULT_IDLE_ACTIVITY_EVENTS = Object.freeze([
  "pointerdown",
  "keydown",
  "mousemove",
  "scroll",
  "touchstart",
]);

/**
 * Creates a client-side privileged inactivity monitor aligned with
 * `GatewaySessionPolicyMiddleware.MaxPrivilegedInactivity` (900,000 ms / 15 min).
 */
export function createPrivilegedIdleMonitor(options = {}) {
  const timeoutMs =
    typeof options.timeoutMs === "number" && options.timeoutMs > 0
      ? options.timeoutMs
      : DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS;
  const throttleMs =
    typeof options.throttleMs === "number" && options.throttleMs >= 0
      ? options.throttleMs
      : 1000;
  const activityEvents =
    Array.isArray(options.activityEvents) && options.activityEvents.length > 0
      ? options.activityEvents
      : DEFAULT_IDLE_ACTIVITY_EVENTS;
  const windowTarget =
    options.windowTarget !== undefined
      ? options.windowTarget
      : typeof window !== "undefined"
        ? window
        : null;
  const documentTarget =
    options.documentTarget !== undefined
      ? options.documentTarget
      : typeof document !== "undefined"
        ? document
        : null;
  const now =
    typeof options.now === "function" ? options.now : () => Date.now();
  const setTimeoutImpl =
    options.setTimeoutImpl || ((fn, delay) => globalThis.setTimeout(fn, delay));
  const clearTimeoutImpl =
    options.clearTimeoutImpl || ((id) => globalThis.clearTimeout(id));

  let running = false;
  let timerId = null;
  let lastActivityAt = 0;

  function clearTimer() {
    if (timerId !== null) {
      clearTimeoutImpl(timerId);
      timerId = null;
    }
  }

  function scheduleTimer() {
    clearTimer();
    timerId = setTimeoutImpl(() => {
      if (!running) {
        return;
      }
      stop();
      options.onIdle?.({
        reason: "SESSION_INACTIVITY_TIMEOUT",
        idleMs: timeoutMs,
      });
    }, timeoutMs);
  }

  function recordActivity(force = false) {
    if (!running) {
      return;
    }
    const current = now();
    if (!force && throttleMs > 0 && current - lastActivityAt < throttleMs) {
      return;
    }
    lastActivityAt = current;
    scheduleTimer();
  }

  function handleActivity() {
    recordActivity(false);
  }

  function handleVisibilityChange() {
    if (documentTarget?.visibilityState === "visible") {
      const elapsed = now() - lastActivityAt;
      if (elapsed >= timeoutMs) {
        stop();
        options.onIdle?.({
          reason: "SESSION_INACTIVITY_TIMEOUT",
          idleMs: elapsed,
        });
        return;
      }
      recordActivity(true);
    }
  }

  function start() {
    if (running) {
      recordActivity(true);
      return;
    }
    running = true;
    lastActivityAt = now();
    if (windowTarget && typeof windowTarget.addEventListener === "function") {
      for (const evt of activityEvents) {
        windowTarget.addEventListener(evt, handleActivity, { passive: true });
      }
    }
    if (
      documentTarget &&
      typeof documentTarget.addEventListener === "function"
    ) {
      documentTarget.addEventListener(
        "visibilitychange",
        handleVisibilityChange
      );
    }
    scheduleTimer();
  }

  function stop() {
    if (!running) {
      clearTimer();
      return;
    }
    running = false;
    clearTimer();
    if (
      windowTarget &&
      typeof windowTarget.removeEventListener === "function"
    ) {
      for (const evt of activityEvents) {
        windowTarget.removeEventListener(evt, handleActivity);
      }
    }
    if (
      documentTarget &&
      typeof documentTarget.removeEventListener === "function"
    ) {
      documentTarget.removeEventListener(
        "visibilitychange",
        handleVisibilityChange
      );
    }
  }

  return {
    timeoutMs,
    start,
    stop,
    recordActivity: () => recordActivity(true),
    isRunning: () => running,
    getRemainingMs: () =>
      running ? Math.max(0, timeoutMs - (now() - lastActivityAt)) : 0,
  };
}
