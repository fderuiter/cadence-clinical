import { computed, getCurrentScope, nextTick, onScopeDispose, ref } from "vue";

const DEFAULT_POLITE_DEBOUNCE_MS = 180;

function normalizePoliteness(raw) {
  return raw === "assertive" ? "assertive" : "polite";
}

function normalizeMessage(raw) {
  if (raw === null || raw === undefined) return "";
  return String(raw).trim();
}

/**
 * Shared WCAG 2.2 SC 4.1.3 live-region status announcer composable.
 *
 * Debounces rapid polite filter/search updates so screen readers are not flooded
 * on every keystroke, delivers assertive error announcements immediately by
 * default, and clears/re-applies identical consecutive messages across ticks so
 * assistive technologies re-announce repeated filter or action confirmations.
 *
 * @param {object} [options]
 * @param {number} [options.debounceMs=180]
 * @param {string} [options.initialPolite=""]
 * @param {string} [options.initialAssertive=""]
 */
export function useStatusAnnouncer(options = {}) {
  const defaultDebounceMs =
    typeof options.debounceMs === "number" && options.debounceMs >= 0
      ? options.debounceMs
      : DEFAULT_POLITE_DEBOUNCE_MS;

  const politeMessage = ref(normalizeMessage(options.initialPolite));
  const assertiveMessage = ref(normalizeMessage(options.initialAssertive));
  const activePoliteness = ref(assertiveMessage.value ? "assertive" : "polite");

  let politeTimer = null;
  let assertiveTimer = null;
  let pendingPoliteValue = null;
  let pendingAssertiveValue = null;
  let politeRevision = 0;
  let assertiveRevision = 0;

  function clearPoliteTimer() {
    if (politeTimer !== null) {
      clearTimeout(politeTimer);
      politeTimer = null;
    }
    pendingPoliteValue = null;
  }

  function clearAssertiveTimer() {
    if (assertiveTimer !== null) {
      clearTimeout(assertiveTimer);
      assertiveTimer = null;
    }
    pendingAssertiveValue = null;
  }

  function commitMessage(targetPoliteness, text) {
    const isAssertive = targetPoliteness === "assertive";
    const targetRef = isAssertive ? assertiveMessage : politeMessage;
    activePoliteness.value = targetPoliteness;

    if (isAssertive) {
      assertiveRevision += 1;
      const rev = assertiveRevision;
      if (text && targetRef.value === text) {
        targetRef.value = "";
        void nextTick(() => {
          if (assertiveRevision === rev) {
            targetRef.value = text;
          }
        });
        return;
      }
      targetRef.value = text;
      return;
    }

    politeRevision += 1;
    const rev = politeRevision;
    if (text && targetRef.value === text) {
      targetRef.value = "";
      void nextTick(() => {
        if (politeRevision === rev) {
          targetRef.value = text;
        }
      });
      return;
    }
    targetRef.value = text;
  }

  /**
   * Clear active and pending status announcements.
   *
   * @param {"all" | "polite" | "assertive"} [channel="all"]
   */
  function clear(channel = "all") {
    if (channel === "all" || channel === "polite") {
      clearPoliteTimer();
      politeRevision += 1;
      politeMessage.value = "";
    }
    if (channel === "all" || channel === "assertive") {
      clearAssertiveTimer();
      assertiveRevision += 1;
      assertiveMessage.value = "";
    }
  }

  /**
   * Announce a status or alert message.
   *
   * @param {string} nextMessage
   * @param {object} [announceOptions]
   * @param {"polite" | "assertive"} [announceOptions.politeness="polite"]
   * @param {number} [announceOptions.debounceMs]
   * @param {boolean} [announceOptions.immediate]
   */
  function announce(nextMessage, announceOptions = {}) {
    const targetPoliteness = normalizePoliteness(announceOptions.politeness);
    const normalized = normalizeMessage(nextMessage);

    if (!normalized) {
      clear(targetPoliteness);
      return;
    }

    const defaultImmediate = targetPoliteness === "assertive";
    const immediate =
      announceOptions.immediate !== undefined
        ? Boolean(announceOptions.immediate)
        : announceOptions.debounceMs !== undefined
          ? announceOptions.debounceMs <= 0
          : defaultImmediate;

    const delay = immediate
      ? 0
      : typeof announceOptions.debounceMs === "number" &&
          announceOptions.debounceMs >= 0
        ? announceOptions.debounceMs
        : defaultDebounceMs;

    if (targetPoliteness === "assertive") {
      clearAssertiveTimer();
      if (delay <= 0) {
        commitMessage("assertive", normalized);
        return;
      }
      pendingAssertiveValue = normalized;
      assertiveTimer = setTimeout(() => {
        assertiveTimer = null;
        const val = pendingAssertiveValue;
        pendingAssertiveValue = null;
        if (val !== null) {
          commitMessage("assertive", val);
        }
      }, delay);
      return;
    }

    clearPoliteTimer();
    if (delay <= 0) {
      commitMessage("polite", normalized);
      return;
    }
    pendingPoliteValue = normalized;
    politeTimer = setTimeout(() => {
      politeTimer = null;
      const val = pendingPoliteValue;
      pendingPoliteValue = null;
      if (val !== null) {
        commitMessage("polite", val);
      }
    }, delay);
  }

  function announcePolite(nextMessage, announceOptions = {}) {
    announce(nextMessage, { ...announceOptions, politeness: "polite" });
  }

  function announceAssertive(nextMessage, announceOptions = {}) {
    announce(nextMessage, { ...announceOptions, politeness: "assertive" });
  }

  function flush() {
    if (pendingPoliteValue !== null) {
      const val = pendingPoliteValue;
      clearPoliteTimer();
      commitMessage("polite", val);
    }
    if (pendingAssertiveValue !== null) {
      const val = pendingAssertiveValue;
      clearAssertiveTimer();
      commitMessage("assertive", val);
    }
  }

  if (getCurrentScope()) {
    onScopeDispose(() => {
      clearPoliteTimer();
      clearAssertiveTimer();
    });
  }

  const message = computed(() =>
    activePoliteness.value === "assertive"
      ? assertiveMessage.value
      : politeMessage.value
  );

  const politeness = computed(() => activePoliteness.value);

  return {
    politeMessage,
    assertiveMessage,
    message,
    politeness,
    announce,
    announcePolite,
    announceAssertive,
    clear,
    flush,
  };
}
