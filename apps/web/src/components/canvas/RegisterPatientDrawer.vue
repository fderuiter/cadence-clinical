<template>
  <ClinicalDrawer
    id="register-patient-drawer"
    :model-value="open"
    title="Register patient"
    subtitle="Create a vault-backed patient identity with validated identifiers."
    size="lg"
    :dismissible="!registerMutation.isPending.value"
    :teleport="teleport"
    :restore-focus="true"
    @update:model-value="emit('update:open', $event)"
  >
    <div class="register-patient-drawer">
      <ClinicalGovernanceBanner
        v-if="!canRegister"
        id="register-patient-governance-banner"
        status="blocked"
        status-label="Registration restricted"
        summary="Your current grants do not include patient.register."
      />
      <ClinicalExplanation v-if="submissionError" :fallback-reason="submissionError" :code="submissionErrorCode" />

      <form id="register-patient-form" class="register-patient-form" novalidate @submit.prevent="handleSubmit">
        <section class="register-patient-section" aria-labelledby="patient-demographics-heading">
          <h3 id="patient-demographics-heading" class="register-patient-heading">
            Patient demographics (sealed in IdentityVault)
          </h3>
          <div class="register-patient-grid">
            <ClinicalInput
              id="patient-given-name"
              v-model="givenName"
              label="Given name"
              required
              autocomplete="given-name"
              :disabled="formDisabled"
              :error="fieldErrors.givenName"
            />
            <ClinicalInput
              id="patient-family-name"
              v-model="familyName"
              label="Family name"
              required
              autocomplete="family-name"
              :disabled="formDisabled"
              :error="fieldErrors.familyName"
            />
            <ClinicalInput
              id="patient-birth-date"
              v-model="birthDate"
              label="Date of birth"
              type="date"
              tabular-nums
              :disabled="formDisabled"
            />
            <ClinicalInput
              id="patient-email"
              v-model="email"
              label="Email (optional)"
              type="email"
              autocomplete="email"
              :disabled="formDisabled"
            />
          </div>
        </section>

        <section class="register-patient-section" aria-labelledby="patient-identifiers-heading">
          <div class="register-patient-section-header">
            <h3 id="patient-identifiers-heading" class="register-patient-heading">Patient identifiers</h3>
            <button
              type="button"
              class="register-patient-add-btn"
              :disabled="formDisabled || identifierTypes.length === 0"
              @click="addIdentifierRow"
            >
              Add identifier
            </button>
          </div>

          <p v-if="identifierTypesQuery.isLoading.value" class="register-patient-note" role="status">
            Loading tenant identifier policies…
          </p>
          <p v-else-if="identifierTypes.length === 0" class="register-patient-note" role="status">
            No active identifier types are configured for this tenant.
          </p>

          <div
            v-for="(row, index) in identifierRows"
            :key="row.key"
            class="register-patient-id-card"
            :data-testid="`patient-identifier-row-${index}`"
          >
            <div class="register-patient-grid">
              <ClinicalInput
                :id="`patient-id-type-${index}`"
                v-model="row.identifierTypeId"
                as="select"
                label="Identifier type"
                required
                :options="identifierTypeOptions"
                :disabled="formDisabled"
                :error="rowErrors[row.key]?.type"
              />
              <ClinicalInput
                :id="`patient-id-value-${index}`"
                v-model="row.value"
                label="Identifier value"
                required
                tabular-nums
                autocomplete="off"
                :hint="policyHint(row.identifierTypeId)"
                :disabled="formDisabled"
                :error="rowErrors[row.key]?.value"
              />
            </div>

            <div class="register-patient-row-meta">
              <ClinicalInput
                v-if="requiresLocation(row.identifierTypeId)"
                :id="`patient-id-location-${index}`"
                v-model="row.locationId"
                label="Location ID"
                required
                tabular-nums
                placeholder="UUID of assigning location"
                :disabled="formDisabled"
                :error="rowErrors[row.key]?.location"
              />
              <ClinicalFieldLayout :id="`patient-id-preferred-wrap-${index}`" label="Identifier actions" hide-label>
                <div class="register-patient-row-actions">
                  <button
                    v-if="identifierRows.length > 1"
                    type="button"
                    class="register-patient-remove-btn"
                    :disabled="formDisabled"
                    @click="removeIdentifierRow(row.key)"
                  >
                    Remove
                  </button>
                </div>
              </ClinicalFieldLayout>
            </div>
          </div>

          <ClinicalRadioGroup
            v-if="identifierRows.length > 0"
            id="patient-preferred-identifier"
            v-model="preferredRowKey"
            label="Preferred active identifier"
            :options="preferredRadioOptions"
          />
        </section>

        <section class="register-patient-section" aria-labelledby="patient-audit-heading">
          <h3 id="patient-audit-heading" class="register-patient-heading">Audit reason</h3>
          <ClinicalInput
            id="patient-change-reason"
            v-model="changeReason"
            label="Reason for registration"
            required
            placeholder="e.g. Initial patient intake registration"
            :disabled="formDisabled"
            :error="fieldErrors.changeReason"
          />
        </section>
      </form>
    </div>

    <template #footer="{ close }">
      <div class="register-patient-footer">
        <button type="button" class="register-patient-cancel-btn" :disabled="registerMutation.isPending.value" @click="close()">
          Cancel
        </button>
        <ClinicalGatedAction
          :permitted="canRegister"
          reason="Requires the patient.register capability."
          code="K.Authorization.Denied"
          label="Register patient"
        >
          <template #default="{ disabled }">
            <button
              id="register-patient-submit"
              type="submit"
              form="register-patient-form"
              class="register-patient-submit-btn"
              :disabled="disabled || registerMutation.isPending.value || identifierTypes.length === 0"
            >
              {{ registerMutation.isPending.value ? "Registering…" : "Register patient" }}
            </button>
          </template>
        </ClinicalGatedAction>
      </div>
    </template>
  </ClinicalDrawer>
