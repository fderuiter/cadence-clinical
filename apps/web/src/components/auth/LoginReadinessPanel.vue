<template>
  <div
    v-if="notice"
    id="login-session-notice"
    data-testid="login-session-notice"
    role="status"
    aria-live="polite"
    class="login-session-notice"
  >
    <div>
      <strong>Session status:</strong>
      {{ notice }}
    </div>
    <button
      type="button"
      class="btn btn-secondary login-notice-dismiss"
      aria-label="Dismiss session notice"
      @click="$emit('dismiss-notice')"
    >
      Dismiss
    </button>
  </div>

  <div
    v-if="mode === 'checking'"
    data-testid="login-readiness-checking"
    role="status"
    aria-live="polite"
    aria-busy="true"
    class="login-readiness-checking"
  >
    <div aria-hidden="true" class="login-readiness-spinner" />
    <p class="login-readiness-title">
      {{
        readiness === "rechecking"
          ? "Rechecking identity provider connection…"
          : "Verifying clinical identity service…"
      }}
    </p>
    <p class="login-readiness-subtext">
      Checking OIDC session readiness. Protected clinical routes remain locked
      until verification completes.
    </p>
  </div>

  <div
    v-else-if="mode === 'unavailable'"
    data-testid="login-readiness-unavailable"
  >
    <p class="login-error login-readiness-alert" role="alert">
      {{
        errorMessage ||
        "Identity provider is temporarily unavailable. Check your connection and try again."
      }}
    </p>
    <button
      type="button"
      class="btn btn-secondary btn-login-retry login-retry-btn"
      :disabled="isRechecking"
      @click="$emit('retry')"
    >
      {{ isRechecking ? "Rechecking…" : "Try again" }}
    </button>
  </div>
</template>

<script setup lang="ts">
withDefaults(
  defineProps<{
    mode?: string;
    readiness?: string;
    notice?: string;
    errorMessage?: string;
    isRechecking?: boolean;
  }>(),
  {
    mode: "none",
    readiness: "ready",
    notice: "",
    errorMessage: "",
    isRechecking: false,
  }
);

defineEmits<{
  (e: "dismiss-notice"): void;
  (e: "retry"): void;
}>();
</script>

<style scoped>
.login-session-notice {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
  background: var(--semantic-color-surface-muted);
  border: 1px solid var(--semantic-color-border);
  color: var(--semantic-color-text);
  border-radius: 8px;
  padding: 12px 14px;
  font-size: 0.9rem;
  line-height: 1.45;
  margin-bottom: 20px;
  text-align: left;
}
.login-notice-dismiss {
  padding: 4px 10px;
  font-size: 0.8rem;
  flex-shrink: 0;
  cursor: pointer;
}
.login-readiness-checking {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 10px;
  padding: 12px 4px;
}
.login-readiness-spinner {
  width: 28px;
  height: 28px;
  border-radius: 50%;
  border: 3px solid var(--semantic-color-border);
  border-top-color: var(--semantic-color-interactive-primary);
}
.login-readiness-title {
  margin: 0;
  font-size: 1rem;
  font-weight: 600;
  color: var(--semantic-color-text);
}
.login-readiness-subtext {
  margin: 0;
  font-size: 0.88rem;
  color: var(--semantic-color-text-secondary);
  max-width: 420px;
  line-height: 1.45;
}
.login-readiness-alert {
  color: var(--semantic-color-error-dark);
  background: var(--semantic-color-error-bg);
  border: 1px solid var(--semantic-color-error-border);
  border-radius: 4px;
  padding: 10px;
  margin-bottom: 16px;
}
.login-retry-btn {
  padding: 12px 24px;
  font-weight: 600;
  cursor: pointer;
}
</style>
