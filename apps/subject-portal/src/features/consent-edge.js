// Participant-edge eConsent normalization, stepper helpers, and IANA receipt formatting.
import { handoffFocus } from "ui/composables";
import { state } from "../stores/state.js";
import {
  ensureLiveParticipantScope,
  hydrateParticipantContextFromEdge,
  resolveConsentSiteKey,
  resolveConsentStudyKey,
  resolveConsentTenantKey,
  resolveLiveParticipantScope,
  resolveTemplateScope,
} from "./participant-scope.js";

export {
  ensureLiveParticipantScope,
  hydrateParticipantContextFromEdge,
  resolveConsentSiteKey,
  resolveConsentStudyKey,
  resolveConsentTenantKey,
  resolveLiveParticipantScope,
};

export const BEACON_CONSENT_SEMANTIC_ACTION = "beacon.consent.capture";

export function normalizeLocaleCode(locale) {
  const raw = String(locale || "en")
    .trim()
    .toLowerCase();
  if (raw.startsWith("es")) return "es";
  if (raw.startsWith("nl")) return "nl";
  if (raw.startsWith("fr")) return "fr";
  return "en";
}

function pickFirst(...values) {
  return (
    values.find((val) => val !== undefined && val !== null && val !== "") ?? ""
  );
}

function normalizeTemplateClause(clause, index, versionIndex) {
  return {
    clause_id: pickFirst(clause.clause_id, clause.id, `clause-${index + 1}`),
    title: pickFirst(clause.title, `Section ${index + 1}`),
    text: pickFirst(clause.text, clause.content),
    version_index: versionIndex,
  };
}

function normalizeTemplateQuestion(q, index) {
  const options =
    Array.isArray(q.options) && q.options.length > 0
      ? q.options
      : ["Yes", "No"];
  return {
    id: pickFirst(q.id, q.question_id, `q${index + 1}`),
    text: pickFirst(q.text, q.prompt),
    options,
  };
}

function normalizeSupportedLocales(raw) {
  const rawLocales = raw.supported_locales ||
    raw.supportedLocales || ["en", "es", "nl", "fr"];
  const list = Array.isArray(rawLocales) ? rawLocales : ["en"];
  return Array.from(new Set(list.map(normalizeLocaleCode)));
}

function extractRawQuestions(raw) {
  if (Array.isArray(raw.questions)) return raw.questions;
  return Array.isArray(raw.comprehension_questions)
    ? raw.comprehension_questions
    : [];
}

export function normalizeParticipantTemplateResponse(
  raw,
  fallbackStudyId,
  fallbackLocale = "en"
) {
  if (!raw || typeof raw !== "object") {
    return {
      consentContent: null,
      consentCheck: null,
      supportedLocales: ["en", "es", "nl", "fr"],
    };
  }

  const versionIndex = raw.version_index ?? 1;
  const templateCode = pickFirst(
    raw.template_code,
    raw.templateCode,
    raw.template_id,
    "ICF-MAIN"
  );
  const templateTitle = pickFirst(
    raw.template_title,
    raw.templateTitle,
    raw.template_name,
    "Main Informed Consent Form"
  );
  const consentRevision = pickFirst(
    raw.consent_revision,
    raw.consentRevision,
    `v${versionIndex}.0`
  );
  const protocolVersion = pickFirst(
    raw.protocol_version,
    raw.protocolVersion,
    "1.0"
  );
  const locale = pickFirst(raw.locale, raw.language_code, fallbackLocale, "en");
  const digestSha256 = pickFirst(
    raw.document_digest_sha256,
    raw.documentDigestSha256,
    raw.digest_sha256
  );
  const minScore = Number(
    pickFirst(
      raw.minimum_comprehension_score,
      raw.minimumComprehensionScore,
      80
    )
  );
  const clauses = (Array.isArray(raw.clauses) ? raw.clauses : []).map(
    (clause, index) => normalizeTemplateClause(clause, index, versionIndex)
  );
  const questions = extractRawQuestions(raw).map(normalizeTemplateQuestion);
  const supportedLocales = normalizeSupportedLocales(raw);

  const scope = resolveTemplateScope(raw, fallbackStudyId);

  const consentContent = {
    template_id: templateCode,
    template_code: templateCode,
    template_name: templateTitle,
    consent_revision: consentRevision,
    version_index: versionIndex,
    document_version: consentRevision,
    protocol_version: protocolVersion,
    language_code: locale,
    locale,
    tenant_id: scope.tenantId,
    study_id: scope.studyId,
    site_id: scope.siteId,
    digest_sha256: digestSha256,
    document_digest_sha256: digestSha256,
    minimum_comprehension_score: minScore,
    requires_reconsent: Boolean(
      pickFirst(raw.requires_reconsent, raw.requiresReconsent, false)
    ),
    change_summary: pickFirst(raw.change_summary, raw.changeSummary) || null,
    clauses,
  };

  const consentCheck = {
    questions,
    threshold_policy: {
      min_score: minScore,
      min_correct: Math.max(1, Math.ceil((questions.length * minScore) / 100)),
    },
  };

  return { consentContent, consentCheck, supportedLocales };
}

export function formatLocalReceiptTimestamp(isoString) {
  const date = isoString ? new Date(isoString) : new Date();
  const safeDate = Number.isNaN(date.getTime()) ? new Date() : date;
  let timeZone;
  try {
    timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
  } catch {
    timeZone = "UTC";
  }
  let formatted;
  try {
    formatted = new Intl.DateTimeFormat(undefined, {
      dateStyle: "medium",
      timeStyle: "short",
      timeZone,
    }).format(safeDate);
  } catch {
    formatted = safeDate.toISOString();
  }
  return {
    formatted: `${formatted} (${timeZone})`,
    timeZone,
    iso: safeDate.toISOString(),
  };
}

const STEP_HEADING_IDS = {
  1: "#consent-step-1-heading",
  2: "#consent-step-2-heading",
  3: "#consent-step-3-heading",
  4: "#consent-step-4-heading",
};

export function setConsentActiveStep(step, { focus = true } = {}) {
  const numeric = Math.min(4, Math.max(1, Number(step) || 1));
  state.consentActiveStep = numeric;
  if (focus && typeof document !== "undefined") {
    const targetSelector = STEP_HEADING_IDS[numeric];
    void handoffFocus(
      [targetSelector, "#consent-view-heading", "#main-content"],
      { scrollIfOffscreen: true }
    );
  }
}

const ALL_LOCALE_LABELS = {
  en: "English (en)",
  es: "Español (es)",
  nl: "Nederlands (nl)",
  fr: "Français (fr)",
};

export function buildConsentLocaleOptions(supportedLocales) {
  const list =
    Array.isArray(supportedLocales) && supportedLocales.length > 0
      ? supportedLocales
      : ["en", "es", "nl", "fr"];
  return list.map((code) => ({ code, label: ALL_LOCALE_LABELS[code] || code }));
}

export function buildConsentSteps(consent) {
  return [
    {
      number: 1,
      label: "Review",
      completed: consent.consentActiveStep > 1 || consent.consentPassed,
    },
    { number: 2, label: "Check", completed: Boolean(consent.consentPassed) },
    {
      number: 3,
      label: "Camera",
      completed: Boolean(consent.livenessVerified),
    },
    { number: 4, label: "Sign", completed: Boolean(consent.consentSigned) },
  ];
}
