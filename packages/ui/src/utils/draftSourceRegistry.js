/**
 * Framework-neutral registry of unsaved draft sources shared by `ui/session`
 * session-expiry flushing and `useSignOutGuard` voluntary sign-out prompts.
 */

const draftSources = new Set();

export function registerDraftSourceCore(source) {
  if (!source || typeof source !== "object") {
    return () => {};
  }
  const entry = {
    flush: typeof source.flush === "function" ? source.flush : null,
    hasDrafts: typeof source.hasDrafts === "function" ? source.hasDrafts : null,
  };
  draftSources.add(entry);

  let disposed = false;
  return () => {
    if (!disposed) {
      disposed = true;
      draftSources.delete(entry);
    }
  };
}

export function flushRegisteredDraftSourcesSync() {
  const entries = Array.from(draftSources);
  for (const entry of entries) {
    if (entry.flush) {
      try {
        void entry.flush();
      } catch {
        // Ignore synchronous flush failures during session cleanup.
      }
    }
  }
}

export async function flushRegisteredDraftSources() {
  const entries = Array.from(draftSources);
  for (const entry of entries) {
    if (entry.flush) {
      await entry.flush();
    }
  }
}

export function hasRegisteredUnsavedDrafts() {
  for (const entry of draftSources) {
    if (entry.hasDrafts && entry.hasDrafts()) {
      return true;
    }
  }
  return false;
}

export function resetDraftSourcesForTests() {
  draftSources.clear();
}
