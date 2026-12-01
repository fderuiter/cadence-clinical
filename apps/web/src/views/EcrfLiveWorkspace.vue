<template>
  <div>
    <!-- Active User Role Badge -->
    <div class="ecrf-role-banner">
      <div class="ecrf-role-banner__label">
        {{ $t("ecrf.activeRole") }}
        <span class="clinical-badge clinical-badge--signed badge">{{
          activeUserRole.toUpperCase()
        }}</span>
      </div>
    </div>

    <div
      class="ecrf-workspace-layout"
      style="display: flex; gap: 24px; align-items: flex-start; flex-wrap: wrap"
    >
      <div class="ecrf-form-column" style="flex: 1 1 580px; min-width: 0">
        <!-- Outside demo builds the subject list comes from Execution for the chosen study (#4828). -->
        <StudySubjectsBar @loaded="selectListedSubject" />

        <!-- Participant selector & Clinical Canvas handoff outside demo builds -->
        <section
          id="ecrf-participant-bar"
          aria-label="Participant selection"
          style="
            display: flex;
            flex-direction: column;
            gap: 8px;
            padding: 12px 16px;
            margin-bottom: 16px;
            border: 1px solid var(--border);
            border-radius: 8px;
            background: var(--semantic-color-surface);
          "
        >
          <div
            style="
              display: flex;
              flex-wrap: wrap;
              align-items: center;
              gap: 10px;
            "
          >
            <label
              for="ecrf-subject-selector"
              style="font-size: 0.85rem; font-weight: 600"
            >
              Participant
            </label>
            <select
              id="ecrf-subject-selector"
              v-model="selectedSubjectId"
              :disabled="
                scopeStore.subjectsLoading || scopeStore.subjects.length === 0
              "
              style="
                flex: 1 1 14rem;
                min-width: 0;
                padding: 6px 8px;
                border: 1px solid var(--semantic-color-border-control);
                border-radius: 4px;
              "
            >
              <option v-if="scopeStore.subjects.length === 0" value="">
                No subjects listed
              </option>
              <option
                v-for="sub in scopeStore.subjects"
                :key="sub.id"
                :value="sub.id"
              >
                {{ sub.id }}{{ sub.siteId ? ` · Site ${sub.siteId}` : ""
                }}{{ sub.status ? ` (${sub.status})` : "" }}
              </option>
            </select>

            <component
              :is="routerLinkComponent"
              v-if="showManageParticipantsLink && routerLinkComponent"
              id="ecrf-manage-participants-link"
              :to="manageParticipantsLocation"
              style="
                font-size: 0.85rem;
                font-weight: 600;
                color: var(--semantic-color-interactive-primary);
                text-decoration: underline;
              "
            >
              Manage participants in Clinical Canvas
            </component>
            <a
              v-else-if="showManageParticipantsLink"
              id="ecrf-manage-participants-link"
              :href="manageParticipantsHref"
              style="
                font-size: 0.85rem;
                font-weight: 600;
                color: var(--semantic-color-interactive-primary);
                text-decoration: underline;
              "
            >
              Manage participants in Clinical Canvas
            </a>
          </div>

          <p
            v-if="enrollmentStatusMessage"
            id="ecrf-enrollment-status"
            role="status"
            aria-live="polite"
            style="margin: 0; font-size: 0.85rem; color: var(--neutral-dark)"
          >
            {{ enrollmentStatusMessage }}
          </p>
        </section>

        <!-- Participant's casebook organized by protocol visits outside demo mode when no single form is open -->
        <ParticipantFormsPanel
          v-if="!hasOpenForm && resolvedEnrollmentId"
          style="margin-bottom: 16px"
          :study-code="scopeStore.activeStudyId.trim() || undefined"
          :site-code="activeSiteCode"
          :subject-code="selectedSubjectId || 'participant'"
          :enrollment-id="resolvedEnrollmentId"
          :schedule="effectiveScheduleForActiveParticipant"
          :form-location="ecrfFormLocation"
          :new-form-location="null"
          :new-form-cell-location="ecrfNewFormCellLocation"
          @forms-loaded="onCasebookFormsLoaded"
          @select-form="onCasebookSelectForm"
          @select-new-cell="onCasebookSelectNewCell"
        />

        <!-- The participant's case report form, a kernel form instance saved a page at a time (ADR-2622). -->
        <EcrfFormPanel
          :form-id="effectiveFormId"
          :enrollment-id="resolvedEnrollmentId || null"
          :enrollment-context="ecrfEnrollmentContext"
          :schedule-options="effectiveScheduleForActiveParticipant"
          :schedule-loading="
            !effectiveFormId &&
            (enrollmentScheduleLoading || canvasStore.scheduleLoading)
          "
          :schedule-error="
            !effectiveFormId
              ? (enrollmentScheduleError ?? canvasStore.scheduleError)
              : null
          "
          :collection-spec-id="effectiveCollectionSpecId"
          :planned-activity-id="effectivePlannedActivityId"
          :highlight-item-id="routeQuery('itemId')"
          :form-location="ecrfFormLocation"
          :observation-location="ecrfObservationLocation"
          :can-manage-queries="
            authStore.isAuthenticated
              ? canManageQueries(authStore)
              : activeUserRole === 'cra'
          "
          :can-verify-source="
            authStore.isAuthenticated
              ? canVerifySource(authStore)
              : activeUserRole === 'cra'
          "
          @retry-schedule="onRetryScheduleOptions"
          @dirty-change="emit('dirty-change', $event)"
          @form-loaded="emit('form-loaded', $event)"
          @closed="onFormPanelClosedInternal"
        />
      </div>
    </div>
  </div>
</template>

<script setup>
import {
  computed,
  getCurrentInstance,
  nextTick,
  onMounted,
  ref,
  watch,
} from "vue";
import * as VueRouter from "vue-router";
import EcrfFormPanel from "../components/ecrf/EcrfFormPanel.vue";
import ParticipantFormsPanel from "../components/canvas/ParticipantFormsPanel.vue";
import StudySubjectsBar from "../components/clinical/StudySubjectsBar.vue";
import { useClinicalScopeStore } from "../stores/clinicalScope";
import { useAuthStore } from "../stores/auth";
import { useStudyCanvasStore } from "../stores/studyCanvas";
import { useActiveStudyScope } from "../composables/useActiveStudyScope";
import {
  resolveHydratedWorkspaceScope,
  syncWorkspaceScope,
} from "../stores/workspaceScope";
import {
  canManageParticipants,
  canManageQueries,
  canVerifySource,
} from "../canvas/authority";
import { buildCanvasLocationFromEcrfQuery } from "../canvas/ecrfRedirect";
import {
  canLoadEnrollmentSchedule,
  findKernelEnrollmentRef,
} from "../canvas/kernelStudy";
import { collectionInstanceRef, observationNodeRef } from "../canvas/nodeRef";

const { useRoute } = VueRouter;
const useRouter = "useRouter" in VueRouter ? VueRouter.useRouter : undefined;

const props = defineProps({
  loadedFormId: { type: String, default: null },
  loadedFormTitle: { type: String, default: "" },
});

const emit = defineEmits(["dirty-change", "form-loaded", "closed"]);

const scopeStore = useClinicalScopeStore();
const authStore = useAuthStore();
const canvasStore = useStudyCanvasStore();
const route = typeof useRoute === "function" ? useRoute() : null;
const router = typeof useRouter === "function" ? useRouter() : null;
const { activeStudyCode, setActiveStudyCode } = useActiveStudyScope();
const instance = getCurrentInstance();
const routerLinkComponent =
  instance?.appContext.components.RouterLink ||
  instance?.appContext.components["router-link"] ||
  null;

function routeQuery(name) {
  const value = route?.query?.[name];
  return typeof value === "string" && value.length > 0 ? value : null;
}

const routeStudyId = ref(routeQuery("studyId") ?? "");
const routeSubjectId = ref(
  routeQuery("subjectId") ?? routeQuery("participant") ?? ""
);
const routeEnrollmentId = ref(routeQuery("enrollmentId") ?? "");

const selectedSubjectId = ref(
  routeSubjectId.value || scopeStore.activeSubjectId || ""
);
const resolvedEnrollmentId = ref(routeEnrollmentId.value);
const enrollmentResolving = ref(false);
const enrollmentLookupSettled = ref(
  Boolean(routeEnrollmentId.value) ||
    !(routeSubjectId.value || scopeStore.activeSubjectId)
);
const enrollmentScheduleLoading = ref(false);
const enrollmentScheduleError = ref(null);
const enrollmentStatusMessage = ref("");
const selectionChangedFromInitial = ref(false);
const selectedCasebookFormId = ref(null);
const hasCellSelectionOverride = ref(false);
const selectedCellSpecId = ref(null);
const selectedCellActivityId = ref(null);
let enrollmentLookupSeq = 0;
let enrollmentScheduleSeq = 0;

const effectiveFormId = computed(
  () => routeQuery("formId") ?? selectedCasebookFormId.value
);
const hasOpenForm = computed(() =>
  Boolean(effectiveFormId.value || props.loadedFormId)
);
const effectiveCollectionSpecId = computed(() =>
  hasCellSelectionOverride.value
    ? selectedCellSpecId.value
    : routeQuery("collectionSpecId")
);
const effectivePlannedActivityId = computed(() =>
  hasCellSelectionOverride.value
    ? selectedCellActivityId.value
    : (routeQuery("plannedActivityId") ?? routeQuery("visitId"))
);

watch(
  [
    () => routeQuery("formId"),
    () => routeQuery("collectionSpecId"),
    () => routeQuery("plannedActivityId"),
    () => routeQuery("visitId"),
  ],
  () => {
    selectedCasebookFormId.value = null;
    hasCellSelectionOverride.value = false;
    selectedCellSpecId.value = null;
    selectedCellActivityId.value = null;
  }
);

const activeUserRole = computed(() => {
  if (authStore.isAuthenticated) {
    const roles = authStore.normalizedRoles || [];
    if (roles.includes("cra") || roles.includes("monitor")) return "cra";
    if (roles.includes("site_investigator") || roles.includes("crc"))
      return "site_investigator";
    return roles[0] || "site_investigator";
  }
  return "site_investigator";
});

const selectedSubject = computed(
  () =>
    scopeStore.subjects.find((s) => s.id === selectedSubjectId.value) ?? null
);

const activeSiteCode = computed(
  () =>
    selectedSubject.value?.siteId ||
    scopeStore.activeSiteId.trim() ||
    routeQuery("siteId") ||
    null
);

const loadedCasebookForms = ref([]);

function onCasebookFormsLoaded(forms) {
  loadedCasebookForms.value = Array.isArray(forms) ? forms : [];
}

const scheduleForActiveStudy = computed(() => {
  const code = scopeStore.activeStudyId.trim();
  if (!code) return null;
  if (typeof canvasStore.getScheduleFor === "function") {
    return canvasStore.getScheduleFor(code, activeSiteCode.value);
  }
  return Object.prototype.hasOwnProperty.call(
    canvasStore.scheduleOptionsByStudy,
    code
  )
    ? canvasStore.scheduleOptionsByStudy[code]
    : canvasStore.studyCode === code || !canvasStore.studyCode
      ? canvasStore.scheduleOptions
      : null;
});

const enrollmentScheduleForActiveParticipant = computed(() => {
  const id = resolvedEnrollmentId.value;
  if (!id || !canvasStore.enrollmentSchedulesById) return null;
  return canvasStore.enrollmentSchedulesById[id] ?? null;
});

const effectiveScheduleForActiveParticipant = computed(
  () =>
    enrollmentScheduleForActiveParticipant.value ?? scheduleForActiveStudy.value
);

const ecrfEnrollmentContext = computed(() => {
  if (!resolvedEnrollmentId.value) return null;
  const active = effectiveScheduleForActiveParticipant.value;
  return {
    enrollmentId: resolvedEnrollmentId.value,
    subjectCode: selectedSubjectId.value.trim() || undefined,
    governanceStatus: active?.governanceStatus,
    guidance: active?.guidance ?? null,
    collectionSpecs: active?.collectionSpecs ?? [],
    plannedActivities: active?.plannedActivities ?? [],
    scheduleLoading:
      !effectiveFormId.value &&
      (enrollmentScheduleLoading.value || canvasStore.scheduleLoading),
    scheduleError: !effectiveFormId.value
      ? (enrollmentScheduleError.value ?? canvasStore.scheduleError)
      : null,
    existingForms: loadedCasebookForms.value,
  };
});

async function loadActiveEnrollmentSchedule(enrollmentId, force = false) {
  if (typeof canvasStore.loadEnrollmentSchedule !== "function") return;
  const seq = ++enrollmentScheduleSeq;
  if (!force && canvasStore.enrollmentSchedulesById?.[enrollmentId]) {
    enrollmentScheduleLoading.value = false;
    enrollmentScheduleError.value = null;
    return;
  }
  enrollmentScheduleLoading.value = true;
  enrollmentScheduleError.value = null;
  try {
    await canvasStore.loadEnrollmentSchedule(enrollmentId, { force });
    if (seq === enrollmentScheduleSeq) {
      enrollmentScheduleError.value = null;
    }
  } catch (err) {
    if (seq === enrollmentScheduleSeq) {
      enrollmentScheduleError.value =
        err instanceof Error ? err.message : String(err);
    }
  } finally {
    if (seq === enrollmentScheduleSeq) {
      enrollmentScheduleLoading.value = false;
    }
  }
}

function onRetryScheduleOptions() {
  const enrollmentScheduleSupported =
    typeof canvasStore.loadEnrollmentSchedule === "function" &&
    canLoadEnrollmentSchedule();
  if (resolvedEnrollmentId.value && enrollmentScheduleSupported) {
    void loadActiveEnrollmentSchedule(resolvedEnrollmentId.value, true);
    return;
  }
  const code = scopeStore.activeStudyId.trim();
  if (code) {
    void canvasStore.retryScheduleOptions(
      code,
      activeSiteCode.value ? { siteCode: activeSiteCode.value } : undefined
    );
  }
  if (
    resolvedEnrollmentId.value &&
    typeof canvasStore.loadEnrollmentSchedule === "function"
  ) {
    void canvasStore.loadEnrollmentSchedule(resolvedEnrollmentId.value, {
      force: true,
    });
  }
}

const shouldUseStudyScheduleFallback = computed(() => {
  const code = scopeStore.activeStudyId.trim();
  if (!code || effectiveFormId.value) return false;
  const enrollmentScheduleSupported =
    typeof canvasStore.loadEnrollmentSchedule === "function" &&
    canLoadEnrollmentSchedule();
  if (!enrollmentScheduleSupported) return true;
  if (resolvedEnrollmentId.value) return false;
  if (
    enrollmentResolving.value ||
    (!enrollmentLookupSettled.value &&
      Boolean(selectedSubjectId.value.trim() || routeSubjectId.value))
  ) {
    return false;
  }
  return true;
});

watch(
  [
    () => scopeStore.activeStudyId.trim(),
    activeSiteCode,
    shouldUseStudyScheduleFallback,
  ],
  ([code, siteCode, useFallback]) => {
    if (useFallback && code) {
      void canvasStore.loadScheduleOptions(
        code,
        siteCode ? { siteCode } : undefined
      );
    }
  },
  { immediate: true }
);

watch(
  [resolvedEnrollmentId, effectiveFormId],
  ([enrollmentId, activeFormId]) => {
    if (activeFormId || !enrollmentId) {
      enrollmentScheduleSeq++;
      enrollmentScheduleLoading.value = false;
      enrollmentScheduleError.value = null;
      return;
    }
    if (typeof canvasStore.loadEnrollmentSchedule !== "function") {
      return;
    }
    if (canLoadEnrollmentSchedule()) {
      void loadActiveEnrollmentSchedule(enrollmentId);
    } else {
      void canvasStore.loadEnrollmentSchedule(enrollmentId);
    }
  },
  { immediate: true }
);

function buildEcrfScopeQuery(extra = {}) {
  const query = {};
  const studyCode =
    scopeStore.activeStudyId.trim() || routeQuery("studyId") || "";
  if (studyCode) query.studyId = studyCode;
  const siteCode =
    selectedSubject.value?.siteId ||
    scopeStore.activeSiteId.trim() ||
    routeQuery("siteId") ||
    "";
  if (siteCode) query.siteId = siteCode;
  const subjectCode =
    selectedSubjectId.value.trim() || routeQuery("subjectId") || "";
  if (subjectCode) query.subjectId = subjectCode;
  const enrollment =
    resolvedEnrollmentId.value || routeQuery("enrollmentId") || "";
  if (enrollment) query.enrollmentId = enrollment;
  for (const [key, val] of Object.entries(extra)) {
    if (val !== undefined && val !== null && val !== "") {
      query[key] = String(val);
    }
  }
  return query;
}

function buildEcrfReturnUrl(formId, itemId) {
  const query = buildEcrfScopeQuery({
    formId,
    itemId: itemId || undefined,
  });
  const params = new URLSearchParams();
  for (const [key, val] of Object.entries(query)) {
    if (val) params.set(key, String(val));
  }
  const qs = params.toString();
  return qs ? `/ecrf?${qs}` : "/ecrf";
}

function ecrfFormLocation(formId, itemId) {
  if (!formId) return null;
  return {
    path: "/ecrf",
    query: buildEcrfScopeQuery({
      formId,
      itemId: itemId || undefined,
    }),
  };
}

function ecrfNewFormCellLocation(collectionSpecId, plannedActivityId) {
  return {
    path: "/ecrf",
    query: buildEcrfScopeQuery({
      collectionSpecId,
      plannedActivityId: plannedActivityId || undefined,
      visitId: plannedActivityId || undefined,
    }),
  };
}

function onCasebookSelectForm(formId) {
  hasCellSelectionOverride.value = false;
  selectedCellSpecId.value = null;
  selectedCellActivityId.value = null;
  selectedCasebookFormId.value = formId || null;
}

function onCasebookSelectNewCell({ collectionSpecId, plannedActivityId }) {
  selectedCasebookFormId.value = null;
  hasCellSelectionOverride.value = true;
  selectedCellSpecId.value = collectionSpecId || null;
  selectedCellActivityId.value = plannedActivityId || "";
  void nextTick(() => {
    const collectedInput = document.getElementById("ecrf-collected-at");
    if (collectedInput && typeof collectedInput.focus === "function") {
      collectedInput.focus();
    }
  });
}

function onFormPanelClosedInternal() {
  selectedCasebookFormId.value = null;
  hasCellSelectionOverride.value = false;
  selectedCellSpecId.value = null;
  selectedCellActivityId.value = null;
  emit("closed");
}

function ecrfObservationLocation(observationId, formId, itemId) {
  const obsRef = observationNodeRef(observationId);
  if (!obsRef) return null;
  const effectiveForm =
    formId || props.loadedFormId || effectiveFormId.value || "";
  const effectiveItemId = itemId || routeQuery("itemId") || "";
  const formRef = effectiveForm ? collectionInstanceRef(effectiveForm) : null;
  const studyCode =
    scopeStore.activeStudyId.trim() || routeQuery("studyId") || "";
  const returnTo = buildEcrfReturnUrl(effectiveForm, effectiveItemId);
  const returnLabel = props.loadedFormTitle
    ? `Back to ${props.loadedFormTitle}`
    : "Back to form";
  return {
    name: "observation",
    params: { observationRef: obsRef },
    query: {
      ...(studyCode ? { studyId: studyCode } : {}),
      ...(formRef ? { form: formRef } : {}),
      ...(effectiveItemId ? { item: effectiveItemId } : {}),
      returnTo,
      returnLabel,
    },
  };
}

const showManageParticipantsLink = computed(
  () => Boolean(authStore.isAuthenticated) && canManageParticipants(authStore)
);

const manageParticipantsLocation = computed(() => {
  const code = scopeStore.activeStudyId.trim();
  if (code) {
    return {
      path: `/studies/${encodeURIComponent(code)}`,
      query: { stage: "conduct", section: "participants" },
    };
  }
  return { path: "/studies" };
});

const basePrefix = (import.meta.env.BASE_URL || "/").replace(/\/?$/, "/");
const manageParticipantsHref = computed(() => {
  const code = scopeStore.activeStudyId.trim();
  if (code) {
    return `${basePrefix}studies/${encodeURIComponent(code)}?stage=conduct&section=participants`;
  }
  return `${basePrefix}studies`;
});

function currentCanvasRedirectQuery() {
  return {
    ...(route?.query || {}),
    studyId: scopeStore.activeStudyId.trim() || routeQuery("studyId") || "",
    subjectId: selectedSubjectId.value.trim() || routeQuery("subjectId") || "",
    siteId: selectedSubject.value?.siteId || routeQuery("siteId") || "",
  };
}

function selectListedSubject() {
  if (!scopeStore.subjects.some((s) => s.id === selectedSubjectId.value)) {
    selectedSubjectId.value = scopeStore.subjects[0]?.id ?? "";
  }
}

async function resolveSelectedEnrollment() {
  if (
    typeof router?.hasRoute === "function" &&
    router.hasRoute("study") &&
    typeof router?.replace === "function"
  ) {
    void router.replace(
      buildCanvasLocationFromEcrfQuery(currentCanvasRedirectQuery())
    );
    return;
  }
  const studyCode = scopeStore.activeStudyId.trim();
  const subjectCode = selectedSubjectId.value.trim();

  if (
    routeEnrollmentId.value &&
    !selectionChangedFromInitial.value &&
    ((studyCode && studyCode !== routeStudyId.value) ||
      (subjectCode && subjectCode !== routeSubjectId.value))
  ) {
    selectionChangedFromInitial.value = true;
  }

  if (!studyCode || !subjectCode) {
    enrollmentLookupSeq++;
    enrollmentResolving.value = false;
    enrollmentLookupSettled.value = true;
    if (
      routeEnrollmentId.value &&
      !selectionChangedFromInitial.value &&
      !studyCode &&
      !subjectCode
    ) {
      resolvedEnrollmentId.value = routeEnrollmentId.value;
      enrollmentStatusMessage.value = "";
      return;
    }
    resolvedEnrollmentId.value = "";
    enrollmentStatusMessage.value = "";
    return;
  }

  if (
    routeEnrollmentId.value &&
    !selectionChangedFromInitial.value &&
    (!routeStudyId.value || studyCode === routeStudyId.value) &&
    (!routeSubjectId.value || subjectCode === routeSubjectId.value)
  ) {
    enrollmentLookupSeq++;
    enrollmentResolving.value = false;
    enrollmentLookupSettled.value = true;
    resolvedEnrollmentId.value = routeEnrollmentId.value;
    enrollmentStatusMessage.value = "";
    return;
  }

  const seq = ++enrollmentLookupSeq;
  enrollmentResolving.value = true;
  const siteCode =
    selectedSubject.value?.siteId ||
    (subjectCode === routeSubjectId.value ? routeQuery("siteId") : null) ||
    null;

  enrollmentStatusMessage.value = `Resolving kernel enrollment for ${subjectCode}…`;

  try {
    const refResult = await findKernelEnrollmentRef(
      studyCode,
      siteCode,
      subjectCode
    );
    if (seq !== enrollmentLookupSeq) return;
    if (refResult?.id) {
      resolvedEnrollmentId.value = refResult.id;
      enrollmentStatusMessage.value = "";
    } else {
      resolvedEnrollmentId.value = "";
      enrollmentStatusMessage.value = `No kernel enrollment found for ${subjectCode} in ${studyCode}.`;
    }
  } catch (err) {
    if (seq !== enrollmentLookupSeq) return;
    resolvedEnrollmentId.value = "";
    const detail = err instanceof Error ? err.message : String(err);
    enrollmentStatusMessage.value = `Could not resolve kernel enrollment for ${subjectCode}: ${detail}`;
  } finally {
    if (seq === enrollmentLookupSeq) {
      enrollmentResolving.value = false;
      enrollmentLookupSettled.value = true;
    }
  }
}

watch(
  [
    () => scopeStore.activeStudyId,
    selectedSubjectId,
    () => selectedSubject.value?.siteId ?? "",
  ],
  ([nextStudy, nextSubject, nextSubjectSite], [prevStudy, prevSubject]) => {
    if (nextSubject !== scopeStore.activeSubjectId) {
      scopeStore.activeSubjectId = nextSubject;
    }
    if (nextSubjectSite && nextSubjectSite !== scopeStore.activeSiteId) {
      scopeStore.activeSiteId = nextSubjectSite;
    }
    if (
      prevStudy !== undefined &&
      (nextStudy !== prevStudy || nextSubject !== prevSubject)
    ) {
      if (
        nextStudy !== routeStudyId.value ||
        nextSubject !== routeSubjectId.value
      ) {
        selectionChangedFromInitial.value = true;
      }
    }
    void resolveSelectedEnrollment();
  }
);

watch(
  [
    () => routeQuery("studyId") ?? "",
    () => routeQuery("siteId") ?? routeQuery("site") ?? "",
    () => routeQuery("subjectId") ?? routeQuery("participant") ?? "",
    () => routeQuery("enrollmentId") ?? "",
  ],
  async (
    [nextStudy, nextSite, nextSubject, nextEnrollment],
    [prevStudy, prevSite, prevSubject, prevEnrollment]
  ) => {
    if (
      nextStudy === prevStudy &&
      nextSite === prevSite &&
      nextSubject === prevSubject &&
      nextEnrollment === prevEnrollment
    ) {
      return;
    }
    routeStudyId.value = nextStudy;
    routeSubjectId.value = nextSubject;
    routeEnrollmentId.value = nextEnrollment;
    selectionChangedFromInitial.value = false;

    scopeStore.activeSiteId = nextSite;
    const studyChanged = Boolean(
      nextStudy && nextStudy !== scopeStore.activeStudyId
    );
    if (nextStudy) {
      setActiveStudyCode(nextStudy);
      scopeStore.activeStudyId = nextStudy;
      syncWorkspaceScope({
        studyId: nextStudy,
        siteId: nextSite,
      });
    } else if (prevStudy && !activeStudyCode.value) {
      scopeStore.activeStudyId = "";
    } else if (nextSite) {
      syncWorkspaceScope({
        siteId: nextSite,
      });
    }
    scopeStore.activeSubjectId = nextSubject;
    selectedSubjectId.value = nextSubject;
    if (studyChanged && nextStudy) {
      await scopeStore.loadSubjects(nextStudy);
    }
    if (nextSubject || studyChanged) {
      selectListedSubject();
    }
    await resolveSelectedEnrollment();
  }
);

onMounted(async () => {
  const incomingStudy = routeQuery("studyId")?.trim() ?? "";
  const incomingSite = routeQuery("siteId") ?? routeQuery("site") ?? "";
  const incomingSubject =
    routeQuery("subjectId") ?? routeQuery("participant") ?? "";

  if (incomingStudy || incomingSite) {
    if (incomingStudy) {
      setActiveStudyCode(incomingStudy);
      scopeStore.activeStudyId = incomingStudy;
    }
    if (incomingSite) {
      scopeStore.activeSiteId = incomingSite;
    }
    syncWorkspaceScope({
      ...(incomingStudy ? { studyId: incomingStudy } : {}),
      ...(incomingSite ? { siteId: incomingSite } : {}),
    });
  } else {
    const hydrated = resolveHydratedWorkspaceScope(route);
    if (hydrated.studyId || hydrated.siteId) {
      syncWorkspaceScope({
        ...(hydrated.studyId ? { studyId: hydrated.studyId } : {}),
        ...(hydrated.siteId ? { siteId: hydrated.siteId } : {}),
        router,
        route,
        syncRouteQuery: true,
      });
    } else if (!scopeStore.activeStudyId && activeStudyCode.value) {
      scopeStore.activeStudyId = activeStudyCode.value;
    }
  }

  if (incomingSubject) {
    scopeStore.activeSubjectId = incomingSubject;
    selectedSubjectId.value = incomingSubject;
  }
  if (scopeStore.activeStudyId) {
    await scopeStore.loadSubjects(scopeStore.activeStudyId);
  }
  selectListedSubject();
  await resolveSelectedEnrollment();
});
</script>

<style scoped src="../components/ecrf/ecrfFormBanners.css"></style>
