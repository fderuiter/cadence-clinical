<template>
  <div class="ecrf-form-open">
    <p class="ecrf-form-hint">
      <template v-if="enrollmentContext">
        Choose a form specification and visit for
        {{ enrollmentContext.subjectCode || "this participant" }}, then enter
        when the values were collected.
      </template>
      <template v-else>
        Each form is opened once for a participant's visit and then saved a page
        at a time. Select an opened form below, or open a new one for a
        participant.
      </template>
    </p>
    <form
      v-if="!enrollmentContext"
      class="ecrf-form-reuse-block"
      @submit.prevent="submitReuse"
    >
      <div class="ecrf-form-row">
        <label for="ecrf-existing-form-select">Opened form</label>
        <select
          id="ecrf-existing-form-select"
          v-model="selectedExistingFormId"
          @change="onSelectExistingForm"
        >
          <option value="">
            {{
              existingFormsLoading
                ? "Loading opened forms…"
                : availableEnrollmentForms.length > 0
                  ? "Select an opened form…"
                  : "No opened forms listed yet"
            }}
          </option>
          <option
            v-for="existing in availableEnrollmentForms"
            :key="existing.form_id"
            :value="existing.form_id"
          >
            {{ formatExistingFormLabel(existing) }}
          </option>
        </select>
        <button
          id="ecrf-form-load"
          class="btn btn-secondary"
          type="submit"
          :disabled="loading || !reuseId"
        >
          Load form
        </button>
      </div>
      <details class="ecrf-direct-id-disclosure">
        <summary class="ecrf-direct-id-summary">Enter form ID directly</summary>
        <div class="ecrf-form-row">
          <label for="ecrf-form-id">Form reference ID</label>
          <input
            id="ecrf-form-id"
            v-model.trim="reuseId"
            type="text"
            autocomplete="off"
            placeholder="Paste form reference ID"
          />
        </div>
      </details>
    </form>

    <div
      v-if="isScheduleLoading"
      id="ecrf-schedule-skeleton"
      data-testid="ecrf-schedule-skeleton"
      role="status"
      aria-label="Loading form schedule options"
    >
      <SkeletonLoader :lines="3" />
    </div>

    <div
      v-else-if="effectiveScheduleError"
      id="ecrf-schedule-error"
      data-testid="ecrf-schedule-error"
      class="ecrf-form-outcome ecrf-form-outcome--failed"
      role="alert"
    >
      <span>Form schedule options could not be loaded.</span>
      <SupportDetails :detail="effectiveScheduleError" />
      <button
        id="btn-retry-schedule"
        class="btn btn-secondary"
        type="button"
        @click="emit('retry-schedule')"
      >
        Retry
      </button>
    </div>

    <div
      v-else-if="effectiveGovernanceStatus === 'NoEffectiveVersion'"
      id="ecrf-governance-guidance"
      data-testid="ecrf-governance-guidance"
      class="ecrf-governance-banner"
      role="status"
    >
      <strong class="ecrf-governance-title">
        No effective protocol version at this site
      </strong>
      <p class="ecrf-governance-detail">
        {{ effectiveGovernanceGuidance }}
      </p>
    </div>

    <form
      v-else
      id="ecrf-form-new"
      class="ecrf-form-grid"
      @submit.prevent="submitOpenNew"
    >
      <template v-if="!enrollmentContext">
        <label for="ecrf-site-select">Study site</label>
        <select
          id="ecrf-site-select"
          v-model="selectedStandaloneSiteRef"
          @focus="ensureStandaloneSitesLoaded"
          @change="onStandaloneSiteChange"
        >
          <option value="">
            {{
              standaloneSitesLoading
                ? "Loading study sites…"
                : "Select study site…"
            }}
          </option>
          <option
            v-for="site in standaloneSiteOptions"
            :key="site.ref"
            :value="site.ref"
          >
            {{ site.label }}
          </option>
        </select>

        <label for="ecrf-enrollment-select">Participant</label>
        <select
          id="ecrf-enrollment-select"
          v-model="selectedStandaloneEnrollmentId"
          :disabled="standaloneEnrollmentsLoading"
          @change="onStandaloneEnrollmentChange"
        >
          <option value="">
            {{
              standaloneEnrollmentsLoading
                ? "Loading participants…"
                : "Select participant…"
            }}
          </option>
          <option
            v-for="enr in standaloneEnrollmentOptions"
            :key="enr.id"
            :value="enr.id"
          >
            {{ enr.label }}
          </option>
        </select>

        <details class="ecrf-direct-id-disclosure ecrf-grid-span">
          <summary class="ecrf-direct-id-summary">
            Enter enrollment ID directly
          </summary>
          <div class="ecrf-form-row">
            <label for="ecrf-enrollment-id">Participant enrollment ID</label>
            <input
              id="ecrf-enrollment-id"
              v-model.trim="localEnrollmentId"
              type="text"
              autocomplete="off"
              placeholder="Paste enrollment reference ID"
            />
          </div>
        </details>
      </template>
      <label for="ecrf-collection-spec">Collection spec</label>
      <select
        v-if="structuredSpecs.length > 0"
        id="ecrf-collection-spec"
        v-model="localCollectionSpecId"
      >
        <option value="">Select form specification…</option>
        <option
          v-if="
            localCollectionSpecId &&
            !structuredSpecs.some((spec) => spec.id === localCollectionSpecId)
          "
          :value="localCollectionSpecId"
        >
          {{ localCollectionSpecId }}
        </option>
        <option v-for="spec in structuredSpecs" :key="spec.id" :value="spec.id">
          {{ spec.name ? `${spec.name} (${spec.id})` : spec.id
          }}{{ spec.repeating ? " · Repeating" : "" }}
        </option>
      </select>
      <input
        v-else
        id="ecrf-collection-spec"
        v-model.trim="localCollectionSpecId"
        type="text"
        autocomplete="off"
      />
      <label for="ecrf-planned-activity">Visit (planned activity)</label>
      <select
        v-if="hasProtocolSchedule"
        id="ecrf-planned-activity"
        v-model="localPlannedActivityId"
      >
        <option value="">Unscheduled</option>
        <option
          v-for="activity in structuredActivities"
          :key="activity.id"
          :value="activity.id"
        >
          {{ activityLabel(activity) }}
        </option>
      </select>
      <input
        v-else
        id="ecrf-planned-activity"
        v-model.trim="localPlannedActivityId"
        type="text"
        autocomplete="off"
        placeholder="None for an unscheduled form"
      />
      <div
        v-if="
          selectedActivity &&
          (selectedActivity.targetDate || selectedActivity.windowStatus)
        "
        id="ecrf-selected-visit-window"
        data-testid="ecrf-selected-visit-window"
        class="ecrf-visit-window-hint ecrf-grid-span"
      >
        <span
          v-if="selectedActivity.targetDate"
          class="ecrf-visit-window-target"
        >
          Target {{ selectedActivity.targetDate }}
        </span>
        <span
          v-if="selectedActivity.windowStart && selectedActivity.windowEnd"
          class="ecrf-visit-window-range"
        >
          Window {{ selectedActivity.windowStart }} to
          {{ selectedActivity.windowEnd }}
        </span>
        <span
          v-if="selectedActivity.windowStatus"
          class="clinical-badge"
          :class="visitWindowBadgeClass(selectedActivity.windowStatus)"
          :data-testid="`ecrf-visit-window-status-${selectedActivity.windowStatus}`"
        >
          {{ selectedActivity.windowStatus }}
        </span>
      </div>
      <label for="ecrf-collected-at">Collected at</label>
      <input
        id="ecrf-collected-at"
        v-model="collectedAt"
        type="datetime-local"
      />
      <div
        v-if="duplicateSingletonForm"
        id="ecrf-singleton-duplicate-notice"
        data-testid="ecrf-singleton-duplicate-notice"
        class="ecrf-singleton-notice ecrf-grid-span"
        role="status"
      >
        <span>
          This non-repeating form is already opened for this scheduled visit.
        </span>
        <button
          id="ecrf-open-existing-singleton"
          class="btn btn-secondary"
          type="button"
          @click="emit('load-form', duplicateSingletonForm.form_id)"
        >
          Open existing form
        </button>
      </div>
      <button
        id="ecrf-form-open"
        class="btn btn-primary"
        type="submit"
        :disabled="opening || !canOpen"
      >
        {{ opening ? "Opening…" : "Open form" }}
      </button>
    </form>

    <p v-if="loading" role="status">Loading form…</p>
    <p v-if="loadError" class="ecrf-form-error" role="alert">
      The form could not be loaded: {{ loadError }}
      <button
        id="ecrf-form-retry"
        class="btn btn-secondary"
        type="button"
        :disabled="loading"
        @click="emit('retry-load')"
      >
        Try again
      </button>
    </p>
    <p v-if="openError" class="ecrf-form-error" role="alert">
      The form could not be opened: {{ openError }}
    </p>
  </div>
