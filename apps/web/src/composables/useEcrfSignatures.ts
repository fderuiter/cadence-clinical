import { computed, ref, type Ref } from "vue";
import { formatObservationValue } from "../api/observationValue";
import type {
  EcrfForm,
  EcrfFormItem,
  EcrfFormSignedValue,
  EcrfSignatureMeaning,
} from "../api/ecrfFormsApi";
import { canSignForms } from "../canvas/authority";
import { useAuthStore } from "../stores/auth.js";

export const ECRF_INVESTIGATOR_REASONS = [
  "Investigator Certification",
  "INVESTIGATOR_SIGNATURE",
  "CLINICAL_QC",
];

const MEANING_LABELS: Record<string, string> = {
  approved: "Approved",
  responsibility: "Responsibility",
};

export function meaningLabel(meaning: string): string {
  return MEANING_LABELS[meaning.toLowerCase()] ?? meaning;
}

function parseSignatureMeaning(
  rawMeaning: string | undefined
): EcrfSignatureMeaning | null {
  const normalized = (rawMeaning ?? "").trim().toLowerCase();
  if (normalized === "responsibility" || normalized === "approved") {
    return normalized;
  }
  return null;
}

function resolveSigningReason(
  signingReason: string,
  changeReason: string | undefined
): string {
  const modalReason = changeReason?.trim();
  return modalReason ? modalReason : signingReason.trim();
}

/**
 * 21 CFR Part 11 eCRF form attestation state, authority resolution, superseded
 * value diff helpers, and SignatureCaptureModal step-up callback (#5463).
 */
export function useEcrfSignatures(options: {
  form: Ref<EcrfForm | null>;
  items: Ref<EcrfFormItem[]>;
  dirty: Ref<boolean>;
  signing: Ref<boolean>;
  sign: (
    meaning: EcrfSignatureMeaning,
    sigToken: string,
    signingReason: string
  ) => Promise<{ kind: string; message?: string } | null | undefined>;
}) {
  const { form, items, dirty, signing, sign } = options;
  const authStore = useAuthStore();

  const signMeaning = ref<EcrfSignatureMeaning>("approved");
  const showSignModal = ref(false);

  const hasSignAuthority = computed(() => {
    if (typeof form.value?.can_sign === "boolean") {
      return form.value.can_sign;
    }
    return authStore.isAuthenticated ? canSignForms(authStore) : true;
  });

  const signerUsername = computed(() => authStore.identity?.username ?? "");
  const signerFullName = computed(() => {
    const identity = authStore.identity;
    if (!identity) return "";
    const fullName = [identity.firstName, identity.lastName]
      .filter(Boolean)
      .join(" ")
      .trim();
    return fullName || identity.username || "";
  });

  /** Why the form cannot be signed now, or null when it can. */
  const signHint = computed(() => {
    if (!form.value || signing.value) return null;
    if (dirty.value) return "Save or discard your changes before signing.";
    if (!form.value.content_hash) return "The form has no values to sign yet.";
    const blockers = form.value.readiness_blockers ?? [];
    if (blockers.length > 0) {
      return `Cannot sign until readiness blockers are resolved: ${blockers.join("; ")}.`;
    }
    return null;
  });

  const itemsById = computed(() => {
    const byId = new Map<string, EcrfFormItem>();
    for (const item of items.value) {
      if (!byId.has(item.item_id)) {
        byId.set(item.item_id, item);
      }
    }
    return byId;
  });

  function currentOf(itemId: string): EcrfFormItem | undefined {
    return itemsById.value.get(itemId);
  }

  function currentValueText(itemId: string): string {
    const current = currentOf(itemId);
    return current?.value ? formatObservationValue(current.value) : "No value";
  }

  function changedSince(signed: EcrfFormSignedValue): boolean {
    const current = currentOf(signed.item_id);
    return !current || Number(current.revision) !== Number(signed.revision);
  }

  function setSignMeaningFromModal(rawMeaning: string) {
    const parsed = parseSignatureMeaning(rawMeaning);
    if (parsed) {
      signMeaning.value = parsed;
    }
  }

  /** The signature dialog's callback: it has the step-up token, the reason for change, and optional attestation metadata. */
  async function signWithToken(
    sigToken: string,
    signingReason: string,
    metadata?: { meaningOfSigning?: string; changeReason?: string }
  ) {
    const resolvedMeaning =
      parseSignatureMeaning(metadata?.meaningOfSigning) ?? signMeaning.value;
    signMeaning.value = resolvedMeaning;
    const cleanReason = resolveSigningReason(
      signingReason,
      metadata?.changeReason
    );
    const result = await sign(resolvedMeaning, sigToken, cleanReason);
    if (!result || result.kind !== "signed") {
      throw new Error(result?.message ?? "The form could not be signed.");
    }
    return result;
  }

  return {
    ECRF_INVESTIGATOR_REASONS,
    signMeaning,
    setSignMeaningFromModal,
    showSignModal,
    hasSignAuthority,
    signerUsername,
    signerFullName,
    meaningLabel,
    signHint,
    currentOf,
    currentValueText,
    changedSince,
    signWithToken,
  };
}
