<script setup lang="ts">
import { computed, reactive, ref, watch } from "vue";
import { ClinicalDataTable, ClinicalDrawer } from "ui/components";
import type { AssureCapaSummary } from "../../composables/useAssureQualityQueries";
import {
  createIdempotencyKey,
  formatAssureAccessError,
  useAssureKriReviewsQuery,
  useRecordKriSignalReviewMutation,
  type KriSignalEvaluationSummary,
} from "../../composables/useAssureKriQueries";
import { formatUtcTimestamp } from "./assureQualityFormatting";
import {
  KRI_GROUP_COLUMNS,
  formatRatePercent,
  groupRiskClass,
} from "./assureKriFormatting";

const props = defineProps<{
  modelValue: boolean;
  evaluation: KriSignalEvaluationSummary | null;
  policyCode: string;
  studyKey: string | null;
  tenantKey: string;
  openCapas: readonly AssureCapaSummary[];
  canReviewKri: boolean;
}>();

const emit = defineEmits<{
  (e: "update:modelValue", value: boolean): void;
  (e: "reviewed", message: string): void;
}>();

const evaluationId = computed(() => props.evaluation?.evaluation_id ?? null);
const studyKeyRef = computed(() => props.studyKey);
const drawerEnabled = computed(() =>
  Boolean(props.modelValue && evaluationId.value && props.studyKey)
);

const reviewsQuery = useAssureKriReviewsQuery(
  evaluationId,
  studyKeyRef,
  drawerEnabled
);
const recordReviewMutation = useRecordKriSignalReviewMutation();
const formError = ref<string | null>(null);
const submissionIdempotencyKey = ref(createIdempotencyKey("assure-kri-review"));

const reviewForm = reactive({
  groupCode: "",
  decision: "Escalate to CAPA",
  linkedCapaId: "",
  rationale: "",
  reasonForChange: "",
});

const drawerTitle = computed(() => {
  if (!props.evaluation) return "Signal Review";
  return `Signal Review — ${props.policyCode} (${props.evaluation.snapshot_label})`;
});

const reviews = computed(() => reviewsQuery.data.value ?? []);

watch(
  () => [props.modelValue, props.evaluation] as const,
  ([open, evalRow]) => {
    formError.value = null;
    if (!open || !evalRow) return;
    submissionIdempotencyKey.value = createIdempotencyKey("assure-kri-review");
    const firstGroup = evalRow.group_results?.[0]?.group_code ?? "";
    reviewForm.groupCode = firstGroup;
    reviewForm.decision = "Escalate to CAPA";
    reviewForm.linkedCapaId = props.openCapas[0]?.capa_id ?? "";
    reviewForm.rationale = "";
    reviewForm.reasonForChange = "";
  },
  { immediate: true }
);

function resolveCapaCode(capaId: string | null | undefined): string {
  if (!capaId) return "—";
  const match = props.openCapas.find((item) => item.capa_id === capaId);
  return match?.capa_code || "Linked CAPA";
}

async function handleSubmitReview(): Promise<void> {
  if (!props.evaluation || !props.studyKey || !props.tenantKey) return;
  formError.value = null;
  try {
    await recordReviewMutation.mutateAsync({
      evaluationId: props.evaluation.evaluation_id,
      tenantKey: props.tenantKey,
      studyKey: props.studyKey,
      groupCode: reviewForm.groupCode,
      decision: reviewForm.decision,
      rationale: reviewForm.rationale,
      linkedCapaId: reviewForm.linkedCapaId || null,
      reasonForChange: reviewForm.reasonForChange,
      idempotencyKey: submissionIdempotencyKey.value,
    });
    submissionIdempotencyKey.value = createIdempotencyKey("assure-kri-review");
    reviewForm.rationale = "";
    reviewForm.reasonForChange = "";
    emit(
      "reviewed",
      `Recorded signal review for ${props.policyCode} (${reviewForm.groupCode}).`
    );
  } catch (err) {
    formError.value = formatAssureAccessError(
      err,
      "Unable to record KRI signal review."
    );
  }
}
</script>