</template>

<script lang="ts">
import type {
  ExpectedVisitWindowStatus,
  StudyCollectionSpecOption,
  StudyPlannedActivityOption,
} from "../../canvas/kernelStudy";
import type { EcrfFormSummary } from "../../api/ecrfFormsApi";

export interface CanvasFormScheduleOptions {
  governanceStatus?: "Effective" | "NoEffectiveVersion";
  guidance?: string | null;
  collectionSpecs?: StudyCollectionSpecOption[];
  plannedActivities?: StudyPlannedActivityOption[];
}

export interface CanvasFormEnrollmentContext extends CanvasFormScheduleOptions {
  enrollmentId: string;
  subjectCode?: string;
  scheduleLoading?: boolean;
  scheduleError?: string | null;
  existingForms?: EcrfFormSummary[];
}
</script>

<script setup lang="ts">
import { computed, getCurrentInstance, ref, watch } from "vue";
import { getActivePinia } from "pinia";
import { ecrfFormsApi } from "../../api/ecrfFormsApi";
import { kernelApi, type KernelChild } from "../../api/kernelApi";
import { parseNodeRef, tryNodeRef } from "../../canvas/nodeRef";
import { getNodeDisplay, seedNodeSummary } from "../../canvas/nodeResolver";
import SupportDetails from "../canvas/SupportDetails.vue";
import SkeletonLoader from "../common/SkeletonLoader.vue";

