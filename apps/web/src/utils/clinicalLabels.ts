/**
 * Shared human-readable clinical label formatters for RBAC roles, workflow statuses,
 * operational enums, document modalities, and AI provenance attributes.
 *
 * Role mappings align with `apps/web/src/stores/auth.js` and
 * `packages/security/src/Rbac/RoleNormalization.cs`.
 */
import {
  formatClinicalEnum,
  formatClinicalStatus,
  formatDocumentModality,
  isAlreadyHumanPhrase,
  titleCaseTokens,
} from "./clinicalEnumLabels";

const ROLE_SLUG_LABELS: Record<string, string> = {
  sysadmin: "System Administrator",
  system_admin: "System Administrator",
  system_administrator: "System Administrator",
  sponsor_admin: "Sponsor Administrator",
  super_admin: "Sponsor Administrator",
  admin: "Sponsor Administrator",
  sponsor_designer: "Protocol Designer",
  study_designer: "Protocol Designer",
  sponsor_study_designer: "Protocol Designer",
  designer: "Protocol Designer",
  sponsor_dm: "Data Manager",
  sponsor_data_manager: "Data Manager",
  data_manager: "Data Manager",
  dm: "Data Manager",
  sponsor_mm: "Medical Monitor",
  sponsor_medical_monitor: "Medical Monitor",
  medical_monitor: "Medical Monitor",
  mm: "Medical Monitor",
  safety_reviewer: "Pharmacovigilance & Safety",
  safety_officer: "Pharmacovigilance & Safety",
  pharmacovigilance: "Pharmacovigilance & Safety",
  sponsor_statistician: "Biostatistician",
  statistician: "Biostatistician",
  biostatistician: "Biostatistician",
  unblinded_statistician: "Unblinded Statistician",
  lead_unblinded_statistician: "Unblinded Statistician",
  idmc: "IDMC Member",
  dsmb: "DSMB Member",
  emergency_unblinder: "Emergency Unblinder",
  principal_investigator: "Principal Investigator",
  pi: "Principal Investigator",
  lead_investigator: "Lead Investigator",
  site_investigator: "Site Investigator",
  investigator: "Site Investigator",
  investigator_user: "Site Investigator",
  sub_investigator: "Sub-Investigator",
  authorized_er_physician: "Authorized ER Physician",
  er_physician: "Authorized ER Physician",
  crc: "Clinical Research Coordinator",
  site_crc: "Clinical Research Coordinator",
  site_coordinator: "Clinical Research Coordinator",
  study_coordinator: "Clinical Research Coordinator",
  coordinator: "Clinical Research Coordinator",
  clinical_research_coordinator: "Clinical Research Coordinator",
  trial_coordinator: "Trial Coordinator",
  cra: "Clinical Research Associate",
  clinical_research_associate: "Clinical Research Associate",
  cra_monitor: "Clinical Research Associate",
  monitor: "Clinical Monitor",
  external_monitor: "External Clinical Monitor",
  cro_monitor: "External Clinical Monitor",
  protocol_reviewer: "Protocol Reviewer",
  reviewer: "Protocol Reviewer",
  finance_officer: "Finance Officer",
  grants_manager: "Grants Manager",
  pharmacist: "Site Pharmacist",
  site_pharmacist: "Site Pharmacist",
  unblinded_pharmacist: "Unblinded Pharmacist",
  auditor: "Auditor",
  tmf_auditor: "eTMF Auditor",
  inspector: "Regulatory Inspector",
  regulatory_inspector: "Regulatory Inspector",
  regulatory_affairs: "Regulatory Affairs",
  subject: "Participant",
  participant: "Participant",
};

/**
 * Formats an RBAC role slug or alias into a readable clinical role title,
 * preserving already-formatted human role labels verbatim.
 */
export function formatRoleLabel(
  role: string | null | undefined,
  fallback = ""
): string {
  const trimmed = String(role ?? "").trim();
  if (!trimmed) return fallback;

  const slug = trimmed.toLowerCase().replace(/[\s-]+/g, "_");
  if (ROLE_SLUG_LABELS[slug]) {
    if (isAlreadyHumanPhrase(trimmed) && trimmed.includes(" ")) {
      return trimmed;
    }
    return ROLE_SLUG_LABELS[slug];
  }

  return isAlreadyHumanPhrase(trimmed) ? trimmed : titleCaseTokens(trimmed);
}

/**
 * Formats a collection of role slugs into a comma-separated clinical role list.
 */
export function formatRoleList(
  roles: Iterable<string | null | undefined> | null | undefined,
  fallback = "Assigned clinical user"
): string {
  if (!roles) return fallback;
  const seen = new Set<string>();
  const labels: string[] = [];
  for (const raw of roles) {
    const label = formatRoleLabel(raw);
    if (label && !seen.has(label)) {
      seen.add(label);
      labels.push(label);
    }
  }
  return labels.length > 0 ? labels.join(", ") : fallback;
}

export { formatClinicalEnum, formatClinicalStatus, formatDocumentModality };
export {
  extractAiProvenanceAttributes,
  type ProvenanceAttribute,
} from "./aiProvenanceLabels";
