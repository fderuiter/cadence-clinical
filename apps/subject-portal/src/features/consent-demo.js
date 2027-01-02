import {
  MOCK_APPROVED_CONTENT,
  MOCK_COMPREHENSION_CHECK,
} from "../data/mock-data.js";
import { normalizeLocaleCode } from "./consent-edge.js";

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