const props = defineProps<{
  formId?: string | null;
  studyCode?: string | null;
  siteCode?: string | null;
  enrollmentId?: string | null;
  collectionSpecId?: string | null;
  plannedActivityId?: string | null;
  enrollmentContext?: CanvasFormEnrollmentContext | null;
  scheduleOptions?: CanvasFormScheduleOptions | null;
  scheduleLoading?: boolean;
  scheduleError?: string | null;
  loading: boolean;
  loadError: string | null;
  opening: boolean;
  openError: string | null;
}>();

const emit = defineEmits<{
  (e: "load-form", formId: string): void;
  (
    e: "open-form",
    payload: {
      enrollmentId: string;
      collectionSpecId: string;
      plannedActivityId: string | null;
      collectedAt: string;
    }
  ): void;
  (e: "retry-load"): void;
  (e: "retry-schedule"): void;
  (
    e: "enrollment-change",
    payload: { enrollmentId: string; siteCode: string | null }
  ): void;
}>();

const reuseId = ref(props.formId ?? "");
const localEnrollmentId = ref(
  props.enrollmentContext?.enrollmentId ?? props.enrollmentId ?? ""
);
const localCollectionSpecId = ref(props.collectionSpecId ?? "");
const localPlannedActivityId = ref(props.plannedActivityId ?? "");
const collectedAt = ref("");

const currentInstance = getCurrentInstance();

function resolveActivePiniaStores(): Map<
  string,
  Record<string, unknown>
