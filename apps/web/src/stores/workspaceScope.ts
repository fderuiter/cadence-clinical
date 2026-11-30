import { watch, type WatchStopHandle } from "vue";
import { DEMO_PARTICIPANTS, DEMO_STUDY } from "demo-fixtures";
import { getActivePinia, type Pinia } from "pinia";
import type {
  LocationQueryRaw,
  RouteLocationNormalizedLoaded,
  Router,
} from "vue-router";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";
import { shouldUseDemoDefaults, useClinicalScopeStore } from "./clinicalScope";
import { useStudyCanvasStore } from "./studyCanvas";
import {
  clearActiveStudyScope,
  getExplicitWorkspaceScopeFlags,
  getOrCreateExplicitWorkspaceScopeFlags,
  getSyncedStudyScope,
  intersectWorkspaceScopeWithGrants,
  syncActiveStudyScope,
  type PersonaScopeGrantContext,
} from "./studyScopeBridge";

export { intersectWorkspaceScopeWithGrants, type PersonaScopeGrantContext };

function cleanScopeString(value: unknown): string {
  return typeof value === "string" ? value.trim() : "";
}

export interface SyncWorkspaceScopeOptions {
  studyId?: string | null;
  siteId?: string | null;
  subjectId?: string | null;
  router?: Router | null;
  route?:
    | RouteLocationNormalizedLoaded
    | {
        name?: unknown;
        path?: string;
        query?: Record<string, unknown>;
        params?: Record<string, unknown>;
      }
    | null;
  syncRouteQuery?: boolean;
  siteQueryKey?: "siteId" | "site";
  lockStudyParam?: boolean;
}

/**
 * Synchronizes active study and site scope across `studyCanvas`, `clinicalScope`
 * (plus any mounted `clinical` or `etmf` Pinia stores), and optionally updates the
 * active route's `studyId` / `siteId` query parameters without fabricating synthetic IDs.
 */
