// Input extraction and validation helpers for lazy-loaded signature submission.
import {
  requiresCustomSignatureReason,
  resolveSignatureReason,
} from "ui/signing";
import { state } from "../stores/state.js";
import { showToast } from "../widgets/toast.js";

export function displayModalOrToastError(errorBanner, message) {
  state.modalError = message;
  if (errorBanner) {
    errorBanner.setAttribute("role", "alert");
    errorBanner.setAttribute("aria-live", "assertive");
    errorBanner.textContent = message;
    errorBanner.style.display = "block";
  } else if (!state.signatureModalOpen) {
    showToast(message, { variant: "error" });
  }
}

export function getFirstDomEl(...ids) {
  if (typeof document === "undefined") return null;
  for (const id of ids) {
    const el = document.getElementById(id);
    if (el) return el;
  }
  return null;
}

export function focusPasswordInput(el) {
  if (!el) return;
  el.disabled = false;
  el.focus?.();
}

function isStructuredPayload(payload) {
  if (!payload || typeof payload !== "object") return false;
  if (typeof Event !== "undefined" && payload instanceof Event) return false;
  return typeof payload.password === "string";
}

function readStructuredInputs(payload, errorBanner) {
  return {
    usernameInput: null,
    passwordInput: getFirstDomEl("sig-password"),
    username: String(payload.username || state.session.userId || "").trim(),
    password: payload.password,
    reasonSelect: String(payload.meaningCode || payload.meaningLabel || ""),
    reasonCustom: String(payload.customReason || "").trim(),
    errorBanner,
  };
}

function readDomInputs(errorBanner) {
  const usernameInput = getFirstDomEl("sign-username");
  const passwordInput = getFirstDomEl("sign-password", "sig-password");
  const reasonEl = getFirstDomEl("sign-reason", "sig-reason");
  const customEl = getFirstDomEl("sign-reason-custom", "sig-reason-custom");
  const rawUser = usernameInput ? usernameInput.value : state.session.userId;
  return {
    usernameInput,
    passwordInput,
    username: String(rawUser || "").trim(),
    password: passwordInput ? passwordInput.value : "",
    reasonSelect: reasonEl ? reasonEl.value : "",
    reasonCustom: customEl ? customEl.value.trim() : "",
    errorBanner,
  };
}

export function readSignatureInputs(payload) {
  const errorBanner = getFirstDomEl("modal-error-banner");
  return isStructuredPayload(payload)
    ? readStructuredInputs(payload, errorBanner)
    : readDomInputs(errorBanner);
}

function checkParticipantMatch(
  username,
  usernameInput,
  errorBanner,
  isAuthenticatedSession
) {
  const expectedUserId = String(state.session.userId || "").trim();
  const mismatched =
    (isAuthenticatedSession() && !expectedUserId) ||
    (expectedUserId && username.toLowerCase() !== expectedUserId.toLowerCase());
  if (!mismatched) return true;
  displayModalOrToastError(
    errorBanner,
    "Signature Verification Rejected: Participant ID must match the signed-in participant account."
  );
  usernameInput?.focus?.();
  return false;
}

function checkCredentialsPresent(inputs) {
  if (inputs.username && inputs.password) return true;
  displayModalOrToastError(
    inputs.errorBanner,
    "Please enter both User ID and Security PIN/Password to sign."
  );
  if (!inputs.username && typeof inputs.usernameInput?.focus === "function") {
    inputs.usernameInput.focus();
  } else {
    focusPasswordInput(inputs.passwordInput);
  }
  return false;
}

export function validateSubmissionInputs(inputs, isAuthenticatedSession) {
  if (!checkCredentialsPresent(inputs)) return null;
  const reasonCheck = resolveSignatureReason(
    inputs.reasonSelect,
    inputs.reasonCustom
  );
  if (!reasonCheck.valid) {
    displayModalOrToastError(inputs.errorBanner, reasonCheck.error);
    if (requiresCustomSignatureReason(inputs.reasonSelect)) {
      getFirstDomEl("sign-reason-custom", "sig-reason-custom")?.focus?.();
    }
    return null;
  }
  if (inputs.passwordInput) inputs.passwordInput.value = "";
  if (
    !checkParticipantMatch(
      inputs.username,
      inputs.usernameInput,
      inputs.errorBanner,
      isAuthenticatedSession
    )
  ) {
    return null;
  }
  if (requiresCustomSignatureReason(inputs.reasonSelect)) {
    return reasonCheck.reason;
  }
  return `${reasonCheck.reason}${inputs.reasonCustom ? ": " + inputs.reasonCustom : ""}`;
}
