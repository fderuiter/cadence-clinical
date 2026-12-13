import { computed, ref, watch, type MaybeRefOrGetter } from "vue";
import {
  createIdempotencyKey,
  type IdentifierTypePolicy,
  type RegisteredPatientIdentity,
} from "../api/patientIdentityApi";
import {
  useIdentifierTypesQuery,
  useRegisterPatientMutation,
} from "./usePatientIdentityQueries";

export type { IdentifierTypePolicy, RegisteredPatientIdentity };

export interface IdentifierRowDraft {
  key: string;
  identifierTypeId: string;
  value: string;
  locationId: string;
}

export interface RegisterPatientFieldErrors {
  givenName?: string;
  familyName?: string;
  changeReason?: string;
}

export interface IdentifierRowErrors {
  type?: string;
  value?: string;
  location?: string;
}

function validateIdentifierRow(
  row: IdentifierRowDraft,
  policy: IdentifierTypePolicy | undefined
): IdentifierRowErrors {
  const errors: IdentifierRowErrors = {};
  if (!policy) {
    errors.type = "Select an identifier type.";
  }
  const trimmedValue = row.value.trim();
  if (!trimmedValue) {
    errors.value = "Identifier value cannot be blank.";
  } else if (policy?.regex_pattern) {
    try {
      if (!new RegExp(policy.regex_pattern).test(trimmedValue)) {
        errors.value = `Value does not match ${policy.code} format.`;
      }
    } catch {
      // Server performs authoritative ReDoS-safe validation.
    }
  }
  if (policy?.uniqueness_scope === "Location" && !row.locationId.trim()) {
    errors.location =
      "Location ID is required for location-scoped identifiers.";
  }
  return errors;
}

function extractErrorCode(error: unknown): string {
  if (error && typeof error === "object" && "code" in error) {
    return String((error as { code?: unknown }).code ?? "");
  }
  return "";
}

export function useRegisterPatientForm(open: MaybeRefOrGetter<boolean>) {
  const identifierTypesQuery = useIdentifierTypesQuery(open);
  const registerMutation = useRegisterPatientMutation();

  const identifierTypes = computed<IdentifierTypePolicy[]>(
    () => identifierTypesQuery.data.value ?? []
  );

  const policyById = computed(() => {
    const map = new Map<string, IdentifierTypePolicy>();
    for (const policy of identifierTypes.value) {
      map.set(policy.id, policy);
    }
    return map;
  });

  const identifierTypeOptions = computed(() =>
    identifierTypes.value.map((policy) => ({
      value: policy.id,
      label: `${policy.display_name} (${policy.code})`,
    }))
  );

  const givenName = ref("");
  const familyName = ref("");
  const birthDate = ref("");
  const email = ref("");
  const changeReason = ref("Initial patient registration");
  const preferredRowKey = ref("row-0");
  const identifierRows = ref<IdentifierRowDraft[]>([
    { key: "row-0", identifierTypeId: "", value: "", locationId: "" },
  ]);
  const submissionError = ref("");
  const submissionErrorCode = ref("");
  const fieldErrors = ref<RegisterPatientFieldErrors>({});
  const rowErrors = ref<Record<string, IdentifierRowErrors>>({});
  let rowCounter = 1;

  const preferredRadioOptions = computed(() =>
    identifierRows.value.map((row, index) => {
      const policy = policyById.value.get(row.identifierTypeId);
      const suffix = row.value.trim() ? ` · ${row.value.trim()}` : "";
      const label = policy
        ? `${policy.code}${suffix}`
        : `Identifier ${index + 1}`;
      return { value: row.key, label };
    })
  );

  watch(
    identifierTypes,
    (policies) => {
      if (policies.length === 0) return;
      const defaultId =
        policies.find((p) => p.is_required_for_registration)?.id ??
        policies[0].id;
      for (const row of identifierRows.value) {
        if (!row.identifierTypeId) {
          row.identifierTypeId = defaultId;
        }
      }
    },
    { immediate: true }
  );

  function addIdentifierRow() {
    identifierRows.value.push({
      key: `row-${rowCounter++}`,
      identifierTypeId: identifierTypes.value[0]?.id ?? "",
      value: "",
      locationId: "",
    });
  }

  function removeIdentifierRow(key: string) {
    identifierRows.value = identifierRows.value.filter(
      (row) => row.key !== key
    );
    if (preferredRowKey.value === key && identifierRows.value.length > 0) {
      preferredRowKey.value = identifierRows.value[0].key;
    }
  }

  function requiresLocation(identifierTypeId: string): boolean {
    return (
      policyById.value.get(identifierTypeId)?.uniqueness_scope === "Location"
    );
  }

  function policyHint(identifierTypeId: string): string {
    const policy = policyById.value.get(identifierTypeId);
    if (!policy) return "";
    const parts: string[] = [];
    if (policy.uniqueness_scope !== "None") {
      parts.push(`${policy.uniqueness_scope} uniqueness`);
    }
    if (policy.check_digit_algorithm !== "None") {
      parts.push(`${policy.check_digit_algorithm} check digit`);
    }
    return parts.join(" · ");
  }

  function validateForm(): boolean {
    const nextFieldErrors: RegisterPatientFieldErrors = {};
    if (!givenName.value.trim())
      nextFieldErrors.givenName = "Given name is required.";
    if (!familyName.value.trim())
      nextFieldErrors.familyName = "Family name is required.";
    if (!changeReason.value.trim()) {
      nextFieldErrors.changeReason = "A reason for registration is required.";
    }

    const nextRowErrors: Record<string, IdentifierRowErrors> = {};
    for (const row of identifierRows.value) {
      const errors = validateIdentifierRow(
        row,
        policyById.value.get(row.identifierTypeId)
      );
      if (errors.type || errors.value || errors.location) {
        nextRowErrors[row.key] = errors;
      }
    }

    fieldErrors.value = nextFieldErrors;
    rowErrors.value = nextRowErrors;
    return (
      Object.keys(nextFieldErrors).length === 0 &&
      Object.keys(nextRowErrors).length === 0
    );
  }

  async function submit(
    canRegister: boolean
  ): Promise<RegisteredPatientIdentity | null> {
    submissionError.value = "";
    submissionErrorCode.value = "";
    if (!canRegister || !validateForm()) {
      return null;
    }

    try {
      return await registerMutation.mutateAsync({
        idempotencyKey: createIdempotencyKey("register-patient"),
        payload: {
          given_name: givenName.value.trim(),
          family_name: familyName.value.trim(),
          birth_date: birthDate.value.trim() || null,
          email: email.value.trim() || null,
          identifiers: identifierRows.value.map((row) => ({
            identifier_type_id: row.identifierTypeId,
            value: row.value.trim(),
            location_id: requiresLocation(row.identifierTypeId)
              ? row.locationId.trim()
              : null,
            is_preferred: row.key === preferredRowKey.value,
          })),
          reason: changeReason.value.trim(),
        },
      });
    } catch (error) {
      submissionError.value =
        error instanceof Error ? error.message : "Unable to register patient.";
      submissionErrorCode.value = extractErrorCode(error);
      return null;
    }
  }

  return {
    identifierTypesQuery,
    registerMutation,
    identifierTypes,
    identifierTypeOptions,
    givenName,
    familyName,
    birthDate,
    email,
    changeReason,
    preferredRowKey,
    identifierRows,
    submissionError,
    submissionErrorCode,
    fieldErrors,
    rowErrors,
    preferredRadioOptions,
    addIdentifierRow,
    removeIdentifierRow,
    requiresLocation,
    policyHint,
    submit,
  };
}
