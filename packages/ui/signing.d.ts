export function canonicalSerialize(obj: any): string;
export function generateCanonicalSignature(
  obj: any,
  key: string | Uint8Array
): Promise<string>;
export function generateGatewaySignature(
  userId: string,
  roles: string,
  timestamp: string,
  version: string | undefined,
  changeReason: string | null | undefined,
  secret: string | Uint8Array
): Promise<string>;
export function verifyGatewaySignature(
  signature: string,
  userId: string,
  roles: string,
  timestamp: string,
  version: string | undefined,
  changeReason: string | null | undefined,
  secret: string | Uint8Array
): Promise<boolean>;
export function sha256(message: string): Promise<string>;
export function validateNumericBounds(
  min: number | string | null | undefined,
  max: number | string | null | undefined
): { valid: boolean; message?: string };
export function validateField(
  fieldMeta: any,
  val: any,
  context?: any,
  evaluateASTFn?: any
): { valid: boolean; message?: string };
export function buildLedgerBlock(
  index: number,
  timestamp: string,
  action: string,
  details: any,
  reason: string,
  prevHash: string
): Promise<any>;
export function encryptAESGCM(
  plaintext: string,
  key: Uint8Array
): Promise<{ ciphertext: string; iv: string; tag: string }>;
export function decryptAESGCM(
  ciphertext: string,
  iv: string,
  tag: string,
  key: Uint8Array
): Promise<string>;
export function deriveSessionKey(
  pin: string,
  salt: string
): Promise<Uint8Array>;
export function deriveKeyFromPIN(
  pin: string,
  salt: string | Uint8Array,
  iterations?: number
): Promise<Uint8Array>;

export const SEMANTIC_ACTION_PATTERN: RegExp;
export const STEP_UP_ACTION_MAX_LENGTH: number;
export const SEMANTIC_ACTIONS: Readonly<{
  CTMS_DOA_SIGN_OFF: "ctms.doa.sign_off";
  ECONSENT_CAPTURE: "econsent.consent.capture";
  ECONSENT_RECONSENT_SIGN: "econsent.reconsent.sign";
  CEC_CHAIR_ADJUDICATE: "execution.cec.chair_adjudicate";
  CGT_BEDSIDE_VERIFY: "execution.cgt.bedside_verify";
  CGT_DESTRUCTION_CERTIFICATE: "execution.cgt.destruction_certificate";
  ETMF_DOCUMENT_SIGN_OFF: "etmf.document.sign_off";
  COLLECTION_SIGN: "collection.sign";
  SOA_APPROVE: "designer.soa.approve";
}>;
export function isValidStepUpAction(action: string | null | undefined): boolean;
export function isValidSemanticAction(
  semanticAction: string | null | undefined
): boolean;
export interface StepUpVerificationPayloadInput {
  username?: string | null;
  password: string;
  totp?: string | null;
  action: string;
  semanticAction?: string;
  semantic_action?: string;
  batchId?: string | null;
  batch_id?: string | null;
}
export interface StepUpVerificationPayload {
  username?: string;
  password: string;
  totp?: string;
  action: string;
  semantic_action: string;
  batch_id?: string;
}
export function buildStepUpVerificationPayload(
  input: StepUpVerificationPayloadInput
): StepUpVerificationPayload;
export function formatCgtBedsideBindingId(input?: {
  studyId?: string | null;
  subjectId?: string | null;
  din?: string | null;
  batchId?: string | null;
}): string;
export function formatCgtDestructionBindingId(input?: {
  studyId?: string | null;
  siteId?: string | null;
  lotNumber?: string | null;
  din?: string | null;
}): string;
export const STEP_UP_VERIFICATION_PATH: "/api/v1/auth/signature-verification";
export function resolveDefaultSemanticAction(action?: string | null): string;
export interface StepUpSignatureRequestInput {
  username?: string | null;
  password?: string;
  totp?: string | null;
  action: string;
  semanticAction?: string;
  semantic_action?: string;
  batchId?: string | null;
  batch_id?: string | null;
}
export interface StepUpSignatureRequestOptions<
  TResponse = { sig_token: string; expires_in?: number },
> {
  post: (path: string, body: StepUpVerificationPayload) => Promise<TResponse>;
  requireSigToken?: boolean;
  missingTokenMessage?: string;
}
export function requestStepUpSignature<
  TResponse = { sig_token: string; expires_in?: number },
>(
  input: StepUpSignatureRequestInput,
  options: StepUpSignatureRequestOptions<TResponse>
): Promise<TResponse>;

export const SIGNATURE_OTHER_REASON: "Other";
export const SIGNATURE_PASSWORD_INPUT_ATTRS: Readonly<{
  type: "password";
  inputmode: "text";
  autocomplete: "current-password";
  autocapitalize: "off";
  autocorrect: "off";
  spellcheck: "false";
}>;
export function requiresCustomSignatureReason(
  selectedReason: string | null | undefined
): boolean;
export function resolveSignatureReason(
  selectedReason: string | null | undefined,
  customReason?: string | null
): { valid: boolean; reason: string; error: string | null };
export function deriveSignerRoleFromClaims(
  claimsOrRoles: string[] | string | Record<string, any> | null | undefined,
  fallback?: string
): string;

export type CanonicalSignerRole =
  | "Subject"
  | "PI"
  | "Site CRC"
  | "Investigator"
  | "Sponsor Admin"
  | "Trial Data Manager"
  | "Sponsor Designer"
  | "Study Designer"
  | "Clinical Research Associate"
  | "Unblinded Statistician"
  | "Pharmacist"
  | "Data Manager"
  | "Auditor";

export const CANONICAL_SIGNER_ROLES: readonly CanonicalSignerRole[];

export interface Part11SigningMeaning {
  code: string;
  label: string;
  statement?: string;
}

export const DEFAULT_PART11_SIGNING_MEANINGS: readonly Part11SigningMeaning[];

export function formatSigningMeaningLabel(
  code: string | null | undefined
): string;

export function normalizeSigningMeanings(
  meanings?: ReadonlyArray<string | Part11SigningMeaning> | null
): Part11SigningMeaning[];

export function formatAttestationTimestamp(
  dateInput?: Date | string | number,
  siteTimezone?: string | null
): string;
