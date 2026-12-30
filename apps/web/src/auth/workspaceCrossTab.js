export const WORKSPACE_SESSION_CHANNEL = "cadence-workspace-session";
export const WORKSPACE_SESSION_STORAGE_KEY = "cadence-workspace-session:event";

let readinessRechecker = null;
let workspaceSessionBus = null;
let workspaceSessionBusPromise = null;
const crossTabSessionHandlers = new Set();

function ensureWorkspaceSessionBus() {
  if (workspaceSessionBus) return Promise.resolve(workspaceSessionBus);
  if (!workspaceSessionBusPromise) {
    workspaceSessionBusPromise = import("ui/session-controls").then(
      ({ createCrossTabSessionBus }) => {
        workspaceSessionBus = createCrossTabSessionBus({
          channelName: WORKSPACE_SESSION_CHANNEL,
          storageKey: WORKSPACE_SESSION_STORAGE_KEY,
          onEvent: (event) => {
            for (const handler of crossTabSessionHandlers) {
              try {
                handler(event);
              } catch {
                // Isolate subscriber errors during cross-tab convergence.
              }
            }
          },
        });
        return workspaceSessionBus;
      }
    );
  }
  return workspaceSessionBusPromise;
}

export function startWorkspaceCrossTabSync(handler) {
  let unsubscribe = () => {};
  if (typeof handler === "function") {
    crossTabSessionHandlers.add(handler);
    unsubscribe = () => {
      crossTabSessionHandlers.delete(handler);
    };
  }
  void ensureWorkspaceSessionBus().then((bus) => bus?.start());
  return unsubscribe;
}

export function stopWorkspaceCrossTabSync() {
  crossTabSessionHandlers.clear();
  workspaceSessionBus?.dispose();
}

export function broadcastWorkspaceSessionEvent(type, reason = type) {
  if (workspaceSessionBus) {
    return workspaceSessionBus.broadcast({ type, reason });
  }
  void ensureWorkspaceSessionBus().then((bus) =>
    bus?.broadcast({ type, reason })
  );
  return null;
}

export function registerReadinessRechecker(rechecker) {
  readinessRechecker = typeof rechecker === "function" ? rechecker : null;
}

export async function invokeReadinessRechecker() {
  if (typeof readinessRechecker !== "function") {
    return null;
  }
  return readinessRechecker();
}