> | null {
  try {
    if (
      currentInstance &&
      Object.getOwnPropertySymbols(currentInstance.appContext.provides)
        .length === 0
    ) {
      return null;
    }
    return (
      (
        getActivePinia() as unknown as {
          _s?: Map<string, Record<string, unknown>>;
        } | null
      )?._s ?? null
    );
  } catch {
    return null;
  }
}

function getActiveWorkspaceContext(): {
  studyCode: string | null;
  subjectCode: string | null;
} {
  const propStudyCode = (props.studyCode || "").trim();
  try {
    const stores = resolveActivePiniaStores();
    const canvas = stores?.get("studyCanvas");
    const clinicalScope = stores?.get("clinicalScope");
    const clinical = stores?.get("clinical");
    const studyCode =
      propStudyCode ||
      (typeof canvas?.studyCode === "string" && canvas.studyCode) ||
      (typeof clinicalScope?.activeStudyId === "string" &&
        clinicalScope.activeStudyId) ||
      (typeof clinical?.activeStudyId === "string" && clinical.activeStudyId) ||
      null;
    const subjectCode =
      (typeof canvas?.subjectCode === "string" && canvas.subjectCode) ||
      (typeof clinicalScope?.activeSubjectId === "string" &&
        clinicalScope.activeSubjectId) ||
      (typeof clinical?.activeSubjectId === "string" &&
        clinical.activeSubjectId) ||
      null;
    return { studyCode, subjectCode };
  } catch {
    return { studyCode: propStudyCode || null, subjectCode: null };
  }
}

const selectedExistingFormId = ref("");
const availableEnrollmentForms = ref<EcrfFormSummary[]>([]);
const existingFormsLoading = ref(false);

const standaloneSitesLoaded = ref(false);
const standaloneSitesLoading = ref(false);
const standaloneSites = ref<
  Array<{ ref: string; code: string; label: string }>
>([]);
const selectedStandaloneSiteRef = ref("");
const standaloneEnrollmentsLoading = ref(false);
const standaloneSiteEnrollments = ref<KernelChild[]>([]);
const selectedStandaloneEnrollmentId = ref(localEnrollmentId.value);
let syncingEnrollmentFromProps = false;
let standaloneSitesPromise: Promise<void> | null = null;

const UUID_ONLY_RE =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const standaloneSiteOptions = computed(() => standaloneSites.value);

const standaloneEnrollmentOptions = computed(() => {
  const opts = standaloneSiteEnrollments.value
    .filter(
      (child) =>
        Boolean(child.node.ref) &&
        !child.node.mask &&
        child.node.ref!.startsWith("enrollment:")
    )
    .map((child) => {
      const parsed = parseNodeRef(child.node.ref!);
      const id = parsed?.id ?? child.node.ref!;
      return {
        id,
        label:
          child.node.code ||
          child.node.title ||
          getNodeDisplay(child.node.ref!).label,
      };
    });

  const currentId = localEnrollmentId.value.trim();
  if (currentId && !opts.some((o) => o.id === currentId)) {
    const subjectLabel =
      getActiveWorkspaceContext().subjectCode ||
      getNodeDisplay(`enrollment:${currentId}`).label;
    opts.unshift({
      id: currentId,
      label:
        subjectLabel && !subjectLabel.startsWith("Participant #")
          ? `Participant ${subjectLabel}`
          : subjectLabel || "Selected participant",
    });
  }
  return opts;
});

function formatExistingFormLabel(summary: EcrfFormSummary): string {
  const base = summary.collection_title || summary.collection_spec_id;
  return summary.planned_activity_id
    ? `${base} · ${summary.planned_activity_id}`
    : base;
}

function onSelectExistingForm() {
  if (selectedExistingFormId.value) {
    reuseId.value = selectedExistingFormId.value;
  }
}

