import { watch, type ComputedRef } from "vue";
import type {
  LocationQueryRaw,
  RouteLocationNormalizedLoaded,
  Router,
} from "vue-router";
import type { SubjectSummary } from "../../api/executionApi";
import {
  isSubjectCompatibleWithSite,
  syncWorkspaceScope,
} from "../../stores/workspaceScope";
import { participantMatchesActiveSite, single } from "./canvasQueryTypes";
import type { CanvasLocationBuilders } from "./useCanvasNavigation";
import type { CanvasRouteState, StudyCanvasStore } from "./useCanvasRouteState";
import type { StudyEffectsAuthStore } from "./useCanvasStudyEffects";

export interface UseCanvasScopeWatchersOptions {
  route: RouteLocationNormalizedLoaded;
  router: Router;
  authStore: StudyEffectsAuthStore;
  canvas: StudyCanvasStore;
  state: CanvasRouteState;
  locations: CanvasLocationBuilders;
  callerAuthKey: ComputedRef<string>;
  loadStudyDirectory: () => Promise<void>;
  resetActiveWorkspaces: () => void;
}

function isSiteInList(
  candidate: string | null | undefined,
  allowedSites: string[]
): boolean {
  const clean = (candidate || "").trim();
  return (
    !clean || allowedSites.some((s) => s.toUpperCase() === clean.toUpperCase())
  );
}

function isSubjectBlockedForAllSites(
  studyCode: string,
  subjectCode: string,
  allowedSites: string[]
): boolean {
  return (
    Boolean(subjectCode) &&
    allowedSites.every(
      (site) => !isSubjectCompatibleWithSite(studyCode, site, subjectCode)
    )
  );
}

function computeSiteMismatches(
  state: CanvasRouteState,
  activeSite: string,
  selected: SubjectSummary | null,
  record: SubjectSummary | null,
  codeParam: string,
  rawSubject: string
) {
  const study = state.studyCode.value;
  const mismatchedNode = Boolean(
    state.selectedNode.value &&
    selected &&
    !participantMatchesActiveSite(selected, activeSite)
  );
  const recordBlocked =
    Boolean(state.recordRef.value && record) &&
    !participantMatchesActiveSite(record, activeSite);
  const codeBlocked =
    Boolean(codeParam) &&
    !isSubjectCompatibleWithSite(study, activeSite, codeParam);
  const cleanSubject = rawSubject.trim();
  const mismatchedSubject =
    Boolean(cleanSubject) &&
    !isSubjectCompatibleWithSite(study, activeSite, cleanSubject);
  return {
    mismatchedNode,
    mismatchedParticipant: recordBlocked || codeBlocked,
    mismatchedSubject,
  };
}

function shouldLoadParticipantsPage(
  canvas: StudyCanvasStore,
  filter: { status: string; siteId: string; q: string }
): boolean {
  const loaded = canvas.participantsFilter;
  const sameFilter =
    (loaded.status ?? "") === filter.status &&
    (loaded.siteId ?? "") === filter.siteId &&
    (loaded.q ?? "") === filter.q;
  const hasPage =
    canvas.participants.length > 0 || canvas.participantsTotal > 0;
  return !sameFilter || (!hasPage && !canvas.participantsLoading);
}

