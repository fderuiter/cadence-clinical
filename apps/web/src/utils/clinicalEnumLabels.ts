const CLINICAL_ENUM_LABELS: Record<string, string> = {
  TECHNICAL_QC: "Technical QC",
  CLINICAL_QC: "Clinical QC",
  CRA_QC_REQUIRED: "CRA QC Required",
  AUTO_CLASSIFY: "Auto-Classify",
  MANUAL_REVIEW: "Manual Review",
  PENDING_PI_SIGNATURE: "Pending PI Signature",
  SIGNED_OFF: "Signed Off",
  IN_PROGRESS: "In Progress",
  NOT_STARTED: "Not Started",
  ON_HOLD: "On Hold",
  LEDGER_SEALED: "Ledger Sealed",
  PDF_BINARY: "PDF Document",
  STRUCTURED_FORM: "Structured Form",
  TEXT: "Text Document",
  SIV: "Site Initiation (SIV)",
  IMV: "Interim Monitoring (IMV)",
  COV: "Close-Out (COV)",
  FOLLOW_UP_LETTER: "Follow-Up Letter",
  CONFIRMATION_LETTER: "Confirmation Letter",
  SITE_SELECTION: "Site Selection",
  INITIATION_VISIT: "Initiation Visit",
  SITE_ACTIVATION: "Site Activation",
  FIRST_SUBJECT_ENROLLED: "First Participant Enrolled",
  LAST_SUBJECT_LAST_VISIT: "Last Participant Last Visit",
  DB_LOCK: "Database Lock",
  PROCEDURE_DELTA: "Procedure Delta",
  PROTOCOL_OVERVIEW: "Protocol Overview",
  ATTESTATION_QUIZ: "Attestation & Assessment",
  PERMUTED_BLOCK: "Permuted Block",
  STRATIFIED_BLOCK: "Stratified Block",
  MINIMIZATION: "Minimization",
  SIMPLE: "Simple",
};

const PRESERVED_ACRONYMS: Record<string, string> = {
  qc: "QC",
  pi: "PI",
  crc: "CRC",
  cra: "CRA",
  dm: "DM",
  mm: "MM",
  er: "ER",
  cro: "CRO",
  idmc: "IDMC",
  dsmb: "DSMB",
  pdf: "PDF",
  csv: "CSV",
  zip: "ZIP",
  siv: "SIV",
  imv: "IMV",
  cov: "COV",
  crf: "CRF",
  ecrf: "eCRF",
  etmf: "eTMF",
  eisf: "eISF",
  econsent: "eConsent",
  gxp: "GxP",
  sae: "SAE",
  susar: "SUSAR",
  irb: "IRB",
  iec: "IEC",
  fda: "FDA",
  ema: "EMA",
  ich: "ICH",
  cdisc: "CDISC",
  odm: "ODM",
  usdm: "USDM",
  sdtm: "SDTM",
  adam: "ADaM",
  cdash: "CDASH",
  din: "DIN",
  ip: "IP",
  rtsm: "RTSM",
  ctms: "CTMS",
  edc: "EDC",
  sdv: "SDV",
  ai: "AI",
  id: "ID",
  sha256: "SHA-256",
};

export function titleCaseTokens(raw: string): string {
  return raw
    .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
    .split(/[\s_-]+/)
    .filter(Boolean)
    .map((word) => {
      const lower = word.toLowerCase();
      return (
        PRESERVED_ACRONYMS[lower] ??
        lower.charAt(0).toUpperCase() + lower.slice(1)
      );
    })
    .join(" ");
}

export function isAlreadyHumanPhrase(trimmed: string): boolean {
  if (!trimmed || trimmed.includes("_")) return false;
  return /[a-z]/.test(trimmed) && /[A-Z]/.test(trimmed);
}

/**
 * Formats a backend workflow status or enum token (`TECHNICAL_QC`, `PENDING_PI_SIGNATURE`,
 * `follow_up_letter`, etc.) into plain clinical copy while preserving regulatory acronyms.
 */
export function formatClinicalEnum(
  value: string | null | undefined,
  fallback = ""
): string {
  const trimmed = String(value ?? "").trim();
  if (!trimmed) return fallback;

  const normalizedKey = trimmed.toUpperCase().replace(/[\s-]+/g, "_");
  if (CLINICAL_ENUM_LABELS[normalizedKey]) {
    return CLINICAL_ENUM_LABELS[normalizedKey];
  }

  return isAlreadyHumanPhrase(trimmed) ? trimmed : titleCaseTokens(trimmed);
}

/**
 * Alias of `formatClinicalEnum` for workflow state badges and status pills.
 */
export function formatClinicalStatus(
  value: string | null | undefined,
  fallback = ""
): string {
  return formatClinicalEnum(value, fallback);
}

/**
 * Formats document storage/render modality codes (`PDF_BINARY`, `STRUCTURED_FORM`, `TEXT`).
 */
export function formatDocumentModality(
  modality: string | null | undefined,
  fallback = "Document"
): string {
  const trimmed = String(modality ?? "").trim();
  return trimmed ? formatClinicalEnum(trimmed, fallback) : fallback;
}
