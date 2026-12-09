// Participant-edge eConsent normalization, localized demo fixtures, stepper helpers, and IANA receipt formatting.
import { DEFAULT_DEMO_SITE, DEMO_STUDY } from "demo-fixtures";
import { handoffFocus } from "ui";
import {
  MOCK_APPROVED_CONTENT,
  MOCK_COMPREHENSION_CHECK,
} from "../data/mock-data.js";
import { state } from "../stores/state.js";
import { isDemoModeActive } from "../utils/demoMode.js";

const DEFAULT_FALLBACK_UUID = "00000000-0000-0000-0000-000000000001";

export const BEACON_CONSENT_SEMANTIC_ACTION = "beacon.consent.capture";

export function resolveConsentStudyKey() {
  return (
    state.consentContent?.study_id ||
    state.session?.studyId ||
    (isDemoModeActive() ? DEMO_STUDY?.code : null) ||
    DEFAULT_FALLBACK_UUID
  );
}

export function resolveConsentSiteKey() {
  return (
    state.consentContent?.site_id ||
    state.session?.siteId ||
    (isDemoModeActive() ? DEFAULT_DEMO_SITE?.code : null) ||
    DEFAULT_FALLBACK_UUID
  );
}

export function resolveConsentTenantKey() {
  return (
    state.session?.tenantId ||
    state.consentContent?.tenant_id ||
    DEFAULT_FALLBACK_UUID
  );
}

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
  for (const val of values) {
    if (val !== undefined && val !== null && val !== "") {
      return val;
    }
  }
  return "";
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
  if (Array.isArray(raw.comprehension_questions))
    return raw.comprehension_questions;
  return [];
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
  const rawClauses = Array.isArray(raw.clauses) ? raw.clauses : [];
  const clauses = rawClauses.map((clause, index) =>
    normalizeTemplateClause(clause, index, versionIndex)
  );
  const questions = extractRawQuestions(raw).map(normalizeTemplateQuestion);
  const supportedLocales = normalizeSupportedLocales(raw);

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
    study_id: pickFirst(raw.study_id, fallbackStudyId, state.session?.studyId),
    site_id: pickFirst(raw.site_id, state.session?.siteId),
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

const DEMO_LOCALE_OVERRIDES = {
  es: {
    template_name: "Formulario de Consentimiento Informado Principal",
    clauses: [
      {
        clause_id: "clause-risk",
        title: "Riesgos y Efectos Secundarios",
        text: "Existe el riesgo de dolor de cabeza leve y temporal.",
        version_index: 1,
      },
      {
        clause_id: "clause-benefit",
        title: "Beneficios Esperados",
        text: "Recibirá monitoreo médico experto y una posible mejoría de los síntomas.",
        version_index: 1,
      },
    ],
  },
  nl: {
    template_name: "Hoofdformulier Geïnformeerde Toestemming",
    clauses: [
      {
        clause_id: "clause-risk",
        title: "Risico's en Bijwerkingen",
        text: "Er bestaat een klein risico op lichte, tijdelijke hoofdpijn.",
        version_index: 1,
      },
      {
        clause_id: "clause-benefit",
        title: "Verwachte Voordelen",
        text: "U ontvangt deskundige medische controle en mogelijke verlichting van klachten.",
        version_index: 1,
      },
    ],
  },
  fr: {
    template_name: "Formulaire Principal de Consentement Éclairé",
    clauses: [
      {
        clause_id: "clause-risk",
        title: "Risques et Effets Secondaires",
        text: "Il existe un faible risque de maux de tête légers et temporaires.",
        version_index: 1,
      },
      {
        clause_id: "clause-benefit",
        title: "Bénéfices Attendus",
        text: "Vous bénéficierez d'un suivi médical spécialisé et d'une amélioration possible des symptômes.",
        version_index: 1,
      },
    ],
  },
};

export function buildLocalizedDemoConsent(locale = "en") {
  const normalized = normalizeLocaleCode(locale);
  const localApproved = JSON.parse(JSON.stringify(MOCK_APPROVED_CONTENT));
  localApproved.language_code = normalized;
  localApproved.locale = normalized;
  localApproved.template_code = localApproved.template_id || "ICF-MAIN";
  localApproved.consent_revision =
    localApproved.consent_revision || `v${localApproved.version_index ?? 1}.0`;
  const override = DEMO_LOCALE_OVERRIDES[normalized];
  if (override) {
    localApproved.template_name = override.template_name;
    localApproved.clauses = override.clauses;
  }
  const localCheck = JSON.parse(JSON.stringify(MOCK_COMPREHENSION_CHECK));
  return {
    consentContent: localApproved,
    consentCheck: localCheck,
    supportedLocales: ["en", "es", "nl", "fr"],
  };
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