async function refreshAvailableFormsForEnrollment(targetEnrollmentId: string) {
  availableEnrollmentForms.value = [];
  selectedExistingFormId.value = "";
  if (
    props.enrollmentContext ||
    !UUID_ONLY_RE.test(targetEnrollmentId) ||
    typeof ecrfFormsApi.listForEnrollment !== "function"
  ) {
    return;
  }
  existingFormsLoading.value = true;
  try {
    const summaries = await ecrfFormsApi.listForEnrollment(targetEnrollmentId);
    availableEnrollmentForms.value = Array.isArray(summaries) ? summaries : [];
    for (const summary of availableEnrollmentForms.value) {
      seedNodeSummary(`collection_instance:${summary.form_id}`, {
        kind: "collection_instance",
        title: formatExistingFormLabel(summary),
      });
    }
  } catch {
    availableEnrollmentForms.value = [];
  } finally {
    existingFormsLoading.value = false;
  }
}

function resolveSelectedSiteCode(): string | null {
  if (selectedStandaloneSiteRef.value) {
    const matched = standaloneSites.value.find(
      (s) => s.ref === selectedStandaloneSiteRef.value
    );
    return matched?.code || null;
  }
  const fallbackSite = (props.siteCode || "").trim();
  return fallbackSite || null;
}

function normalizeEnrollmentUuid(raw: string): string {
  const trimmed = raw.trim().toLowerCase();
  if (!trimmed) return "";
  const parsed = parseNodeRef(trimmed) ?? tryNodeRef("enrollment", trimmed);
  return parsed?.kind === "enrollment" ? parsed.id : "";
}

async function ensureStandaloneSitesLoaded(): Promise<void> {
  if (standaloneSitesLoaded.value) return;
  if (standaloneSitesPromise) return standaloneSitesPromise;
  if (
    typeof kernelApi.listStudies !== "function" ||
    typeof kernelApi.getChildren !== "function"
  ) {
    return;
  }
  standaloneSitesLoading.value = true;
  standaloneSitesPromise = (async () => {
    try {
      const studies = await kernelApi.listStudies();
      const activeCode = getActiveWorkspaceContext().studyCode;
      const matchedStudy =
        studies.find((s) => Boolean(activeCode) && s.code === activeCode) ??
        studies[0];
      if (!matchedStudy?.ref) return;
      const children = await kernelApi.getChildren(matchedStudy.ref);
      standaloneSites.value = (children ?? [])
        .filter(
          (c) =>
            Boolean(c.node.ref) &&
            !c.node.mask &&
            c.node.ref!.startsWith("study_site:")
        )
        .map((c) => {
          seedNodeSummary(c.node.ref!, {
            kind: c.node.kind,
            code: c.node.code,
            title: c.node.title,
            status: c.node.status,
          });
          return {
            ref: c.node.ref as string,
            code: (c.node.code || "").trim(),
            label:
              c.node.code || c.node.title || getNodeDisplay(c.node.ref!).label,
          };
        });
      standaloneSitesLoaded.value = true;
    } catch {
      standaloneSites.value = [];
    } finally {
      standaloneSitesLoading.value = false;
      standaloneSitesPromise = null;
    }
  })();
  return standaloneSitesPromise;
}

async function loadStandaloneSiteEnrollments(siteRef: string) {
  standaloneSiteEnrollments.value = [];
  if (!siteRef || typeof kernelApi.getChildren !== "function") {
    return;
  }
  standaloneEnrollmentsLoading.value = true;
  try {
    const children = await kernelApi.getChildren(siteRef);
    standaloneSiteEnrollments.value = children ?? [];
    for (const child of standaloneSiteEnrollments.value) {
      if (child.node.ref && !child.node.mask) {
        seedNodeSummary(child.node.ref, {
          kind: child.node.kind,
          code: child.node.code,
          title: child.node.title,
          status: child.node.status,
        });
      }
    }
  } catch {
    standaloneSiteEnrollments.value = [];
  } finally {
    standaloneEnrollmentsLoading.value = false;
  }
}

async function onStandaloneSiteChange() {
  selectedStandaloneEnrollmentId.value = "";
  await loadStandaloneSiteEnrollments(selectedStandaloneSiteRef.value);
}

