import { onMounted, onUnmounted, watch } from "vue";
import {
  createPrivilegedIdleMonitor,
  DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS,
} from "ui/session";

export function usePrivilegedIdleSession(authStore) {
  let monitor = null;

  function sync() {
    if (!monitor) return;
    if (authStore.isAuthenticated && !authStore.isDemoMode) {
      monitor.start();
    } else {
      monitor.stop();
    }
  }

  watch(() => [authStore.isAuthenticated, authStore.isDemoMode], sync);

  onMounted(() => {
    monitor = createPrivilegedIdleMonitor({
      timeoutMs: DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS,
      onIdle: () => {
        if (typeof authStore.handlePrivilegedIdleTimeout === "function") {
          void authStore.handlePrivilegedIdleTimeout();
        }
      },
    });
    sync();
  });

  onUnmounted(() => {
    monitor?.stop();
    monitor = null;
  });
}