<template>
  <ClinicalDrawer
    :model-value="modelValue"
    position="right"
    panel-class="assure-kri-drawer"
    :title="drawerTitle"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div v-if="evaluation" class="assure-drawer-body">
      <section aria-labelledby="kri-site-breakdown-heading">
        <h3 id="kri-site-breakdown-heading" class="assure-drawer-section-title">
          Site-Group Breakdown
        </h3>
        <ClinicalDataTable
          plain
          density="compact"
          :interactive-rows="false"
          title="Site-Group Breakdown"
          aria-label="Site-Group Breakdown"
          :columns="KRI_GROUP_COLUMNS"
          :data="[...evaluation.group_results]"
          row-key="group_code"
          empty-message="No site-group results recorded."
        >
          <template #cell-group_code="{ row }">
            <span class="assure-site-name">{{ row.group_code }}</span>
          </template>
          <template #cell-rate="{ row }">
            <span class="assure-tabular">
              {{ formatRatePercent(row.rate) }}
            </span>
          </template>
          <template #cell-risk_classification="{ row }">
            <span :class="groupRiskClass(row.risk_classification)">
              {{ row.risk_classification }}
            </span>
          </template>
        </ClinicalDataTable>
      </section>

      <div
        v-if="formError"
        role="alert"
        class="assure-banner assure-banner-error"
      >
        {{ formError }}
      </div>

      <form
        v-if="canReviewKri"
        id="form-record-kri-review"
        class="assure-form"
        @submit.prevent="handleSubmitReview"
      >
        <div class="assure-field">
          <label for="kri-review-group">Site Group</label>
          <select
            id="kri-review-group"
            v-model="reviewForm.groupCode"
            class="assure-input"
            required
          >
            <option
              v-for="group in evaluation.group_results"
              :key="group.group_code"
              :value="group.group_code"
            >
              {{ group.group_code }}
            </option>
          </select>
        </div>

        <div class="assure-field">
          <label for="kri-review-decision">Decision</label>
          <select
            id="kri-review-decision"
            v-model="reviewForm.decision"
            class="assure-input"
          >
            <option value="Escalate to CAPA">Escalate to CAPA</option>
            <option value="Acknowledge & Monitor">
              Acknowledge &amp; Monitor
            </option>
            <option value="Dismiss Signal">Dismiss Signal</option>
          </select>
        </div>

        <div class="assure-field">
          <label for="kri-review-capa">Linked CAPA</label>
          <select
            id="kri-review-capa"
            v-model="reviewForm.linkedCapaId"
            class="assure-input assure-tabular"
          >
            <option value="">No CAPA Linked</option>
            <option
              v-for="capa in openCapas"
              :key="capa.capa_id"
              :value="capa.capa_id"
            >
              {{ capa.capa_code }} — {{ capa.summary }}
            </option>
          </select>
        </div>

        <div class="assure-field">
          <label for="kri-review-rationale">Rationale</label>
          <textarea
            id="kri-review-rationale"
            v-model="reviewForm.rationale"
            class="assure-input assure-textarea"
            rows="3"
            required
            placeholder="Document clinical quality assessment and site-level root cause..."
          />
        </div>

        <div class="assure-field">
          <label for="kri-review-reason">Reason for Change</label>
          <input
            id="kri-review-reason"
            v-model="reviewForm.reasonForChange"
            class="assure-input"
            required
            placeholder="Scheduled KRI signal review"
          />
        </div>

        <button
          id="btn-submit-kri-review"
          type="submit"
          class="assure-btn assure-btn-primary assure-btn-full"
          :disabled="recordReviewMutation.isPending.value"
        >
          {{
            recordReviewMutation.isPending.value
              ? "Recording..."
              : "Record Signal Review"
          }}
        </button>
      </form>

      <section
        v-if="reviews.length > 0"
        aria-labelledby="kri-review-history-heading"
      >
        <h3 id="kri-review-history-heading" class="assure-drawer-section-title">
          Recorded Signal Reviews
        </h3>
        <ul class="assure-review-history">
          <li v-for="review in reviews" :key="review.review_id">
            <div class="assure-review-meta">
              <strong>{{ review.group_code }}</strong> · {{ review.decision }}
              <span v-if="review.linked_capa_id" class="assure-mono">
                ({{ resolveCapaCode(review.linked_capa_id) }})
              </span>
            </div>
            <p class="assure-review-rationale">{{ review.rationale }}</p>
            <div class="assure-card-subtitle assure-tabular">
              {{ review.reviewed_by }} ·
              {{ formatUtcTimestamp(review.reviewed_at_utc) }}
            </div>
          </li>
        </ul>
      </section>
    </div>
  </ClinicalDrawer>
</template>
