import { onUnmounted, watch } from "vue";
import { isDemoBuild } from "../../utils/demoMode";

export function usePrivilegedIdleSession(authStore) {
  if (isDemoBuild()) return;
  let monitor = null;
  let disposed = false;

  watch(
    () => authStore.isAuthenticated && !authStore.isDemoMode,
    async (active) => {
      if (!active || disposed) return monitor?.stop();
      if (!monitor) {
        const m = await import("ui/session-controls");
        if (disposed) return;
        monitor = m.createPrivilegedIdleMonitor({
          timeoutMs: m.DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS,
          onIdle: () => void authStore.handlePrivilegedIdleTimeout?.(),
        });
      }
      if (authStore.isAuthenticated && !authStore.isDemoMode) monitor.start();
    },
    { immediate: true }
  );

  onUnmounted(() => {
    disposed = true;
    monitor?.stop();
    monitor = null;
  });
}
