export type FocusTarget =
  | string
  | HTMLElement
  | (() => HTMLElement | null)
  | Record<string, unknown>
  | undefined;

export interface Part11SigningMeaning {
  code: string;
  label: string;
  statement?: string;
}

export type Part11SigningAvailability =
  { canSign: true } | { canSign: false; reason: string; actionLabel?: string };

export interface Part11AttestationContext {
  recordTitle: string;
  recordType?: string;
  recordVersion: string;
  recordScope?: string;
  siteTimezone?: string;
  authenticatedSigner: { fullName: string; username: string };
  verifiedRole: string;
  meaningOptions: ReadonlyArray<Part11SigningMeaning | string>;
  allowRoleSelection?: boolean;
  availability?: Part11SigningAvailability;
}

export interface ClinicalSignatureSubmitPayload {
  username: string;
  password: string;
  totp: string | null;
  signerName: string;
  signerRole: string;
  meaningCode: string;
  meaningLabel: string;
  customReason?: string;
}
