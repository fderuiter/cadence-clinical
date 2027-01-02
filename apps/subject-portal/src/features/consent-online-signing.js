import { sha256 } from "ui/signing";
import { state } from "../stores/state.js";
import { demoNowIso, isDemoModeActive } from "../utils/demoMode.js";
import { showToast } from "../widgets/toast.js";
import {
  BEACON_CONSENT_SEMANTIC_ACTION,
  ensureLiveParticipantScope,
  formatLocalReceiptTimestamp,
} from "./consent-edge.js";
import { maskParticipantIdentifier } from "./site-support.js";

function isSyntheticLivenessDisallowed() {
  return (
    !isDemoModeActive() &&
    typeof state.consentLivenessToken === "string" &&
    state.consentLivenessToken.trim().startsWith("mock_liveness_token_")
  );
}

function rejectLiveness(expireConsentLiveness, message) {
  expireConsentLiveness();
  return {
    ok: false,
    message: `Signature Verification Rejected: ${message}`,
    focusPassword: false,
  };
}

async function resolveConsentDigest(tpl, templateCode, consentRevision) {
  if (tpl?.document_digest_sha256) return tpl.document_digest_sha256;
  if (tpl?.digest_sha256) return tpl.digest_sha256;
  const fallback = tpl || {
    template_code: templateCode,
    consent_revision: consentRevision,
  };
  return sha256(JSON.stringify(fallback));
}

function isValidConsentSignResponse(signResponse) {
  if (!signResponse || typeof signResponse !== "object") return false;
  return !(
    signResponse.error ||
    signResponse.persisted === false ||
    signResponse.succeeded === false
  );
}

function pickField(obj, primary, secondary, fallback = null) {
  if (obj && obj[primary] != null) return obj[primary];
  if (obj && obj[secondary] != null) return obj[secondary];
  return fallback;
}

function buildConsentReceipt(signResponse, tpl, consentRevision, locale) {
  const confirmation = signResponse.confirmation || signResponse;
  const rawSignedAt = pickField(
    confirmation,
    "signed_at_utc",
    "signedAtUtc",
    demoNowIso()
  );
  const receiptTs = formatLocalReceiptTimestamp(rawSignedAt);
  return {
    templateTitle: tpl?.template_name || "Main Informed Consent Form",
    revision: pickField(
      confirmation,
      "consent_revision",
      "consentRevision",
      consentRevision
    ),
    locale: confirmation?.locale || locale,
    signedAtLocal: receiptTs.formatted,
    timeZone: receiptTs.timeZone,
    signatureReceiptId: pickField(
      confirmation,
      "signature_receipt_id",
      "signatureReceiptId"
    ),
    auditBlockHash: pickField(
      confirmation,
      "audit_block_hash",
      "auditBlockHash"
    ),
  };
}

export async function submitDemoConsentSignature({
  cleanUsername,
  finalReason,
  meta,
  onSuccessClose,
  deps,
}) {
  if (import.meta.env.MODE !== "demo" && import.meta.env.MODE !== "test") {
    return;
  }
  const { logAuditRecord, loadConsentDetails } = deps;
  const receiptTs = formatLocalReceiptTimestamp(demoNowIso());
  state.consentSignedReceipt = {
    templateTitle: meta.tpl?.template_name || "Main Informed Consent Form",
    revision: meta.consentRevision,
    locale: meta.locale,
    signedAtLocal: receiptTs.formatted,
    timeZone: receiptTs.timeZone,
    signatureReceiptId: null,
    auditBlockHash: null,
  };
  state.consentSigned = true;
  await logAuditRecord(
    "SIGN_CONSENT",
    {
      template_id: meta.templateCode,
      version_index: meta.versionIndex,
      consent_revision: meta.consentRevision,
      subject_pseudonym:
        maskParticipantIdentifier(state.session.userId) || "authenticated",
    },
    `Informed Consent Signed and Verified (Demo Mode): "${cleanUsername}" with declaration: "${finalReason}"`
  );
  state.initiatingButton = null;
  state.previouslyFocusedElement = null;
  onSuccessClose();
  showToast("Informed Consent signed in Demo Mode (synthetic preview only).");
  await loadConsentDetails();
}

