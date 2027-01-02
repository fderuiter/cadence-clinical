<script setup lang="ts">
import { computed, defineAsyncComponent, ref } from "vue";
import type { AssureCapaSummary } from "../../composables/useAssureQualityQueries";
import {
  formatAssureAccessError,
  useAssureKriEvaluationsQuery,
  useAssureKriMappingsQuery,
  useAssureKriPoliciesQuery,
  useCreateKriMappingMutation,
  useCreateKriPolicyMutation,
  useEvaluateKriSignalsMutation,
  type CreateKriMeasureMappingInput,
  type CreateKriPolicyInput,
  type EvaluateKriSignalsInput,
  type KriSignalEvaluationSummary,
} from "../../composables/useAssureKriQueries";
import AssureKriPolicyModal from "./AssureKriPolicyModal.vue";
import AssureKriMappingModal from "./AssureKriMappingModal.vue";
import AssureKriEvaluateModal from "./AssureKriEvaluateModal.vue";
import AssureKriEvaluationsTable from "./AssureKriEvaluationsTable.vue";
import AssureKriPoliciesTable from "./AssureKriPoliciesTable.vue";

const AssureKriSignalReviewDrawer = defineAsyncComponent(
  () => import("./AssureKriSignalReviewDrawer.vue")
);

const props = defineProps<{
  studyKey: string | null;
  tenantKey: string;
  capas: readonly AssureCapaSummary[];
  canReadKri: boolean;
  canWriteKri: boolean;
  canEvaluateKri: boolean;
  canReviewKri: boolean;
}>();

const emit = defineEmits<{
  (e: "notify", payload: { tone: "success" | "error"; text: string }): void;
}>();

const studyKeyRef = computed(() => props.studyKey);
const canReadRef = computed(() => props.canReadKri);
const policiesQuery = useAssureKriPoliciesQuery(studyKeyRef, canReadRef);
const mappingsQuery = useAssureKriMappingsQuery(
  studyKeyRef,
  undefined,
  canReadRef
);
const evaluationsQuery = useAssureKriEvaluationsQuery(
  studyKeyRef,
  undefined,
  canReadRef
);
const createPolicyMutation = useCreateKriPolicyMutation();
const createMappingMutation = useCreateKriMappingMutation();
const evaluateSignalsMutation = useEvaluateKriSignalsMutation();

const policyModalOpen = ref(false);
const mappingModalOpen = ref(false);
const evaluateModalOpen = ref(false);
const selectedEvaluation = ref<KriSignalEvaluationSummary | null>(null);

const policies = computed(() => policiesQuery.data.value ?? []);
const mappings = computed(() => mappingsQuery.data.value ?? []);
const evaluations = computed(() => evaluationsQuery.data.value ?? []);
const openCapas = computed(() =>
  props.capas.filter((c) => (c.status || "").toLowerCase() !== "closed")
);

const policyById = computed(
  () =>
    new Map(
      policies.value.map((p) => [
        p.policy_id,
        { code: p.policy_code, title: p.title },
      ])
    )
);

const mappingCountByPolicyId = computed(() => {
  const counts = new Map<string, number>();
  for (const m of mappings.value) {
    counts.set(m.policy_id, (counts.get(m.policy_id) ?? 0) + 1);
  }
  return counts;
});

const evaluationRows = computed(() =>
  evaluations.value.map((row) => {
    const info = policyById.value.get(row.policy_id);
    return {
      ...row,
      policy_label: info ? `${info.code} ${info.title}` : "KRI Policy",
    };
  })
);

const kriLoadError = computed(() => {
  const err =
    evaluationsQuery.error.value ||
    policiesQuery.error.value ||
    mappingsQuery.error.value;
  return err
    ? formatAssureAccessError(err, "Unable to load KRI monitoring data.")
    : null;
});

function resolvePolicyCode(policyId: string): string {
  return policyById.value.get(policyId)?.code || "KRI";
}

