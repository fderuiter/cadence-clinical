<template>
  <div id="section-login" class="dashboard-section active login-shell">
    <div id="login-prerelease-banner" role="status" class="login-prerelease">
      <strong>Pre-release notice:</strong>
      {{ PRE_RELEASE_ENVIRONMENT_NOTICE }}
    </div>

    <LoginReadinessPanel
      v-if="authStore.crossTabSessionNotice && !authStore.isAuthenticated"
      mode="none"
      :notice="authStore.crossTabSessionNotice"
      @dismiss-notice="authStore.clearCrossTabSessionNotice()"
    />

    <div class="section-header login-header">
      <h1>Sign in or start a trial workspace</h1>
      <p class="login-subtitle">
        Access is governed by 21 CFR Part 11. Sign in with your Cadence account
        or register a self-service evaluation workspace.
      </p>
    </div>

    <div class="card login-card">
      <div class="card-title login-card-title">
        <span>Sign in to Cadence Clinical</span>
      </div>

      <div class="login-card-body">
        <div v-if="authStore.isAuthenticated" class="auth-success-alert">
          <p class="login-signed-in">
            You are signed in as
            <strong>{{ authStore.identity?.username }}</strong>
          </p>
          <p class="login-roles">Roles: {{ formattedRoles }}</p>
          <div class="login-auth-actions">
            <button
              class="btn btn-primary login-action-btn"
              @click="goToLanding"
            >
              {{
                authStore.needsTrialOnboarding
                  ? "Complete Trial Setup"
                  : "Go to My Workspace"
              }}
            </button>
            <button
              class="btn btn-secondary btn-logout login-action-btn"
              @click="signOut"
            >
              Sign out
            </button>
          </div>
        </div>

        <div v-else>
          <LoginReadinessPanel
            v-if="isCheckingReadiness || isIdentityUnavailable"
            :mode="isCheckingReadiness ? 'checking' : 'unavailable'"
            :readiness="authStore.identityReadiness"
            :error-message="errorMessage"
            :is-rechecking="isRechecking"
            @retry="retry"
          />

          <div v-else-if="authStore.isDemoMode">
            <p v-if="errorMessage" class="login-error" role="alert">
              {{ errorMessage }}
            </p>
            <button
              class="btn btn-primary btn-login-demo login-cta"
              @click="signIn"
            >
              Enter the demo (offline sample data)
            </button>
          </div>

          <div
            v-else
            data-testid="login-readiness-challenge"
            class="login-challenge"
          >
            <p v-if="errorMessage" class="login-error" role="alert">
              {{ errorMessage }}
            </p>
            <button
              class="btn btn-primary btn-login-keycloak login-cta"
              :disabled="isRedirecting"
              @click="signIn"
            >
              {{ isRedirecting ? "Redirecting…" : "Sign in with your account" }}
            </button>
            <button
              id="btn-login-register"
              type="button"
              class="btn btn-secondary btn-register-keycloak login-cta"
              :disabled="isRedirecting"
              @click="startRegistration"
            >
              Create trial account
            </button>
          </div>

          <div class="login-plans-footer">
            <router-link
              id="link-login-plans"
              to="/plans"
              class="login-plans-link"
            >
              Compare Individual, Select, and Complete plans &rarr;
            </router-link>
          </div>
        </div>

        <DemoResetButton variant="login" />
      </div>
    </div>
  </div>
</template>

<script setup>
import { computed, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { sanitizeReturnUrl } from "ui/session";
import {
  consumeWebReturnUrl,
  peekWebReturnUrl,
  saveWebReturnUrl,
} from "../auth/sessionCoordinator.js";
import { PRE_RELEASE_ENVIRONMENT_NOTICE } from "../catalog/productCatalog.js";
import { useAuthStore } from "../stores/auth";
import { formatRoleList } from "../utils/clinicalLabels";
import DemoResetButton from "./demo/DemoResetButton.vue";
import LoginReadinessPanel from "../components/auth/LoginReadinessPanel.vue";

const authStore = useAuthStore();
const router = useRouter();
const route = useRoute();

const isRedirecting = ref(false);
const isRechecking = ref(false);
const signInError = ref("");
const errorMessage = computed(
  () =>
    authStore.authError ||
    (authStore.identityReadiness === "unavailable"
      ? authStore.identityReadinessDetail
      : "") ||
    signInError.value
);
const isCheckingReadiness = computed(
  () =>
    !authStore.isDemoMode &&
    (authStore.identityReadiness === "initializing" ||
      authStore.identityReadiness === "rechecking")
);
const isIdentityUnavailable = computed(
  () =>
    !authStore.isDemoMode &&
    (authStore.identityReadiness === "unavailable" ||
      Boolean(authStore.authError))
);
const formattedRoles = computed(() =>
  formatRoleList(authStore.normalizedRoles, "None assigned")
);

/** In-app path to return to after sign-in; never an external URL. */
function redirectTarget() {
  const fromQuery = sanitizeReturnUrl(
    typeof route.query.redirect === "string" ? route.query.redirect : ""
  );
  if (fromQuery) {
    return fromQuery;
  }
  const fromSession = peekWebReturnUrl();
  if (fromSession) {
    return fromSession;
  }
  return "/";
}

async function signIn() {
  signInError.value = "";
  if (authStore.isDemoMode) {
    // Demo build only (ADR-2329): no identity provider, just the offline demo identity.
    await authStore.login();
    goToLanding();
    return;
  }
  isRedirecting.value = true;
  try {
    const target = redirectTarget();
    saveWebReturnUrl(target);
    const href = router.resolve(target).href;
    await authStore.login({
      redirectUri: new URL(href, window.location.origin).toString(),
    });
  } catch (err) {
    signInError.value = err?.message || "Sign-in failed.";
    isRedirecting.value = false;
  }
}

async function startRegistration() {
  signInError.value = "";
  isRedirecting.value = true;
  try {
    const href = router.resolve("/onboarding/trial").href;
    await authStore.register({
      redirectUri: new URL(href, window.location.origin).toString(),
    });
  } catch (err) {
    signInError.value = err?.message || "Registration failed.";
    isRedirecting.value = false;
  }
}

async function signOut() {
  await authStore.logout({
    redirectUri: new URL(
      router.resolve("/login").href,
      window.location.origin
    ).toString(),
  });
}

async function retry() {
  if (isRechecking.value) return;
  signInError.value = "";
  isRechecking.value = true;
  try {
    await authStore.recheckReadiness();
    if (authStore.isAuthenticated) {
      goToLanding();
    }
  } finally {
    isRechecking.value = false;
  }
}

function goToLanding() {
  const target = redirectTarget();
  consumeWebReturnUrl();
  if (authStore.needsTrialOnboarding) {
    router.push("/onboarding/trial");
    return;
  }
  router.push(target);
}
</script>

<style scoped src="./loginView.css"></style>