function onStandaloneEnrollmentChange() {
  localEnrollmentId.value = selectedStandaloneEnrollmentId.value;
}

watch(
  () => (props.studyCode || "").trim(),
  (next, prev) => {
    if (prev !== undefined && next !== prev) {
      standaloneSitesLoaded.value = false;
      standaloneSites.value = [];
      selectedStandaloneSiteRef.value = "";
      standaloneSiteEnrollments.value = [];
      selectedStandaloneEnrollmentId.value = "";
    }
  }
);

watch(
  [
    () => (props.studyCode || "").trim(),
    () => (props.siteCode || "").trim(),
    () => Boolean(props.enrollmentContext),
    () => props.formId ?? "",
  ],
  async ([, rawSiteCode, hasEnrollmentCtx, formId]) => {
    if (hasEnrollmentCtx || formId || !rawSiteCode) {
      return;
    }
    await ensureStandaloneSitesLoaded();
    const targetUpper = rawSiteCode.toUpperCase();
    const matchedSite = standaloneSites.value.find(
      (s) =>
        s.code.toUpperCase() === targetUpper ||
        s.label.toUpperCase() === targetUpper
    );
    if (matchedSite && selectedStandaloneSiteRef.value !== matchedSite.ref) {
      selectedStandaloneSiteRef.value = matchedSite.ref;
      await loadStandaloneSiteEnrollments(matchedSite.ref);
    }
  },
  { immediate: true }
);

watch(
  localEnrollmentId,
  (next, prev) => {
    const canonicalUuid = normalizeEnrollmentUuid(next);
    selectedStandaloneEnrollmentId.value = canonicalUuid || next;
    if (prev !== undefined && next !== prev && !syncingEnrollmentFromProps) {
      emit("enrollment-change", {
        enrollmentId: canonicalUuid,
        siteCode: resolveSelectedSiteCode(),
      });
    }
    void refreshAvailableFormsForEnrollment(canonicalUuid || next.trim());
  },
  { immediate: true }
);

const isScheduleLoading = computed(
  () =>
    !props.formId &&
    Boolean(props.scheduleLoading || props.enrollmentContext?.scheduleLoading)
);
const effectiveScheduleError = computed(() =>
  !props.formId
    ? (props.scheduleError ?? props.enrollmentContext?.scheduleError ?? null)
    : null
);

function getStoreScheduleOptions(): CanvasFormScheduleOptions | null {
  try {
    const stores = resolveActivePiniaStores();
    const canvas = stores?.get("studyCanvas") as
      | {
          studyCode?: string;
          scheduleOptions?: CanvasFormScheduleOptions | null;
          scheduleOptionsByStudy?: Record<
            string,
            CanvasFormScheduleOptions | undefined
          >;
        }
      | undefined;
    if (!canvas) return null;
    const activeCode = getActiveWorkspaceContext().studyCode;
    if (
      activeCode &&
      canvas.scheduleOptionsByStudy &&
      Object.prototype.hasOwnProperty.call(
        canvas.scheduleOptionsByStudy,
        activeCode
      )
    ) {
      return canvas.scheduleOptionsByStudy[activeCode] ?? null;
    }
    if (!activeCode || !canvas.studyCode || canvas.studyCode === activeCode) {
      return canvas.scheduleOptions ?? null;
    }
    return null;
  } catch {
    return null;
  }
}