export function useCanvasScopeWatchers(options: UseCanvasScopeWatchersOptions) {
  const {
    route,
    router,
    authStore,
    canvas,
    state,
    locations,
    callerAuthKey,
    loadStudyDirectory,
    resetActiveWorkspaces,
  } = options;

  watch(
    [state.studyCode, () => state.recordParticipant.value?.subject_id],
    ([study, code]) => {
      const participant = state.recordParticipant.value;
      if (participant && code && canvas.record.subjectCode !== code) {
        if (study && !authStore.isLoggingOut && !authStore.sessionExpired) {
          syncWorkspaceScope({
            studyId: study,
            siteId: state.siteFilter.value || participant.site_id || "",
            subjectId: code,
          });
        }
        canvas.loadRecord(participant);
      }
    },
    { immediate: true }
  );

  watch(
    [state.studyCode, state.participantCodeQuery],
    ([code, subjectCode]) => {
      if (!code || !subjectCode || state.codeQueryParticipant.value) return;
      void canvas.resolveParticipantByCode(subjectCode, code);
    },
    { immediate: true }
  );

  watch(
    [
      state.siteFilter,
      state.selectedParticipant,
      state.recordParticipant,
      state.participantCodeQuery,
      () => single(route.query.subject),
    ],
    ([activeSite, selected, record, codeParam, rawSubject]) => {
      if (!activeSite) return;
      if (
        canvas.record.subjectCode &&
        !isSubjectCompatibleWithSite(
          state.studyCode.value,
          activeSite,
          canvas.record.subjectCode
        )
      ) {
        canvas.clearActiveRecord();
      }
      const { mismatchedNode, mismatchedParticipant, mismatchedSubject } =
        computeSiteMismatches(
          state,
          activeSite,
          selected,
          record,
          codeParam,
          rawSubject
        );
      if (!mismatchedNode && !mismatchedParticipant && !mismatchedSubject) {
        return;
      }
      const nextQuery: LocationQueryRaw = { ...route.query };
      if (mismatchedNode) delete nextQuery.node;
      if (mismatchedParticipant) delete nextQuery.participant;
      if (mismatchedSubject) delete nextQuery.subject;
      void router.replace({
        name: "study",
        params: { studyCode: state.studyCode.value },
        query: nextQuery,
      });
    },
    { immediate: true }
  );

  function scrubDisallowedSites(allowedSites: string[]) {
    const nextQuery: LocationQueryRaw = { ...route.query };
    let changed = false;
    if (!isSiteInList(state.siteFilter.value, allowedSites)) {
      delete nextQuery.site;
      delete nextQuery.siteId;
      changed = true;
    }
    if (!isSiteInList(state.selectedParticipant.value?.site_id, allowedSites)) {
      delete nextQuery.node;
      changed = true;
    }
    const participantBlocked =
      !isSiteInList(state.recordParticipant.value?.site_id, allowedSites) ||
      isSubjectBlockedForAllSites(
        state.studyCode.value,
        state.participantCodeQuery.value,
        allowedSites
      );
    if (participantBlocked) {
      delete nextQuery.participant;
      changed = true;
    }
    if (
      isSubjectBlockedForAllSites(
        state.studyCode.value,
        single(route.query.subject).trim(),
        allowedSites
      )
    ) {
      delete nextQuery.subject;
      changed = true;
    }
    if (changed) {
      void router.replace({
        name: "study",
        params: { studyCode: state.studyCode.value },
        query: nextQuery,
      });
    }
  }

  watch(callerAuthKey, (_next, prev) => {
    if (!prev || !authStore.isAuthenticated || !state.studyCode.value) return;
    const allowedStudies: string[] = authStore.assignedStudyIds ?? [];
    if (
      !authStore.hasAllStudiesScope &&
      allowedStudies.length > 0 &&
      !allowedStudies.some(
        (code) => code.toUpperCase() === state.studyCode.value.toUpperCase()
      )
    ) {
      void router.replace(locations.studyLocation({}, ""));
      return;
    }
    const allowedSites: string[] = authStore.assignedSiteIds ?? [];
    if (allowedSites.length > 0) scrubDisallowedSites(allowedSites);
  });

  function loadCurrentParticipants() {
    const filter = {
      status: state.statusFilter.value,
      siteId: state.siteFilter.value,
      q: state.participantSearchFilter.value,
    };
    if (shouldLoadParticipantsPage(canvas, filter)) {
      canvas.loadParticipants({
        status: filter.status || undefined,
        siteId: filter.siteId || undefined,
        q: filter.q || undefined,
      });
    }
  }

  function syncActiveStageData() {
    if (
      !state.studyCode.value ||
      state.isParticipantRecordOpen.value ||
      state.hasOpenForm.value ||
      state.openObservationRef.value
    ) {
      return;
    }
    if (!state.stage.value) {
      if (!canvas.pulse && !canvas.pulseLoading) canvas.loadPulse();
      return;
    }
    if (state.section.value?.id === "participants") loadCurrentParticipants();
  }

  watch(
    [
      state.studyCode,
      () => state.stage.value?.id,
      () => state.section.value?.id,
      state.statusFilter,
      state.siteFilter,
      state.participantSearchFilter,
      state.isParticipantRecordOpen,
      callerAuthKey,
    ],
    syncActiveStageData,
    { immediate: true }
  );

  function handleDemoReset() {
    resetActiveWorkspaces();
    const code = state.studyCode.value;
    canvas.openStudy(code);
    if (!code) void loadStudyDirectory();
    else if (!state.stage.value) canvas.loadPulse();
    else if (state.section.value?.id === "participants") {
      loadCurrentParticipants();
    }
  }

  return { handleDemoReset };
}
