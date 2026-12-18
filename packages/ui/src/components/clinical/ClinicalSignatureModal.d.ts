import type { DefineComponent } from "vue";
import type {
  CanonicalSignerRole,
  Part11SigningMeaning,
} from "../../../signing.js";

export type Part11SigningAvailability =
  { canSign: true } | { canSign: false; reason: string; actionLabel?: string };

export interface Part11AttestationContext {
  recordTitle: string;
  recordType?: string;
  recordVersion: string;
  recordScope?: string;
  siteTimezone?: string;
  authenticatedSigner: { fullName: string; username: string };
  verifiedRole: CanonicalSignerRole | "Participant";
  meaningOptions: ReadonlyArray<Part11SigningMeaning>;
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

export const ClinicalSignatureModal: DefineComponent<
  {
    isOpen: boolean;
    attestation: Part11AttestationContext;
    id?: string;
    title?: string;
    closeLabel?: string;
    busy?: boolean;
    error?: string | Error | null;
    teleport?: boolean | string;
    restoreFocus?:
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | HTMLElement
      | string
      | null;
    fallbackFocus?:
      | import("vue").Ref<HTMLElement | null>
      | (() => HTMLElement | null)
      | HTMLElement
      | string
      | null;
    backdropClass?: string;
    showTotp?: boolean;
    credentialMode?: "password" | "pin";
    allowCustomReason?: boolean;
    customReasonLabel?: string;
    defaultMeaningCode?: string;
    attestationTimestamp?: Date | string | number;
    allowLegacyIdentityEdit?: boolean;
    showLegacyUsername?: boolean;
    showLegacyRoleSelect?: boolean;
    onSubmit?: (payload: ClinicalSignatureSubmitPayload) => void;
    onCancel?: () => void;
    onRetry?: () => void;
    "onDismiss-error"?: () => void;
    "onUnavailable-action"?: () => void;
  },
  {},
  any
>;