export async function submitOnlineConsentSignature({
  cleanUsername,
  cleanPassword,
  finalReason,
  tpl,
  templateCode,
  versionIndex,
  consentRevision,
  locale,
  onSuccessClose,
  deps,
}) {
  const {
    dispatchApi,
    requestStepUpSignature,
    endpoint,
    logAuditRecord,
    expireConsentLiveness,
    isConsentLivenessExpired,
    loadConsentDetails,
    livenessExpiredMessage,
  } = deps;

  const scope = await ensureLiveParticipantScope(dispatchApi, {
    requireSite: true,
  });
  if (!scope.ok) {
    return {
      ok: false,
      message: `Signature Verification Rejected: ${scope.message}`,
      focusPassword: false,
    };
  }

  if (!state.consentLivenessToken || isSyntheticLivenessDisallowed()) {
    return rejectLiveness(expireConsentLiveness, livenessExpiredMessage);
  }

  const { studyKey, siteKey, tenantKey } = scope;
  const captureActionPath = `/api/v1/participant/studies/${encodeURIComponent(studyKey)}/consent`;
  const tokenHolder = { value: null };
  try {
    const tokenResponse = await requestStepUpSignature(
      {
        username: cleanUsername,
        password: cleanPassword,
        action: captureActionPath,
        semanticAction: BEACON_CONSENT_SEMANTIC_ACTION,
      },
      { endpoint }
    );
    tokenHolder.value = tokenResponse.sig_token;

    if (
      isConsentLivenessExpired() ||
      !state.consentLivenessToken ||
      isSyntheticLivenessDisallowed()
    ) {
      return rejectLiveness(expireConsentLiveness, livenessExpiredMessage);
    }

    const subjectPseudonym = state.session.userId || cleanUsername;
    const digestSha256 = await resolveConsentDigest(
      tpl,
      templateCode,
      consentRevision
    );
    const signResponse = await dispatchApi(
      captureActionPath.replace(/^\/+/, ""),
      {
        method: "POST",
        body: JSON.stringify({
          tenant_key: tenantKey,
          study_key: studyKey,
          site_key: siteKey,
          participant_key: subjectPseudonym,
          template_code: templateCode,
          consent_revision: consentRevision,
          locale,
          comprehension_attestation_token:
            state.consentComprehensionToken || "",
          liveness_attestation_token: state.consentLivenessToken,
          signing_intent: finalReason,
          document_digest_sha256: digestSha256,
        }),
        headers: { "X-Sig-Token": tokenHolder.value },
      }
    );

    if (!isValidConsentSignResponse(signResponse)) {
      throw new Error(
        "Electronic consent persistence service is unavailable. Nothing was saved."
      );
    }

    state.consentSignedReceipt = buildConsentReceipt(
      signResponse,
      tpl,
      consentRevision,
      locale
    );
    state.consentSigned = true;
    await logAuditRecord(
      "SIGN_CONSENT",
      {
        template_id: templateCode,
        version_index: versionIndex,
        consent_revision: consentRevision,
        subject_pseudonym:
          maskParticipantIdentifier(subjectPseudonym) || "authenticated",
      },
      `Informed Consent Signed and Verified: "${cleanUsername}" with declaration: "${finalReason}"`
    );

    state.initiatingButton = null;
    state.previouslyFocusedElement = null;
    onSuccessClose();
    showToast("Informed Consent successfully signed and archived!");
    await loadConsentDetails();
    return { ok: true };
  } catch (err) {
    return {
      ok: false,
      message: `Signature Verification Rejected: ${err.message}`,
      focusPassword: true,
    };
  } finally {
    tokenHolder.value = null;
  }
}
