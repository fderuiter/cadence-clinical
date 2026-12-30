import { isDemoBuild } from "../../utils/demoMode";

export function isProductionStepUpMfaRequired() {
  return (
    Boolean(import.meta.env?.PROD) &&
    !isDemoBuild() &&
    import.meta.env?.VITE_E2E_PROXY_AUTH !== "true"
  );
}

const SIGNATURE_ERROR_MESSAGES = Object.freeze({
  SIGNATURE_MFA_REQUIRED:
    "Production signing policy requires a verified 6-digit authenticator code (TOTP). Enter your current 6-digit MFA code and retry.",
  SIGNATURE_STEPUP_STALE:
    "Your step-up verification has expired. Re-enter your password and a fresh 6-digit authenticator code to apply this signature.",
  PRIVILEGED_MFA_REQUIRED:
    "MFA-backed authentication is required before applying a 21 CFR Part 11 electronic signature.",
});

function readErrorCode(error) {
  const data = error?.data;
  const raw = error?.code || error?.error || data?.code || data?.error;
  return raw ? String(raw).toUpperCase() : "";
}

export function formatStepUpSignatureError(error) {
  const code = readErrorCode(error);
  return SIGNATURE_ERROR_MESSAGES[code] || null;
}
