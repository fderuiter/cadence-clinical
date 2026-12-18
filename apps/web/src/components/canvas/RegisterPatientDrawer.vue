<template>
  <ClinicalDrawer
    id="register-patient-drawer"
    :model-value="open"
    title="Register patient"
    subtitle="Create a vault-backed patient identity with validated identifiers."
    size="lg"
    :dismissible="!form.registerMutation.isPending.value"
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
      <ClinicalExplanation
        v-if="form.submissionError.value"
        :fallback-reason="form.submissionError.value"
        :code="form.submissionErrorCode.value"
      />

      <form
        id="register-patient-form"
        class="register-patient-form"
        novalidate
        @submit.prevent="handleSubmit"
      >
        <section
          class="register-patient-section"
          aria-labelledby="patient-demographics-heading"
        >
          <h3
            id="patient-demographics-heading"
            class="register-patient-heading"
          >
            Patient demographics (sealed in IdentityVault)
          </h3>
          <div class="register-patient-grid">
            <ClinicalInput
              id="patient-given-name"
              v-model="form.givenName.value"
              label="Given name"
              required
              autocomplete="given-name"
              :disabled="formDisabled"
              :error="form.fieldErrors.value.givenName"
            />
            <ClinicalInput
              id="patient-family-name"
              v-model="form.familyName.value"
              label="Family name"
              required
              autocomplete="family-name"
              :disabled="formDisabled"
              :error="form.fieldErrors.value.familyName"
            />
            <ClinicalInput
              id="patient-birth-date"
              v-model="form.birthDate.value"
              label="Date of birth"
              type="date"
              tabular-nums
              :disabled="formDisabled"
            />
            <ClinicalInput
              id="patient-email"
              v-model="form.email.value"
              label="Email (optional)"
              type="email"
              autocomplete="email"
              :disabled="formDisabled"
            />
          </div>
        </section>

        <section
          class="register-patient-section"
          aria-labelledby="patient-identifiers-heading"
        >
          <div class="register-patient-section-header">
            <h3
              id="patient-identifiers-heading"
              class="register-patient-heading"
            >
              Patient identifiers
            </h3>
            <button
              type="button"
              class="register-patient-add-btn"
              :disabled="
                formDisabled || form.identifierTypes.value.length === 0
              "
              @click="form.addIdentifierRow"
            >
              Add identifier
            </button>
          </div>

          <p
            v-if="form.identifierTypesQuery.isLoading.value"
            class="register-patient-note"
            role="status"
          >
            Loading tenant identifier policies…
          </p>
          <p
            v-else-if="form.identifierTypes.value.length === 0"
            class="register-patient-note"
            role="status"
          >
            No active identifier types are configured for this tenant.
          </p>

          <div
            v-for="(row, index) in form.identifierRows.value"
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
                :options="form.identifierTypeOptions.value"
                :disabled="formDisabled"
                :error="form.rowErrors.value[row.key]?.type"
              />
              <ClinicalInput
                :id="`patient-id-value-${index}`"
                v-model="row.value"
                label="Identifier value"
                required
                tabular-nums
                autocomplete="off"
                :hint="form.policyHint(row.identifierTypeId)"
                :disabled="formDisabled"
                :error="form.rowErrors.value[row.key]?.value"
              />
            </div>

            <div class="register-patient-row-meta">
              <ClinicalInput
                v-if="form.requiresLocation(row.identifierTypeId)"
                :id="`patient-id-location-${index}`"
                v-model="row.locationId"
                label="Location ID"
                required
                tabular-nums
                placeholder="UUID of assigning location"
                :disabled="formDisabled"
                :error="form.rowErrors.value[row.key]?.location"
              />
              <ClinicalFieldLayout
                :id="`patient-id-preferred-wrap-${index}`"
                label="Identifier actions"
                hide-label
              >
                <div class="register-patient-row-actions">
                  <button
                    v-if="form.identifierRows.value.length > 1"
                    type="button"
                    class="register-patient-remove-btn"
                    :disabled="formDisabled"
                    @click="form.removeIdentifierRow(row.key)"
                  >
                    Remove
                  </button>
                </div>
              </ClinicalFieldLayout>
            </div>
          </div>

          <ClinicalRadioGroup
            v-if="form.identifierRows.value.length > 0"
            id="patient-preferred-identifier"
            v-model="form.preferredRowKey.value"
            label="Preferred active identifier"
            :options="form.preferredRadioOptions.value"
          />
        </section>

        <section
          class="register-patient-section"
          aria-labelledby="patient-audit-heading"
        >
          <h3 id="patient-audit-heading" class="register-patient-heading">
            Audit reason
          </h3>
          <ClinicalInput
            id="patient-change-reason"
            v-model="form.changeReason.value"
            label="Reason for registration"
            required
            placeholder="e.g. Initial patient intake registration"
            :disabled="formDisabled"
            :error="form.fieldErrors.value.changeReason"
          />
        </section>
      </form>
    </div>

    <template #footer="{ close }">
      <div class="register-patient-footer">
        <button
          type="button"
          class="register-patient-cancel-btn"
          :disabled="form.registerMutation.isPending.value"
          @click="close()"
        >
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
              :disabled="
                disabled ||
                form.registerMutation.isPending.value ||
                form.identifierTypes.value.length === 0
              "
            >
              {{
                form.registerMutation.isPending.value
                  ? "Registering…"
                  : "Register patient"
              }}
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
} from "ui/components";
import {
  useRegisterPatientForm,
  type RegisteredPatientIdentity,
} from "../../composables/useRegisterPatientForm";

const props = withDefaults(
  defineProps<{
    open: boolean;
    canRegister?: boolean;
    teleport?: boolean | string;
  }>(),
  {
    canRegister: true,
    teleport: true,
  }
);

const emit = defineEmits<{
  (e: "update:open", value: boolean): void;
  (e: "registered", patient: RegisteredPatientIdentity): void;
}>();

const form = useRegisterPatientForm(() => props.open);

const formDisabled = computed(
  () => !props.canRegister || form.registerMutation.isPending.value
);

async function handleSubmit() {
  const registered = await form.submit(props.canRegister);
  if (registered) {
    emit("registered", registered);
    emit("update:open", false);
  }
}
</script>

<style scoped src="./RegisterPatientDrawer.css"></style>