</template>

<script setup lang="ts">
import { computed } from "vue";
import {
  ClinicalDrawer,
  ClinicalExplanation,
  ClinicalFieldLayout,
  ClinicalGatedAction,
  ClinicalGovernanceBanner,
  ClinicalInput,
  ClinicalRadioGroup,
} from "ui";
import { useRegisterPatientForm, type RegisteredPatientIdentity } from "../../composables/useRegisterPatientForm";

const props = withDefaults(defineProps<{ open: boolean; canRegister?: boolean; teleport?: boolean | string }>(), {
  canRegister: true,
  teleport: true,
});

const emit = defineEmits<{
  (e: "update:open", value: boolean): void;
  (e: "registered", patient: RegisteredPatientIdentity): void;
}>();

const {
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
} = useRegisterPatientForm(() => props.open);

const formDisabled = computed(() => !props.canRegister || registerMutation.isPending.value);

async function handleSubmit() {
  const registered = await submit(props.canRegister);
  if (registered) {
    emit("registered", registered);
    emit("update:open", false);
  }
}
</script>

<style scoped>
.register-patient-drawer,
.register-patient-form,
.register-patient-section { display: flex; flex-direction: column; gap: var(--space-3, 0.75rem); }
.register-patient-section-header,
.register-patient-row-meta,
.register-patient-footer { display: flex; align-items: center; justify-content: space-between; gap: var(--space-3, 0.75rem); }
.register-patient-footer { justify-content: flex-end; }
.register-patient-heading { margin: 0; font-size: var(--text-sm, 0.875rem); font-weight: 600; color: var(--color-text-primary, #1f2421); }
.register-patient-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(12rem, 1fr)); gap: var(--space-3, 0.75rem); }
.register-patient-id-card { display: flex; flex-direction: column; gap: var(--space-3, 0.75rem); padding: var(--space-3, 0.75rem); border: 1px solid var(--color-border-subtle, #e2e5e0); border-radius: var(--radius-md, 0.5rem); background: var(--color-surface-subtle, #f7f8f6); }
.register-patient-row-actions { display: flex; justify-content: flex-end; }
.register-patient-note { margin: 0; font-size: var(--text-sm, 0.875rem); color: var(--color-text-secondary, #4b5550); }
.register-patient-add-btn,
.register-patient-remove-btn,
.register-patient-cancel-btn,
.register-patient-submit-btn { padding: 0.45rem 0.9rem; border-radius: var(--radius-sm, 0.375rem); font-size: var(--text-sm, 0.875rem); font-weight: 500; cursor: pointer; }
.register-patient-add-btn,
.register-patient-cancel-btn { border: 1px solid var(--color-border-default, #cfd5ce); background: var(--color-surface-default, #ffffff); color: var(--color-text-primary, #1f2421); }
.register-patient-remove-btn { border: 1px solid var(--color-border-danger, #d98282); background: transparent; color: var(--color-text-danger, #9b2c2c); }
.register-patient-submit-btn { border: 1px solid var(--color-accent-primary, #1d5b4c); background: var(--color-accent-primary, #1d5b4c); color: #ffffff; }
.register-patient-submit-btn:disabled,
.register-patient-add-btn:disabled,
.register-patient-remove-btn:disabled,
.register-patient-cancel-btn:disabled { opacity: 0.55; cursor: not-allowed; }
</style>