const structuredSpecs = computed<StudyCollectionSpecOption[]>(() => {
  if (props.enrollmentContext?.collectionSpecs?.length) {
    return props.enrollmentContext.collectionSpecs;
  }
  if (props.scheduleOptions?.collectionSpecs?.length) {
    return props.scheduleOptions.collectionSpecs;
  }
  return getStoreScheduleOptions()?.collectionSpecs ?? [];
});
const resolvedPlannedActivities = computed<StudyPlannedActivityOption[]>(() => {
  if (props.enrollmentContext?.plannedActivities?.length) {
    return props.enrollmentContext.plannedActivities;
  }
  if (props.scheduleOptions?.plannedActivities?.length) {
    return props.scheduleOptions.plannedActivities;
  }
  return getStoreScheduleOptions()?.plannedActivities ?? [];
});
const hasProtocolSchedule = computed(
  () => resolvedPlannedActivities.value.length > 0
);
const effectiveGovernanceStatus = computed(() => {
  if (props.formId) return null;
  return (
    props.enrollmentContext?.governanceStatus ??
    props.scheduleOptions?.governanceStatus ??
    getStoreScheduleOptions()?.governanceStatus ??
    null
  );
});

const effectiveGovernanceGuidance = computed(() => {
  if (props.formId) return null;
  return (
    props.enrollmentContext?.guidance ??
    props.scheduleOptions?.guidance ??
    getStoreScheduleOptions()?.guidance ??
    "No effective protocol version is assigned to this site yet. Approve a protocol version and activate it on the site before opening participant forms."
  );
});

const selectedSpec = computed(
  () =>
    structuredSpecs.value.find((s) => s.id === localCollectionSpecId.value) ??
    null
);

const structuredActivities = computed(() => {
  const all = resolvedPlannedActivities.value;
  if (!all.length) return [];
  const spec = selectedSpec.value;
  if (!spec || !Array.isArray(spec.plannedActivityIds)) {
    return all;
  }
  if (spec.plannedActivityIds.length === 0) return [];
  const scheduled = new Set(spec.plannedActivityIds);
  return all.filter((a) => scheduled.has(a.id));
});

const selectedActivity = computed(
  () =>
    structuredActivities.value.find(
      (a) => a.id === localPlannedActivityId.value
    ) ?? null
);

const knownEnrollmentForms = computed<EcrfFormSummary[]>(() => {
  const merged = new Map<string, EcrfFormSummary>();
  for (const existing of props.enrollmentContext?.existingForms ?? []) {
    if (existing?.form_id) merged.set(existing.form_id, existing);
  }
  for (const existing of availableEnrollmentForms.value) {
    if (existing?.form_id) merged.set(existing.form_id, existing);
  }
  return Array.from(merged.values());
});

const duplicateSingletonForm = computed<EcrfFormSummary | null>(() => {
  const specId = localCollectionSpecId.value.trim();
  const visitId = localPlannedActivityId.value.trim();
  if (!specId || !visitId) return null;
  if (selectedSpec.value?.repeating || selectedActivity.value?.repeating) {
    return null;
  }
  return (
    knownEnrollmentForms.value.find(
      (f) =>
        f.collection_spec_id === specId && f.planned_activity_id === visitId
    ) ?? null
  );
});

function visitWindowBadgeClass(status: ExpectedVisitWindowStatus): string {
  switch (status) {
    case "Open":
      return "clinical-badge--verified";
    case "Closed":
      return "clinical-badge--warning";
    case "NotYetOpen":
    default:
      return "clinical-badge--draft";
  }
}

function activityLabel(activity: StudyPlannedActivityOption): string {
  const base = activity.name
    ? `${activity.name} (${activity.id})`
    : activity.id;
  const withDay =
    activity.studyDay !== null ? `${base} · Day ${activity.studyDay}` : base;
  return activity.targetDate ? `${withDay} (${activity.targetDate})` : withDay;
}

watch(
  () => props.formId,
  (next) => {
    reuseId.value = next ?? "";
  }
);

watch(
  () => props.enrollmentContext?.enrollmentId ?? props.enrollmentId ?? "",
  (next) => {
    syncingEnrollmentFromProps = true;
    localEnrollmentId.value = next;
    syncingEnrollmentFromProps = false;
  }
);

watch(
  () => props.collectionSpecId,
  (next) => {
    localCollectionSpecId.value = next ?? "";
  }
);

watch(
  () => props.plannedActivityId,
  (next) => {
    localPlannedActivityId.value = next ?? "";
  }
);

