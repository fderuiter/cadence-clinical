// Cadence Clinical Vue SPA Bootstrap entrypoint
import { createApp } from "vue";
import { createPinia } from "pinia";
import { initHoverDetection } from "ui";
import { sanitizeReturnUrl } from "ui/session";
import App from "./App.vue";
import { installAuthorizedFetch } from "./api/authorization.js";
import {
  peekWebReturnUrl,
  setSessionEndedHandler,
} from "./auth/sessionCoordinator.js";
import { vKeyboardClick } from "./directives/keyboardClick";
import { registerI18nApp } from "./i18n/runtime.js";
import { router } from "./router";
import { useAuthStore } from "./stores/auth";
import { stateTrackingPlugin } from "./stores/plugins.js";
import { isDemoBuild } from "./utils/demoMode";

const app = createApp(App);
app.directive("keyboard-click", vKeyboardClick);
registerI18nApp(app);

const pinia = createPinia();
pinia.use(stateTrackingPlugin);
app.use(pinia);

const authStore = useAuthStore(pinia);

// Every gateway-bound fetch carries the Keycloak bearer token (ADR-2250).
installAuthorizedFetch(window);

// Dynamic Hover Pointer Capability Detection
// (Pre-paint theme state is applied synchronously by theme-bootstrap.js;
// live storage/media sync is subscribed by ClinicalThemeToggle on mount.)
initHoverDetection();

const handleSessionEnded = (ctx) => {
  const current = router.currentRoute.value;
  if (!current?.matched?.some((record) => record.meta?.requiresAuth)) return;
  if (ctx?.reason === "logout" || authStore.isLoggingOut) {
    router.replace("/login");
    return;
  }
  const returnTarget =
    sanitizeReturnUrl(current?.fullPath) ||
    ctx?.returnUrl ||
    peekWebReturnUrl();
  router.replace({
    path: "/login",
    query: { redirect: returnTarget || current.fullPath },
  });
};

async function bootstrapApp() {
  // The MSW mock gateway runs only in a demo build, or when explicitly enabled for local UI work; it must never
  // answer in place of the real API unannounced, and in demo builds it must be ready before any view mounts (ADR-2329).
  if (
    import.meta.env.MODE === "demo" ||
    import.meta.env.VITE_DEMO_MODE === "true" ||
    import.meta.env.VITE_ENABLE_MSW === "true"
  ) {
    try {
      const { startMswWorker } = await import("./mocks/browser.js");
      await startMswWorker();
    } catch (err) {
      console.warn("[MSW] Failed to initialize worker:", err);
    }
  }

  let mountedEarly = false;

  const mountRouterAndApp = async () => {
    if (mountedEarly) return;
    mountedEarly = true;
    app.use(router);
    await router.isReady();
    app.mount("#app");
  };

  // Sign-in is Keycloak only (authorization code + PKCE). In OIDC mode, the
  // SPA mounts immediately in the "initializing" readiness state so an
  // unreachable or slow IdP never hangs on a blank white screen (WORK-FEAT-711).
  // Protected routes remain locked by router guards until readiness is "ready".
  // A demo build has no identity provider: it signs in the offline demo identity
  // instead (ADR-2329, #4523).
  try {
    if (isDemoBuild()) {
      authStore.startDemoSession();
      setSessionEndedHandler(handleSessionEnded);
    } else {
      const { bootstrapNonDemoAuth } = await import("./auth/bootstrap.js");
      await bootstrapNonDemoAuth({
        authStore,
        router,
        handleSessionEnded,
        mountRouterAndApp,
      });
    }
  } finally {
    await mountRouterAndApp();
  }
}

bootstrapApp();