export function syncWorkspaceScope(options: SyncWorkspaceScopeOptions): {
  studyId: string;
  siteId: string;
} {
  const pinia = getActivePinia() as
    | (Pinia & {
        _s?: Map<
          string,
          {
            currentStudyId?: string;
            currentSiteId?: string;
            selectedStudyId?: string;
            selectedSiteId?: string;
            activeStudyId?: string;
            activeSiteId?: string;
            activeSubjectId?: string;
          }
        >;
      })
    | undefined;
  const scopeStore = useClinicalScopeStore(pinia);
  const canvasStore = useStudyCanvasStore(pinia);
  const demoDefaults = shouldUseDemoDefaults(pinia);
  const explicitFlags = pinia
    ? getOrCreateExplicitWorkspaceScopeFlags(pinia)
    : null;
  const etmfInstance = pinia?._s?.get("etmf");
  const clinicalInstance = pinia?._s?.get("clinical");

  const prevStudy =
    cleanScopeString(scopeStore.activeStudyId) ||
    cleanScopeString(canvasStore.studyCode) ||
    cleanScopeString(getSyncedStudyScope(pinia));
  const prevSite = cleanScopeString(scopeStore.activeSiteId);

  const hasExplicitStudy = options.studyId !== undefined;
  const hasExplicitSite = options.siteId !== undefined;
  const hasExplicitSubject = options.subjectId !== undefined;
  const nextStudy = hasExplicitStudy
    ? cleanScopeString(options.studyId)
    : prevStudy;
  const studyChanged = nextStudy !== prevStudy;

  let nextSite: string;
  if (hasExplicitSite) {
    nextSite = cleanScopeString(options.siteId);
    if (explicitFlags) {
      explicitFlags.siteExplicit = Boolean(nextSite);
    }
  } else if (studyChanged) {
    nextSite = "";
    if (explicitFlags) {
      explicitFlags.siteExplicit = false;
    }
  } else if (demoDefaults && !explicitFlags?.siteExplicit) {
    nextSite = "";
  } else {
    nextSite = prevSite;
  }

  const siteChanged =
    (hasExplicitSite || studyChanged) && nextSite !== prevSite;

  let nextSubject: string;
  if (hasExplicitSubject) {
    nextSubject = cleanScopeString(options.subjectId);
  } else if (studyChanged || siteChanged) {
    nextSubject = "";
  } else {
    nextSubject = cleanScopeString(scopeStore.activeSubjectId);
  }

  if (hasExplicitStudy && explicitFlags) {
    explicitFlags.studyExplicit = Boolean(nextStudy);
  }

  if (hasExplicitStudy) {
    scopeStore.activeStudyId = nextStudy;
    if (clinicalInstance) {
      clinicalInstance.activeStudyId = nextStudy;
    }
    if (canvasStore.studyCode !== nextStudy) {
      canvasStore.openStudy(nextStudy);
    }
    if (nextStudy) {
      syncActiveStudyScope(nextStudy, pinia);
    } else {
      clearActiveStudyScope();
    }
  } else if (nextStudy && canvasStore.studyCode !== nextStudy) {
    canvasStore.openStudy(nextStudy);
    syncActiveStudyScope(nextStudy, pinia);
  }

  if (hasExplicitSite || studyChanged) {
    scopeStore.activeSiteId = nextSite;
    if (clinicalInstance) {
      clinicalInstance.activeSiteId = nextSite;
    }
  }

  if (hasExplicitSubject || studyChanged || siteChanged) {
    scopeStore.activeSubjectId = nextSubject;
    if (clinicalInstance) {
      clinicalInstance.activeSubjectId = nextSubject;
    }
  }

  if (etmfInstance) {
    if (hasExplicitStudy || nextStudy) {
      etmfInstance.currentStudyId = nextStudy;
    }
    if (hasExplicitSite || studyChanged) {
      etmfInstance.currentSiteId = nextSite;
    }
  }

  if (options.syncRouteQuery && options.router && options.route) {
    const isCanvasRoute = Boolean(
      options.lockStudyParam ||
      options.route.name === "study" ||
      cleanScopeString(options.route.params?.studyCode)
    );
    const siteKey = options.siteQueryKey ?? (isCanvasRoute ? "site" : "siteId");
    const currentQuery = options.route.query ?? {};
    const currentStudyQuery = isCanvasRoute
      ? cleanScopeString(options.route.params?.studyCode) || nextStudy
      : cleanScopeString(currentQuery.studyId);
    const currentSiteQuery =
      cleanScopeString(currentQuery[siteKey]) ||
      cleanScopeString(currentQuery.siteId) ||
      cleanScopeString(currentQuery.site);
    const currentSubjectQuery =
      cleanScopeString(currentQuery.subjectId) ||
      cleanScopeString(currentQuery.subject) ||
      cleanScopeString(currentQuery.participant);
    const currentNodeQuery = cleanScopeString(currentQuery.node);
    const hasParticipantNodeQuery = /^(?:enrollment|participant):/i.test(
      currentNodeQuery
    );

    const routeStudyChanged =
      (!isCanvasRoute &&
        Boolean(currentStudyQuery) &&
        currentStudyQuery !== nextStudy) ||
      (Boolean(prevStudy) && studyChanged);
    const routeSiteChanged =
      (hasExplicitSite && currentSiteQuery !== nextSite) ||
      (Boolean(prevSite) && siteChanged);
    const shouldClearRouteSubject =
      !hasExplicitSubject && (routeStudyChanged || routeSiteChanged);
    const subjectQueryKey = isCanvasRoute ? "participant" : "subjectId";
    const shouldUpdateRouteSubject =
      (hasExplicitSubject &&
        cleanScopeString(currentQuery[subjectQueryKey]) !== nextSubject) ||
      (shouldClearRouteSubject &&
        Boolean(
          currentSubjectQuery ||
          currentQuery.enrollmentId ||
          hasParticipantNodeQuery
        ));

    if (
      (!isCanvasRoute && currentStudyQuery !== nextStudy) ||
      (isCanvasRoute && Boolean(currentQuery.studyId)) ||
      cleanScopeString(currentQuery[siteKey]) !== nextSite ||
      shouldUpdateRouteSubject
    ) {
      const nextQuery: LocationQueryRaw = {
        ...(currentQuery as LocationQueryRaw),
      };
      if (isCanvasRoute) {
        delete nextQuery.studyId;
      } else if (nextStudy) {
        nextQuery.studyId = nextStudy;
      } else {
        delete nextQuery.studyId;
      }
      if (nextSite) {
        nextQuery[siteKey] = nextSite;
        if (siteKey === "site") {
          delete nextQuery.siteId;
        }
      } else {
        delete nextQuery[siteKey];
        delete nextQuery.site;
        delete nextQuery.siteId;
      }
      if (hasExplicitSubject) {
        if (nextSubject) {
          nextQuery[subjectQueryKey] = nextSubject;
        } else {
          delete nextQuery.subjectId;
          delete nextQuery.subject;
          delete nextQuery.participant;
          delete nextQuery.enrollmentId;
        }
      } else if (shouldClearRouteSubject) {
        delete nextQuery.subjectId;
        delete nextQuery.subject;
        delete nextQuery.participant;
        delete nextQuery.enrollmentId;
        if (hasParticipantNodeQuery) {
          delete nextQuery.node;
        }
      }
      if (typeof options.router.replace === "function") {
        try {
          const result = options.router.replace({ query: nextQuery });
          if (result && typeof result.catch === "function") {
            result.catch(() => {});
          }
        } catch {
          // Ignore router errors in isolated component mounts.
        }
      }
    }
  }

  return { studyId: nextStudy, siteId: nextSite };
}

