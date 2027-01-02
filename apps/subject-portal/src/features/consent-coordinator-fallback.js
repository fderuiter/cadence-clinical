import { state } from "../stores/state.js";
import { isDemoModeActive } from "../utils/demoMode.js";
import { allowUnbackedAction } from "../utils/unbackedActions.js";
import {
  ensureLiveParticipantScope,
  formatLocalReceiptTimestamp,
} from "./consent-edge.js";

const CLAIM_ERR = {
  "BEACON.LIVENESS_FALLBACK_NOT_FOUND": "No verification waiting yet.",
  "BEACON.LIVENESS_FALLBACK_EXPIRED": "Verification expired after 15 minutes.",
  "BEACON.LIVENESS_FALLBACK_ALREADY_CONSUMED": "Verification already used.",
};

function setStatus(el, msg, ok, setBanner) {
  if (!el) return;
  el.className = `consent-coordinator-status ${ok ? "is-verified" : "is-error"}`;
  setBanner(el, msg, ok);
}

function readToken(res) {
  if (!res) return "";
  return String(res.liveness_token || res.livenessToken || "").trim();
}

function parseVerified(res, demo) {
  const token = readToken(res);
  if (!token || !(res.is_live ?? res.isLive)) return null;
  const st = String(res.status || "")
    .trim()
    .toUpperCase();
  if (st && st !== "VERIFIED") return null;
  if (!demo && token.startsWith("mock_liveness_token_")) return null;
  const expiresAt =
    res.expires_at ||
    res.expires_at_utc ||
    res.expiresAtUtc ||
    new Date(Date.now() + 9e5).toISOString();
  return { token, expiresAt };
}

function formatClaimErr(err) {
  const codeMsg = CLAIM_ERR[err?.code];
  const statusMsg =
    err?.status === 404
      ? "No verification waiting yet."
      : err?.status === 409
        ? "Verification already used."
        : "Unable to claim verification.";
  return `${codeMsg || statusMsg} Ask your study coordinator to confirm, then tap again.`;
}

async function fetchPayload(deps, demo) {
  if (
    (import.meta.env.MODE === "demo" || import.meta.env.MODE === "test") &&
    demo &&
    !deps.isAuthenticatedSession()
  ) {
    if (!allowUnbackedAction("Coordinator liveness verification")) {
      return { ok: false, msg: "Active signed-in session required." };
    }
    return {
      ok: true,
      res: {
        liveness_token: `mock_liveness_token_${state.session.userId}_coordinator_${Date.now()}`,
        is_live: true,
        expires_at: new Date(Date.now() + 9e5).toISOString(),
        status: "VERIFIED",
      },
    };
  }
  if (!deps.isAuthenticatedSession()) {
    return { ok: false, msg: "Sign in to claim coordinator verification." };
  }
  const scope = await ensureLiveParticipantScope(deps.dispatchApi, {
    requireSite: true,
  });
  if (!scope.ok) return { ok: false, msg: scope.message };
  const res = await deps.dispatchApi(
    `api/v1/participant/studies/${encodeURIComponent(scope.studyKey)}/consent/liveness/coordinator-fallback/claim`,
    { method: "POST", body: "{}" }
  );
  return { ok: true, res };
}

function applyVerified(verified, statusEl, deps) {
  deps.activateConsentLivenessToken(verified.token, verified.expiresAt);
  if (state.livenessVerified) {
    setStatus(
      statusEl,
      `Coordinator verification ready — valid until ${formatLocalReceiptTimestamp(verified.expiresAt).formatted}. Continue to Step 4 to sign.`,
      true,
      deps.setConsentBanner
    );
  }
  deps.syncConsentSignButton();
  deps.renderConsentUI();
  return Boolean(state.livenessVerified);
}

export async function claimCoordinatorLivenessFallback(deps) {
  const doc = typeof document !== "undefined" ? document : null;
  const statusEl = doc?.getElementById("liveness-coordinator-status");
  const claimBtn = doc?.getElementById("btn-claim-coordinator-liveness");
  if (claimBtn) claimBtn.disabled = true;
  const demo =
    (import.meta.env.MODE === "demo" || import.meta.env.MODE === "test") &&
    isDemoModeActive();
  try {
    const out = await fetchPayload(deps, demo);
    if (!out.ok) {
      setStatus(statusEl, out.msg, false, deps.setConsentBanner);
      return false;
    }
    const verified = parseVerified(out.res, demo);
    if (!verified) {
      setStatus(
        statusEl,
        "Unable to claim coordinator verification.",
        false,
        deps.setConsentBanner
      );
      return false;
    }
    return applyVerified(verified, statusEl, deps);
  } catch (err) {
    setStatus(statusEl, formatClaimErr(err), false, deps.setConsentBanner);
    return false;
  } finally {
    if (claimBtn) claimBtn.disabled = false;
  }
}