async function runKriAction(
  work: () => Promise<void>,
  successText: string,
  fallbackError: string
): Promise<void> {
  if (!props.studyKey || !props.tenantKey) return;
  try {
    await work();
    emit("notify", { tone: "success", text: successText });
  } catch (err) {
    emit("notify", {
      tone: "error",
      text: formatAssureAccessError(err, fallbackError),
    });
  }
}

const handleCreatePolicy = (
  p: Omit<CreateKriPolicyInput, "tenantKey" | "studyKey">
) =>
  runKriAction(
    async () => {
      await createPolicyMutation.mutateAsync({
        tenantKey: props.tenantKey,
        studyKey: props.studyKey!,
        ...p,
      });
      policyModalOpen.value = false;
    },
    `Created KRI policy ${p.policyCode}.`,
    "Unable to create KRI policy."
  );

const handleCreateMapping = (
  p: Omit<CreateKriMeasureMappingInput, "tenantKey" | "studyKey">
) =>
  runKriAction(
    async () => {
      await createMappingMutation.mutateAsync({
        tenantKey: props.tenantKey,
        studyKey: props.studyKey!,
        ...p,
      });
      mappingModalOpen.value = false;
    },
    `Mapped KRI measure ${p.mappingCode}.`,
    "Unable to map KRI measure."
  );

const handleEvaluateSignals = (
  p: Omit<EvaluateKriSignalsInput, "tenantKey" | "studyKey">
) =>
  runKriAction(
    async () => {
      selectedEvaluation.value = await evaluateSignalsMutation.mutateAsync({
        tenantKey: props.tenantKey,
        studyKey: props.studyKey!,
        ...p,
      });
      evaluateModalOpen.value = false;
    },
    `Evaluated KRI signals for ${p.snapshotLabel}.`,
    "Unable to evaluate KRI signals."
  );
</script>

<template>
  <div class="assure-column">
    <div v-if="!canReadKri" class="assure-banner" role="status">
      Your current study role does not include KRI monitoring read access.
      Contact your Study Administrator if access is required.
    </div>
    <div
      v-else-if="kriLoadError"
      class="assure-banner assure-banner-error"
      role="alert"
    >
      {{ kriLoadError }}
    </div>

    <template v-if="canReadKri">
      <AssureKriEvaluationsTable
        :rows="evaluationRows"
        :has-policies="policies.length > 0"
        :can-write-kri="canWriteKri"
        :can-evaluate-kri="canEvaluateKri"
        @new-policy="policyModalOpen = true"
        @map-measure="mappingModalOpen = true"
        @evaluate-signals="evaluateModalOpen = true"
        @select-evaluation="selectedEvaluation = $event"
      />
      <AssureKriPoliciesTable
        :policies="policies"
        :mapping-count-by-policy-id="mappingCountByPolicyId"
      />
    </template>

    <AssureKriPolicyModal
      v-model="policyModalOpen"
      :submitting="createPolicyMutation.isPending.value"
      @submit="handleCreatePolicy"
    />
    <AssureKriMappingModal
      v-model="mappingModalOpen"
      :policies="policies"
      :submitting="createMappingMutation.isPending.value"
      @submit="handleCreateMapping"
    />
    <AssureKriEvaluateModal
      v-model="evaluateModalOpen"
      :policies="policies"
      :submitting="evaluateSignalsMutation.isPending.value"
      @submit="handleEvaluateSignals"
    />
    <AssureKriSignalReviewDrawer
      v-if="selectedEvaluation"
      :model-value="Boolean(selectedEvaluation)"
      :evaluation="selectedEvaluation"
      :policy-code="resolvePolicyCode(selectedEvaluation.policy_id)"
      :study-key="studyKey"
      :tenant-key="tenantKey"
      :open-capas="openCapas"
      :can-review-kri="canReviewKri"
      @update:model-value="if (!$event) selectedEvaluation = null;"
      @reviewed="emit('notify', { tone: 'success', text: $event })"
    />
  </div>
</template>