/**
 * Resolves initial study and site scope from props and URL query/params first,
 * falling back to active `studyCanvas` and `clinicalScope` state without fabricating IDs.
 */
export function resolveHydratedWorkspaceScope(
  route?: {
    params?: Record<string, unknown>;
    query?: Record<string, unknown>;
  } | null,
  props?: { studyId?: string | null; siteId?: string | null }
): { studyId: string; siteId: string } {
  const pinia = getActivePinia();
  const demoDefaults = shouldUseDemoDefaults(pinia);
  const explicitFlags = getExplicitWorkspaceScopeFlags(pinia);
  const existingCanvas = (
    pinia as (Pinia & { _s?: Map<string, { studyCode?: string }> }) | undefined
  )?._s?.get("studyCanvas");
  const rawCanvasStudy = cleanScopeString(
    existingCanvas
      ? existingCanvas.studyCode
      : demoDefaults
        ? ""
        : useStudyCanvasStore(pinia).studyCode
  );
  const scopeStore = useClinicalScopeStore(pinia);
  if (!existingCanvas && !demoDefaults) {
    useStudyCanvasStore(pinia);
  }

  const explicitStudy =
    cleanScopeString(props?.studyId) ||
    cleanScopeString(route?.params?.studyCode) ||
    cleanScopeString(route?.query?.studyId) ||
    cleanScopeString(route?.query?.study_id) ||
    cleanScopeString(route?.query?.study);

  const canvasStudy =
    !demoDefaults || explicitFlags?.studyExplicit || Boolean(existingCanvas)
      ? rawCanvasStudy
      : "";
  const clinicalStudy = !demoDefaults
    ? cleanScopeString(scopeStore.activeStudyId)
    : canvasStudy || explicitFlags?.studyExplicit
      ? cleanScopeString(scopeStore.activeStudyId)
      : "";
  const bridgedStudy = !demoDefaults
    ? cleanScopeString(getSyncedStudyScope(pinia))
    : "";

  const studyId = explicitStudy || canvasStudy || clinicalStudy || bridgedStudy;

  const explicitSite =
    cleanScopeString(props?.siteId) ||
    cleanScopeString(route?.query?.siteId) ||
    cleanScopeString(route?.query?.site_id) ||
    cleanScopeString(route?.query?.site);

  let fallbackSite = "";
  if (
    !explicitSite &&
    !explicitStudy &&
    studyId &&
    (!demoDefaults || Boolean(explicitFlags?.siteExplicit)) &&
    cleanScopeString(scopeStore.activeStudyId) === studyId
  ) {
    fallbackSite = cleanScopeString(scopeStore.activeSiteId);
  }

  return {
    studyId,
    siteId: explicitSite || fallbackSite,
  };
}

/**
 * Resolves initial pseudonymous participant scope from route query parameters first,
 * falling back to `clinicalScope.activeSubjectId` only when the hydrated study and site match.
 */