watch(structuredActivities, (allowed) => {
  if (
    localPlannedActivityId.value &&
    hasProtocolSchedule.value &&
    !allowed.some((a) => a.id === localPlannedActivityId.value)
  ) {
    localPlannedActivityId.value = "";
  }
});

const canOpen = computed(
  () =>
    localEnrollmentId.value.length > 0 &&
    localCollectionSpecId.value.length > 0 &&
    collectedAt.value.length > 0 &&
    !duplicateSingletonForm.value
);

function submitReuse() {
  if (reuseId.value) emit("load-form", reuseId.value);
}

function submitOpenNew() {
  if (!canOpen.value) return;
  emit("open-form", {
    enrollmentId: localEnrollmentId.value,
    collectionSpecId: localCollectionSpecId.value,
    plannedActivityId: localPlannedActivityId.value || null,
    collectedAt: new Date(collectedAt.value).toISOString(),
  });
}
</script>

<style scoped>
.ecrf-form-open {
  min-width: 0;
  max-width: 100%;
  overflow-wrap: anywhere;
}
.ecrf-form-hint {
  font-size: 0.85rem;
  color: var(--semantic-color-text-secondary);
}
.ecrf-form-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  margin: 8px 0;
  min-width: 0;
  max-width: 100%;
}
.ecrf-form-row > *,
.ecrf-form-grid > * {
  min-width: 0;
  max-width: 100%;
  box-sizing: border-box;
}
.ecrf-form-grid {
  display: grid;
  grid-template-columns: minmax(0, max-content) minmax(0, 1fr);
  gap: 6px 12px;
  align-items: center;
  min-width: 0;
  max-width: 100%;
}
.ecrf-form-grid button {
  grid-column: 2;
  justify-self: start;
  max-width: 100%;
  white-space: normal;
}
@media (max-width: 640px) {
  .ecrf-form-grid {
    grid-template-columns: minmax(0, 1fr);
  }
  .ecrf-form-grid button {
    grid-column: 1;
  }
}
.ecrf-form-reuse-block {
  display: flex;
  flex-direction: column;
  gap: 4px;
  margin: 8px 0;
}
.ecrf-grid-span {
  grid-column: 1 / -1;
}
.ecrf-governance-banner {
  border: 1px solid var(--semantic-color-border-control);
  border-radius: 6px;
  padding: 10px 12px;
  background-color: var(--semantic-color-surface-muted);
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.ecrf-governance-title {
  font-size: 0.86rem;
  color: var(--semantic-color-text);
}
.ecrf-governance-detail {
  margin: 0;
  font-size: 0.82rem;
  color: var(--semantic-color-text-secondary);
}
.ecrf-visit-window-hint {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  font-size: 0.8rem;
  color: var(--semantic-color-text-secondary);
  font-variant-numeric: tabular-nums;
}
.ecrf-visit-window-target,
.ecrf-visit-window-range {
  font-variant-numeric: tabular-nums;
}
.ecrf-singleton-notice {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  border: 1px solid var(--semantic-color-border-control);
  border-radius: 6px;
  padding: 8px 10px;
  font-size: 0.82rem;
  background-color: var(--semantic-color-surface-muted);
}
.ecrf-singleton-notice button {
  grid-column: auto;
}
.ecrf-direct-id-disclosure {
  font-size: 0.82rem;
  color: var(--semantic-color-text-secondary);
}
.ecrf-direct-id-summary {
  display: inline-flex;
  align-items: center;
  min-height: var(--semantic-control-target-min, 24px);
  padding: 3px 2px;
  cursor: pointer;
  font-weight: 500;
  color: var(--semantic-color-text-secondary);
  box-sizing: border-box;
}
#ecrf-form-id,
#ecrf-enrollment-id,
#ecrf-collection-spec,
#ecrf-planned-activity,
#ecrf-collected-at {
  font-family: var(--semantic-font-mono);
  font-variant-numeric: tabular-nums;
}
</style>

<style scoped src="./ecrfFormBanners.css"></style>