export function resolveHydratedSubjectScope(
  route?: {
    params?: Record<string, unknown>;
    query?: Record<string, unknown>;
  } | null,
  hydratedScope?: { studyId?: string; siteId?: string } | null
): string {
  const pinia = getActivePinia();
  const demoDefaults = shouldUseDemoDefaults(pinia);
  const explicitFlags = getExplicitWorkspaceScopeFlags(pinia);
  const scopeStore = useClinicalScopeStore(pinia);

  const explicitParticipant =
    cleanScopeString(route?.query?.subjectId) ||
    cleanScopeString(route?.query?.subject_id) ||
    cleanScopeString(route?.query?.subject) ||
    cleanScopeString(route?.query?.participant);
  if (explicitParticipant && !explicitParticipant.includes(":")) {
    return explicitParticipant;
  }

  const resolvedStudy = cleanScopeString(hydratedScope?.studyId);
  const resolvedSite = cleanScopeString(hydratedScope?.siteId);
  if (!resolvedStudy) {
    return "";
  }
  const storeStudy = cleanScopeString(scopeStore.activeStudyId);
  const storeSite = cleanScopeString(scopeStore.activeSiteId);
  const rawSubject = cleanScopeString(scopeStore.activeSubjectId);
  if (!rawSubject || storeStudy !== resolvedStudy) {
    return "";
  }
  if (
    demoDefaults &&
    !explicitFlags?.studyExplicit &&
    rawSubject === "SUBJ-001"
  ) {
    return "";
  }
  if (resolvedSite && storeSite && storeSite !== resolvedSite) {
    return "";
  }
  if (resolvedSite) {
    const matchedSubject = scopeStore.subjects?.find(
      (s) => s.id === rawSubject
    );
    const subjectSite = cleanScopeString(
      matchedSubject?.siteId ?? matchedSubject?.site_id
    );
    if (
      subjectSite &&
      subjectSite.toUpperCase() !== resolvedSite.toUpperCase()
    ) {
      return "";
    }
    if (!subjectSite && demoDefaults && resolvedStudy === DEMO_STUDY.code) {
      const demoMatch = DEMO_PARTICIPANTS.find(
        (p) => p.subjectCode === rawSubject
      );
      if (
        demoMatch?.siteCode &&
        demoMatch.siteCode.toUpperCase() !== resolvedSite.toUpperCase()
      ) {
        return "";
      }
    }
  }
  return rawSubject;
}

function findKnownSubjectSiteInStores(
  pinia: Pinia,
  studyCode: string,
  subjectCode: string
): string {
  if (!studyCode || !subjectCode) return "";
  const scopeStore = useClinicalScopeStore(pinia);
  const matchedClinical = scopeStore.subjects?.find(
    (item) => item?.id === subjectCode
  );
  const clinicalSite = cleanScopeString(
    matchedClinical?.siteId ?? matchedClinical?.site_id
  );
  if (clinicalSite) return clinicalSite;

  const existingCanvas = (
    pinia as Pinia & {
      _s?: Map<
        string,
        {
          studyCode?: string;
          knownParticipants?: Record<
            string,
            { subject_id?: string; site_id?: string | null }
          >;
        }
      >;
    }
  )._s?.get("studyCanvas");
  if (
    existingCanvas?.studyCode === studyCode &&
    existingCanvas.knownParticipants
  ) {
    const knownList: Array<{ subject_id?: string; site_id?: string | null }> =
      Object.values(existingCanvas.knownParticipants);
    const matchedCanvas = knownList.find(
      (item) => item?.subject_id === subjectCode
    );
    const canvasSite = cleanScopeString(matchedCanvas?.site_id);
    if (canvasSite) return canvasSite;
  }

  if (shouldUseDemoDefaults(pinia) && studyCode === DEMO_STUDY.code) {
    const demoMatch = DEMO_PARTICIPANTS.find(
      (item) => item.subjectCode === subjectCode
    );
    if (demoMatch?.siteCode) return cleanScopeString(demoMatch.siteCode);
  }
  return "";
}

export function isSubjectCompatibleWithSite(
  studyId?: string | null,
  siteId?: string | null,
  subjectId?: string | null
): boolean {
  const cleanSite = cleanScopeString(siteId);
  const cleanSubject = cleanScopeString(subjectId);
  if (!cleanSite || !cleanSubject) return true;
  const pinia = getActivePinia();
  if (!pinia) return true;
  const cleanStudy =
    cleanScopeString(studyId) ||
    cleanScopeString(useClinicalScopeStore(pinia).activeStudyId) ||
    cleanScopeString(getSyncedStudyScope(pinia));
  if (!cleanStudy) return true;
  const knownSite = findKnownSubjectSiteInStores(
    pinia,
    cleanStudy,
    cleanSubject
  );
  return !knownSite || knownSite.toUpperCase() === cleanSite.toUpperCase();
}

export function reconcileWatchedSubjectScope(options: {
  nextStudy?: string | null;
  nextSite?: string | null;
  nextSubject?: string | null;
  prevStudy?: string | null;
  prevSite?: string | null;
  prevSubject?: string | null;
  routeScope?: { studyId?: string; siteId?: string } | null;
  scopeStore: { activeSubjectId: string };
}): string {
  const study = cleanScopeString(options.nextStudy);
  const site = cleanScopeString(options.nextSite);
  const subject = cleanScopeString(options.nextSubject);
  if (!subject) return "";

  const parentChanged =
    study !== cleanScopeString(options.prevStudy) ||
    site !== cleanScopeString(options.prevSite);
  const routeMatchesTargetParent =
    cleanScopeString(options.routeScope?.studyId) === study &&
    cleanScopeString(options.routeScope?.siteId) === site;
  if (
    (parentChanged &&
      subject === cleanScopeString(options.prevSubject) &&
      !routeMatchesTargetParent) ||
    !isSubjectCompatibleWithSite(study, site, subject)
  ) {
    options.scopeStore.activeSubjectId = "";
    return "";
  }
  return subject;
}

export function watchStandaloneScopeStore(options: {
  scopeStore: {
    activeStudyId: string;
    activeSiteId: string;
    activeSubjectId: string;
  };
  readRouteScope: () => { studyId?: string; siteId?: string } | null;
  onSync: (resolved: {
    studyId: string;
    siteId: string;
    subjectId: string;
  }) => void;
}): WatchStopHandle {
  return watch(
    [
      () => options.scopeStore.activeStudyId,
      () => options.scopeStore.activeSiteId,
      () => options.scopeStore.activeSubjectId,
    ],
    (
      [nextStudy, nextSite, nextSubject],
      [prevStudy, prevSite, prevSubject]
    ) => {
      const subjectId = reconcileWatchedSubjectScope({
        nextStudy,
        nextSite,
        nextSubject,
        prevStudy,
        prevSite,
        prevSubject,
        routeScope: options.readRouteScope(),
        scopeStore: options.scopeStore,
      });
      options.onSync({
        studyId: cleanScopeString(nextStudy),
        siteId: cleanScopeString(nextSite),
        subjectId,
      });
    }
  );
}

/**
 * Clears synchronized workspace study and site state on sign-out, session expiry,
 * persona switch, or tenant/account switch.
 */
export function clearSynchronizedWorkspaceScope(): void {
  const pinia = getActivePinia() as
    | (Pinia & {
        _s?: Map<string, Record<string, unknown>>;
      })
    | undefined;
  if (!pinia) return;
  const flags = getExplicitWorkspaceScopeFlags(pinia);
  if (flags) {
    flags.studyExplicit = false;
    flags.siteExplicit = false;
  }
  const demoDefaults = shouldUseDemoDefaults(pinia);

  clearActiveStudyScope();

  if ("clinicalScope" in pinia.state.value) {
    const scopeStore = useClinicalScopeStore(pinia);
    scopeStore.$reset();
    if (!demoDefaults) {
      scopeStore.activeStudyId = "";
      scopeStore.activeSiteId = "";
    }
  }

  const clinicalInstance = pinia._s?.get("clinical");
  if (clinicalInstance && !demoDefaults) {
    clinicalInstance.activeStudyId = "";
    clinicalInstance.activeSiteId = "";
  }

  const etmfInstance = pinia._s?.get("etmf");
  if (etmfInstance) {
    etmfInstance.currentStudyId = "";
    etmfInstance.currentSiteId = "";
  }
}

registerSessionCacheClearHandler((context?: PersonaScopeGrantContext) => {
  if (context?.reason === "persona-switch") {
    return;
  }
  clearSynchronizedWorkspaceScope();
});
registerLogoutCleanup(clearSynchronizedWorkspaceScope);
