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
import {
  buildStudiesWorkspacePath,
  readInstantiatedClinicalScope,
  resolveSiteReadinessPath,
} from "../canvas/paletteScope";
import { isScreenAvailable } from "../router/availability.js";
import { isDemoBuild } from "../utils/demoMode.js";
import { shouldUseDemoDefaults, useClinicalScopeStore } from "./clinicalScope";
import { useStudyCanvasStore } from "./studyCanvas";
import {
  clearActiveStudyScope,
  getExistingBridgedStudyScope,
  getExplicitWorkspaceScopeFlags,
  getOrCreateExplicitWorkspaceScopeFlags,
  getPiniaStudyScopeRef,
  getSyncedStudyScope,
  normalizeStudyCode,
  runWithBridgeSyncLock,
  syncActiveStudyScope,
  type ExplicitWorkspaceScopeFlags,
  type PersonaScopeGrantContext,
} from "./studyScopeBridge";

import {
  advanceWorkspaceScopeEpoch,
  getWorkspaceScopeEpoch,
  getWorkspaceScopeSignal,
  isScopeEpochCurrent,
  onWorkspaceScopeEpochChange,
  useWorkspaceScopeEpochRef,
  type WorkspaceScopeEpochListener,
} from "./workspaceScopeEpoch";

export {
  advanceWorkspaceScopeEpoch,
  getWorkspaceScopeEpoch,
  getWorkspaceScopeSignal,
  isScopeEpochCurrent,
  onWorkspaceScopeEpochChange,
  useWorkspaceScopeEpochRef,
  type PersonaScopeGrantContext,
  type WorkspaceScopeEpochListener,
};

function cleanScopeString(value: unknown): string {
  const candidate = Array.isArray(value) ? value[0] : value;
  return typeof candidate === "string" ? candidate.trim() : "";
}

export interface SyncWorkspaceScopeOptions {
  studyId?: string | null;
  siteId?: string | null;
  subjectId?: string | null;
  visitId?: string | null;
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

export interface ActivateWorkspaceScopeResult {
  committed: boolean;
  rolledBack: boolean;
  epoch: number;
  studyId: string;
  siteId: string;
}

type PiniaWithRegistry = Pinia & {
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
      activeVisitId?: string;
    }
  >;
};

interface WorkspaceScopeSnapshot {
  clinicalScope: {
    activeStudyId: string;
    activeSiteId: string;
    activeSubjectId: string;
    activeVisitId: string;
  };
  clinical: {
    activeStudyId: string;
    activeSiteId: string;
    activeSubjectId: string;
    activeVisitId: string;
  } | null;
  studyCanvasCode: string;
  etmf: {
    currentStudyId: string;
    currentSiteId: string;
  } | null;
  bridgedStudy: string;
  explicitFlags: ExplicitWorkspaceScopeFlags | null;
}

const routeSyncInFlightByPinia = new WeakMap<Pinia, number>();
let standaloneRouteSyncInFlight = 0;

function beginWorkspaceRouteSync(pinia: Pinia | undefined): void {
  if (!pinia) {
    standaloneRouteSyncInFlight += 1;
    return;
  }
  routeSyncInFlightByPinia.set(
    pinia,
    (routeSyncInFlightByPinia.get(pinia) ?? 0) + 1
  );
}

function endWorkspaceRouteSync(pinia: Pinia | undefined): void {
  if (!pinia) {
    standaloneRouteSyncInFlight = Math.max(0, standaloneRouteSyncInFlight - 1);
    return;
  }
  const next = (routeSyncInFlightByPinia.get(pinia) ?? 0) - 1;
  if (next <= 0) {
    routeSyncInFlightByPinia.delete(pinia);
  } else {
    routeSyncInFlightByPinia.set(pinia, next);
  }
}

function isWorkspaceRouteSyncInFlight(pinia: Pinia | undefined): boolean {
  if (!pinia) return standaloneRouteSyncInFlight > 0;
  return (routeSyncInFlightByPinia.get(pinia) ?? 0) > 0;
}

/**
 * Vue Router 4 returns a NavigationFailure (bitmask: aborted=4, cancelled=8, duplicated=16)
 * instead of rejecting when a navigation guard blocks a transition.
 */
function isRouteNavigationCancelled(result: unknown): boolean {
  if (result === false) return true;
  if (!result || typeof result !== "object") return false;
  const failure = result as { type?: unknown; to?: unknown; from?: unknown };
  if (typeof failure.type === "number") {
    const ABORTED = 4;
    const CANCELLED = 8;
    return Boolean(failure.type & (ABORTED | CANCELLED));
  }
  return (
    "cancelled" in failure &&
    Boolean((failure as { cancelled?: unknown }).cancelled)
  );
}

function captureWorkspaceScopeSnapshot(
  pinia: PiniaWithRegistry | undefined
): WorkspaceScopeSnapshot {
  const scopeStore = useClinicalScopeStore(pinia);
  const canvasStore = useStudyCanvasStore(pinia);
  const etmfInstance = pinia?._s?.get("etmf");
  const clinicalInstance = pinia?._s?.get("clinical");
  const flags = getExplicitWorkspaceScopeFlags(pinia);
  return {
    clinicalScope: {
      activeStudyId: cleanScopeString(scopeStore.activeStudyId),
      activeSiteId: cleanScopeString(scopeStore.activeSiteId),
      activeSubjectId: cleanScopeString(scopeStore.activeSubjectId),
      activeVisitId: cleanScopeString(scopeStore.activeVisitId),
    },
    clinical: clinicalInstance
      ? {
          activeStudyId: cleanScopeString(clinicalInstance.activeStudyId),
          activeSiteId: cleanScopeString(clinicalInstance.activeSiteId),
          activeSubjectId: cleanScopeString(clinicalInstance.activeSubjectId),
          activeVisitId: cleanScopeString(clinicalInstance.activeVisitId),
        }
      : null,
    studyCanvasCode: cleanScopeString(canvasStore.studyCode),
    etmf: etmfInstance
      ? {
          currentStudyId: cleanScopeString(etmfInstance.currentStudyId),
          currentSiteId: cleanScopeString(etmfInstance.currentSiteId),
        }
      : null,
    bridgedStudy: cleanScopeString(getSyncedStudyScope(pinia)),
    explicitFlags: flags
      ? {
          studyExplicit: flags.studyExplicit,
          siteExplicit: flags.siteExplicit,
        }
      : null,
  };
}

function restoreWorkspaceScopeSnapshot(
  pinia: PiniaWithRegistry | undefined,
  snapshot: WorkspaceScopeSnapshot
): void {
  const scopeStore = useClinicalScopeStore(pinia);
  const canvasStore = useStudyCanvasStore(pinia);
  const etmfInstance = pinia?._s?.get("etmf");
  const clinicalInstance = pinia?._s?.get("clinical");
  const flags = pinia ? getOrCreateExplicitWorkspaceScopeFlags(pinia) : null;

  advanceWorkspaceScopeEpoch(pinia);

  runWithBridgeSyncLock(() => {
    scopeStore.activeStudyId = snapshot.clinicalScope.activeStudyId;
    scopeStore.activeSiteId = snapshot.clinicalScope.activeSiteId;
    scopeStore.activeSubjectId = snapshot.clinicalScope.activeSubjectId;
    scopeStore.activeVisitId = snapshot.clinicalScope.activeVisitId;

    if (clinicalInstance && snapshot.clinical) {
      clinicalInstance.activeStudyId = snapshot.clinical.activeStudyId;
      clinicalInstance.activeSiteId = snapshot.clinical.activeSiteId;
      clinicalInstance.activeSubjectId = snapshot.clinical.activeSubjectId;
      clinicalInstance.activeVisitId = snapshot.clinical.activeVisitId;
    }

    if (canvasStore.studyCode !== snapshot.studyCanvasCode) {
      canvasStore.openStudy(snapshot.studyCanvasCode);
    }

    if (etmfInstance && snapshot.etmf) {
      etmfInstance.currentStudyId = snapshot.etmf.currentStudyId;
      etmfInstance.currentSiteId = snapshot.etmf.currentSiteId;
    }

    const scopeRef = getPiniaStudyScopeRef(pinia);
    if (scopeRef) {
      scopeRef.value = snapshot.bridgedStudy;
    }

    if (flags && snapshot.explicitFlags) {
      flags.studyExplicit = snapshot.explicitFlags.studyExplicit;
      flags.siteExplicit = snapshot.explicitFlags.siteExplicit;
    }
  });
}

function applyWorkspaceScopeMutation(options: SyncWorkspaceScopeOptions): {
  pinia: PiniaWithRegistry | undefined;
  snapshot: WorkspaceScopeSnapshot;
  epoch: number;
  nextStudy: string;
  nextSite: string;
  nextQuery: LocationQueryRaw | null;
} {
  const pinia = getActivePinia() as PiniaWithRegistry | undefined;
  const scopeStore = useClinicalScopeStore(pinia);
  const canvasStore = useStudyCanvasStore(pinia);
  const demoDefaults = shouldUseDemoDefaults(pinia);
  const snapshot = captureWorkspaceScopeSnapshot(pinia);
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
  const prevSubject = cleanScopeString(scopeStore.activeSubjectId);
  const prevVisit = cleanScopeString(scopeStore.activeVisitId);

  const hasExplicitStudy = options.studyId !== undefined;
  const hasExplicitSite = options.siteId !== undefined;
  const hasExplicitSubject = options.subjectId !== undefined;
  const hasExplicitVisit = options.visitId !== undefined;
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
    nextSubject = prevSubject;
  }
  const subjectChanged = nextSubject !== prevSubject;

  let nextVisit: string;
  if (hasExplicitVisit) {
    nextVisit = cleanScopeString(options.visitId);
  } else if (studyChanged || siteChanged || subjectChanged) {
    nextVisit = "";
  } else {
    nextVisit = prevVisit;
  }
  const visitChanged = nextVisit !== prevVisit;

  const isSameSubjectSiteHydration =
    !studyChanged &&
    !subjectChanged &&
    !visitChanged &&
    Boolean(prevSubject) &&
    !prevSite &&
    Boolean(nextSite);

  const epoch =
    (studyChanged || siteChanged || subjectChanged || visitChanged) &&
    !isSameSubjectSiteHydration
      ? advanceWorkspaceScopeEpoch(pinia).epoch
      : getWorkspaceScopeEpoch(pinia);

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
    if (
      hasExplicitSubject &&
      !nextSubject &&
      options.syncRouteQuery &&
      !canvasStore.record.loading &&
      canvasStore.record.subjectCode
    ) {
      canvasStore.clearActiveRecord();
    }
  }

  if (hasExplicitVisit || studyChanged || siteChanged || subjectChanged) {
    scopeStore.activeVisitId = nextVisit;
    if (clinicalInstance) {
      clinicalInstance.activeVisitId = nextVisit;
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

  let nextQuery: LocationQueryRaw | null = null;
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
      cleanScopeString(currentQuery.subject_id) ||
      cleanScopeString(currentQuery.subject) ||
      cleanScopeString(currentQuery.participant);
    const currentEnrollmentQuery = cleanScopeString(currentQuery.enrollmentId);
    const currentNodeQuery = cleanScopeString(currentQuery.node);
    const hasParticipantNodeQuery = /^(?:enrollment|participant):/i.test(
      currentNodeQuery
    );
    const hasParticipantQueryAlias = Boolean(
      currentSubjectQuery || currentEnrollmentQuery || hasParticipantNodeQuery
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
    const nonCanonicalSubjectKeys =
      subjectQueryKey === "participant"
        ? (["subjectId", "subject_id", "subject"] as const)
        : (["subject_id", "subject", "participant"] as const);
    const hasNonCanonicalSubjectAlias = nonCanonicalSubjectKeys.some((key) =>
      Boolean(cleanScopeString(currentQuery[key]))
    );
    const shouldClearParticipantAliases =
      (hasExplicitSubject && !nextSubject) || shouldClearRouteSubject;
    const shouldUpdateRouteSubject = shouldClearParticipantAliases
      ? hasParticipantQueryAlias
      : hasExplicitSubject &&
        (cleanScopeString(currentQuery[subjectQueryKey]) !== nextSubject ||
          hasNonCanonicalSubjectAlias);

    const currentVisitQuery = cleanScopeString(currentQuery.visitId);
    const hasStaleVisitOrFormQuery = Boolean(
      currentVisitQuery ||
      cleanScopeString(currentQuery.plannedActivityId) ||
      cleanScopeString(currentQuery.collectionSpecId) ||
      cleanScopeString(currentQuery.formId)
    );
    const routeSubjectSwitched =
      (hasExplicitSubject &&
        Boolean(currentSubjectQuery) &&
        currentSubjectQuery !== nextSubject) ||
      (Boolean(prevSubject) && subjectChanged);
    const routeVisitSwitched =
      (hasExplicitVisit &&
        Boolean(currentVisitQuery) &&
        currentVisitQuery !== nextVisit) ||
      (Boolean(prevVisit) && visitChanged);
    const shouldStripStaleVisitFormParams =
      routeStudyChanged ||
      routeSiteChanged ||
      shouldClearParticipantAliases ||
      routeSubjectSwitched ||
      (hasExplicitVisit && !nextVisit);
    const shouldUpdateRouteVisit = hasExplicitVisit
      ? currentVisitQuery !== nextVisit ||
        (routeVisitSwitched && hasStaleVisitOrFormQuery)
      : shouldStripStaleVisitFormParams && hasStaleVisitOrFormQuery;

    if (
      (!isCanvasRoute && currentStudyQuery !== nextStudy) ||
      (isCanvasRoute && Boolean(currentQuery.studyId)) ||
      cleanScopeString(currentQuery[siteKey]) !== nextSite ||
      shouldUpdateRouteSubject ||
      (routeSubjectSwitched && Boolean(currentEnrollmentQuery)) ||
      shouldUpdateRouteVisit
    ) {
      const candidateQuery: LocationQueryRaw = {
        ...(currentQuery as LocationQueryRaw),
      };
      if (isCanvasRoute) {
        delete candidateQuery.studyId;
      } else if (nextStudy) {
        candidateQuery.studyId = nextStudy;
      } else {
        delete candidateQuery.studyId;
      }
      if (nextSite) {
        candidateQuery[siteKey] = nextSite;
        if (siteKey === "site") {
          delete candidateQuery.siteId;
        }
      } else {
        delete candidateQuery[siteKey];
        delete candidateQuery.site;
        delete candidateQuery.siteId;
      }
      if (shouldClearParticipantAliases) {
        delete candidateQuery.subjectId;
        delete candidateQuery.subject_id;
        delete candidateQuery.subject;
        delete candidateQuery.participant;
        delete candidateQuery.enrollmentId;
        if (hasParticipantNodeQuery) {
          delete candidateQuery.node;
        }
      } else if (hasExplicitSubject && nextSubject) {
        for (const alias of nonCanonicalSubjectKeys) {
          delete candidateQuery[alias];
        }
        candidateQuery[subjectQueryKey] = nextSubject;
      }
      if (routeSubjectSwitched) {
        delete candidateQuery.enrollmentId;
      }
      if (
        shouldStripStaleVisitFormParams ||
        (hasExplicitVisit && routeVisitSwitched)
      ) {
        delete candidateQuery.visitId;
        delete candidateQuery.plannedActivityId;
        delete candidateQuery.collectionSpecId;
        delete candidateQuery.formId;
      }
      if (hasExplicitVisit && nextVisit) {
        candidateQuery.visitId = nextVisit;
      }
      nextQuery = candidateQuery;
    }
  }

  return { pinia, snapshot, epoch, nextStudy, nextSite, nextQuery };
}

/**
 * Atomically activates a new workspace scope (WORK-ADR-701): snapshots synchronized stores,
 * advances the monotonic scope epoch & aborts superseded in-flight requests, awaits route
 * commitment, and atomically rolls back all stores if a dirty guard or navigation failure
 * cancels the transition.
 */
export async function activateWorkspaceScope(
  options: SyncWorkspaceScopeOptions
): Promise<ActivateWorkspaceScopeResult> {
  const { pinia, snapshot, epoch, nextStudy, nextSite, nextQuery } =
    applyWorkspaceScopeMutation(options);

  if (nextQuery && typeof options.router?.replace === "function") {
    beginWorkspaceRouteSync(pinia);
    try {
      const navResult = await options.router.replace({ query: nextQuery });
      if (isRouteNavigationCancelled(navResult)) {
        if (isScopeEpochCurrent(epoch, pinia)) {
          restoreWorkspaceScopeSnapshot(pinia, snapshot);
        }
        return {
          committed: false,
          rolledBack: true,
          epoch: getWorkspaceScopeEpoch(pinia),
          studyId: snapshot.clinicalScope.activeStudyId,
          siteId: snapshot.clinicalScope.activeSiteId,
        };
      }
    } catch {
      if (isScopeEpochCurrent(epoch, pinia)) {
        restoreWorkspaceScopeSnapshot(pinia, snapshot);
      }
      return {
        committed: false,
        rolledBack: true,
        epoch: getWorkspaceScopeEpoch(pinia),
        studyId: snapshot.clinicalScope.activeStudyId,
        siteId: snapshot.clinicalScope.activeSiteId,
      };
    } finally {
      endWorkspaceRouteSync(pinia);
    }
  }

  return {
    committed: true,
    rolledBack: false,
    epoch,
    studyId: nextStudy,
    siteId: nextSite,
  };
}

/**
 * Synchronizes active study and site scope across `studyCanvas`, `clinicalScope`
 * (plus any mounted `clinical` or `etmf` Pinia stores), and optionally updates the
 * active route's `studyId` / `siteId` query parameters without fabricating synthetic IDs.
 * Delegates to the same snapshot, epoch-cancellation, and atomic rollback engine as
 * `activateWorkspaceScope`.
 */
export function syncWorkspaceScope(options: SyncWorkspaceScopeOptions): {
  studyId: string;
  siteId: string;
} {
  const { pinia, snapshot, epoch, nextStudy, nextSite, nextQuery } =
    applyWorkspaceScopeMutation(options);

  if (nextQuery && typeof options.router?.replace === "function") {
    beginWorkspaceRouteSync(pinia);
    try {
      const result = options.router.replace({ query: nextQuery });
      if (result && typeof result.then === "function") {
        void result
          .then(
            (navResult) => {
              if (
                isRouteNavigationCancelled(navResult) &&
                isScopeEpochCurrent(epoch, pinia)
              ) {
                restoreWorkspaceScopeSnapshot(pinia, snapshot);
              }
            },
            () => {
              if (isScopeEpochCurrent(epoch, pinia)) {
                restoreWorkspaceScopeSnapshot(pinia, snapshot);
              }
            }
          )
          .finally(() => {
            endWorkspaceRouteSync(pinia);
          });
      } else {
        endWorkspaceRouteSync(pinia);
        if (
          isRouteNavigationCancelled(result) &&
          isScopeEpochCurrent(epoch, pinia)
        ) {
          restoreWorkspaceScopeSnapshot(pinia, snapshot);
        }
      }
    } catch {
      endWorkspaceRouteSync(pinia);
      if (isScopeEpochCurrent(epoch, pinia)) {
        restoreWorkspaceScopeSnapshot(pinia, snapshot);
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

function getPiniaRegistry(
  pinia: Pinia
): Map<string, Record<string, unknown>> | undefined {
  return (pinia as Pinia & { _s?: Map<string, Record<string, unknown>> })._s;
}

export function findSubjectSiteInMountedStores(
  pinia: Pinia,
  studyCode: string,
  subjectCode: string
): string {
  if (!studyCode || !subjectCode) return "";
  const reg = getPiniaRegistry(pinia);
  const subjects = (
    (reg?.get("clinicalScope") ?? reg?.get("clinical")) as
      | {
          subjects?: ReadonlyArray<{
            id?: string;
            siteId?: string;
            site_id?: string;
          }>;
        }
      | undefined
  )?.subjects;
  const hit = subjects?.find((s) => s?.id === subjectCode);
  const cSite = normalizeStudyCode(hit?.siteId ?? hit?.site_id);
  if (cSite) return cSite;

  const canvas = reg?.get("studyCanvas") as
    | {
        studyCode?: string;
        knownParticipants?: Record<
          string,
          { subject_id?: string; site_id?: string | null }
        >;
      }
    | undefined;
  if (canvas?.studyCode === studyCode && canvas.knownParticipants) {
    const kSite = normalizeStudyCode(
      Object.values(canvas.knownParticipants).find(
        (p) => p?.subject_id === subjectCode
      )?.site_id
    );
    if (kSite) return kSite;
  }

  if (isDemoBuild() && studyCode === DEMO_STUDY.code) {
    return normalizeStudyCode(
      DEMO_PARTICIPANTS.find((p) => p.subjectCode === subjectCode)?.siteCode
    );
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
  const knownSite = findSubjectSiteInMountedStores(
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
    prevSubjectId?: string;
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
      if (isWorkspaceRouteSyncInFlight(getActivePinia())) {
        return;
      }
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
        prevSubjectId: cleanScopeString(prevSubject),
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
  advanceWorkspaceScopeEpoch(pinia);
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
      scopeStore.activeSubjectId = "";
      scopeStore.activeVisitId = "";
    }
  }

  const clinicalInstance = pinia._s?.get("clinical");
  if (clinicalInstance && !demoDefaults) {
    clinicalInstance.activeStudyId = "";
    clinicalInstance.activeSiteId = "";
    clinicalInstance.activeSubjectId = "";
    clinicalInstance.activeVisitId = "";
  }

  const etmfInstance = pinia._s?.get("etmf");
  if (etmfInstance) {
    etmfInstance.currentStudyId = "";
    etmfInstance.currentSiteId = "";
  }
}

const eqIgnoreCase = (a: string, b: string): boolean =>
  a.toUpperCase() === b.toUpperCase();

function normalizeGrantList(
  primary?: readonly string[],
  secondary?: readonly string[]
): string[] {
  return [...(primary || []), ...(secondary || [])]
    .map(normalizeStudyCode)
    .filter((v) => v && v !== "*");
}

export function intersectWorkspaceScopeWithGrants(
  context: PersonaScopeGrantContext,
  explicitPinia?: Pinia
): { studyId: string; siteId: string; subjectId: string } {
  const pinia = explicitPinia ?? getActivePinia();
  if (!pinia) return { studyId: "", siteId: "", subjectId: "" };

  // Unconditionally advance epoch before mutating stores so in-flight requests from the broader prior persona abort.
  advanceWorkspaceScopeEpoch(pinia);

  const reg = getPiniaRegistry(pinia);
  const clinicalStores = ["clinicalScope", "clinical"]
    .map((id) => reg?.get(id))
    .filter(Boolean) as Array<{
    activeStudyId?: string;
    activeSiteId?: string;
    activeSubjectId?: string;
    activeVisitId?: string;
    $reset?: () => void;
  }>;
  const primaryStore = clinicalStores[0];
  const canvas = reg?.get("studyCanvas") as
    | { studyCode?: string; participantsFilter?: { siteId?: string } }
    | undefined;
  const etmf = reg?.get("etmf") as
    { currentStudyId?: string; currentSiteId?: string } | undefined;
  const existingFlags =
    context.explicitFlagsSnapshot ?? getExplicitWorkspaceScopeFlags(pinia);

  const routeStudy = normalizeStudyCode(context.routeScope?.studyId);
  const canvasStudy = normalizeStudyCode(canvas?.studyCode);
  const bridgedStudy = getExistingBridgedStudyScope(pinia);
  const storeStudy = normalizeStudyCode(
    context.fallbackClinical?.activeStudyId ?? primaryStore?.activeStudyId
  );

  if (!(
    routeStudy ||
    canvasStudy ||
    bridgedStudy ||
    existingFlags?.studyExplicit ||
    (!isDemoBuild() && storeStudy)
  )) {
    const liveFlags = getExplicitWorkspaceScopeFlags(pinia);
    if (liveFlags) {
      liveFlags.studyExplicit = false;
      liveFlags.siteExplicit = false;
    }
    const scopeRef = getPiniaStudyScopeRef(pinia);
    if (scopeRef) scopeRef.value = "";
    clinicalStores.forEach((s) => s.$reset?.());
    if (etmf) etmf.currentStudyId = etmf.currentSiteId = "";
    return { studyId: "", siteId: "", subjectId: "" };
  }

  const allowedStudies = normalizeGrantList(
    context.studyIds,
    context.assignedStudies
  );
  const allowAllStudies =
    Boolean(context.hasAllStudiesScope) || !allowedStudies.length;
  const allowedSites = normalizeGrantList(
    context.siteIds,
    context.assignedSites
  );
  const allowAllSites = !allowedSites.length;

  const prevStudy = routeStudy || storeStudy || canvasStudy || bridgedStudy;
  const canReadStoreSite =
    !isDemoBuild() || Boolean(existingFlags?.siteExplicit);
  const prevSite =
    context.routeScope?.siteId !== undefined
      ? normalizeStudyCode(context.routeScope.siteId)
      : (canReadStoreSite
          ? normalizeStudyCode(
              context.fallbackClinical?.activeSiteId ??
                primaryStore?.activeSiteId
            )
          : "") || normalizeStudyCode(canvas?.participantsFilter?.siteId);
  const prevSubject =
    context.routeScope?.subjectId !== undefined
      ? normalizeStudyCode(context.routeScope.subjectId)
      : canReadStoreSite || Boolean(existingFlags?.studyExplicit)
        ? normalizeStudyCode(
            context.fallbackClinical?.activeSubjectId ??
              primaryStore?.activeSubjectId
          )
        : "";

  const studyId =
    prevStudy &&
    (allowAllStudies || allowedStudies.some((s) => eqIgnoreCase(s, prevStudy)))
      ? prevStudy
      : "";
  const siteId =
    studyId &&
    prevSite &&
    (allowAllSites || allowedSites.some((s) => eqIgnoreCase(s, prevSite)))
      ? prevSite
      : "";

  let subjectId = "";
  if (studyId && prevSubject && !(prevSite && !siteId)) {
    const subjSite = findSubjectSiteInMountedStores(
      pinia,
      studyId,
      prevSubject
    );
    if (
      !subjSite ||
      ((allowAllSites || allowedSites.some((s) => eqIgnoreCase(s, subjSite))) &&
        (!siteId || eqIgnoreCase(siteId, subjSite)))
    ) {
      subjectId = prevSubject;
    }
  }

  const flags = getOrCreateExplicitWorkspaceScopeFlags(pinia);
  flags.studyExplicit = Boolean(studyId);
  flags.siteExplicit = Boolean(siteId);
  const scopeRef = getPiniaStudyScopeRef(pinia);
  if (scopeRef) scopeRef.value = studyId;

  const shouldClearVisit = !subjectId || subjectId !== prevSubject;
  runWithBridgeSyncLock(() => {
    for (const s of clinicalStores) {
      s.activeStudyId = studyId;
      s.activeSiteId = siteId;
      s.activeSubjectId = subjectId;
      if (shouldClearVisit) {
        s.activeVisitId = "";
      }
    }
    if (etmf) {
      etmf.currentStudyId = studyId;
      etmf.currentSiteId = siteId;
    }
  });

  return { studyId, siteId, subjectId };
}

registerSessionCacheClearHandler((context?: PersonaScopeGrantContext) => {
  if (context?.reason === "persona-switch") {
    intersectWorkspaceScopeWithGrants(context);
    return;
  }
  clearSynchronizedWorkspaceScope();
});
registerLogoutCleanup(clearSynchronizedWorkspaceScope);

function readRouteScopeFromQuery(query?: Record<string, unknown> | null): {
  studyId: string;
  siteId: string;
  subjectId: string;
} {
  return {
    studyId:
      cleanScopeString(query?.studyId) ||
      cleanScopeString(query?.study_id) ||
      cleanScopeString(query?.study),
    siteId:
      cleanScopeString(query?.siteId) ||
      cleanScopeString(query?.site_id) ||
      cleanScopeString(query?.site),
    subjectId:
      cleanScopeString(query?.subjectId) ||
      cleanScopeString(query?.subject_id) ||
      cleanScopeString(query?.subject) ||
      cleanScopeString(query?.participant),
  };
}

export function resolveRoleSplitEquivalent(options: {
  pinia?: Pinia;
  route?: {
    name?: unknown;
    path?: string;
    query?: Record<string, unknown>;
  } | null;
  normalizedRoles: string[];
  intersectedScope?: {
    studyId?: string;
    siteId?: string;
    subjectId?: string;
  } | null;
}): string | null {
  const { pinia, route, normalizedRoles, intersectedScope } = options;
  const routeName = String(route?.name || "");
  const routePath = String(route?.path || "");
  const explicitFlags = getExplicitWorkspaceScopeFlags(pinia);
  const demo = isDemoBuild();
  const allowFallbackStudy = !demo || Boolean(explicitFlags?.studyExplicit);
  const allowFallbackSite = !demo || Boolean(explicitFlags?.siteExplicit);
  const fallbackClinical = readInstantiatedClinicalScope();
  const routeScope = readRouteScopeFromQuery(route?.query);
  const scope = {
    studyCode:
      intersectedScope?.studyId ??
      (routeScope.studyId ||
        (allowFallbackStudy ? fallbackClinical?.activeStudyId : "") ||
        ""),
    siteId:
      intersectedScope?.siteId ??
      (routeScope.siteId ||
        (allowFallbackSite ? fallbackClinical?.activeSiteId : "") ||
        ""),
    subjectCode:
      intersectedScope?.subjectId ??
      (routeScope.subjectId ||
        (allowFallbackStudy ? fallbackClinical?.activeSubjectId : "") ||
        ""),
  };
  if (
    routeName === "ctms" ||
    routePath === "/ctms" ||
    routeName === "ssu" ||
    routePath === "/ssu"
  ) {
    const mapped = resolveSiteReadinessPath(normalizedRoles, scope);
    if (mapped && mapped.split("?")[0] !== routePath) {
      const rawTab = cleanScopeString(route?.query?.tab);
      if (rawTab) {
        const separator = mapped.includes("?") ? "&" : "?";
        return `${mapped}${separator}tab=${encodeURIComponent(rawTab)}`;
      }
      return mapped;
    }
  }
  if (
    (routeName === "ecrf" || routePath === "/ecrf") &&
    isScreenAvailable("study") &&
    scope.studyCode
  ) {
    return buildStudiesWorkspacePath(scope);
  }
  return null;
}

export async function reconcileShellRouteAfterPersonaSwitch(options: {
  pinia?: Pinia;
  route?: {
    name?: unknown;
    path?: string;
    query?: Record<string, unknown>;
  } | null;
  router?: {
    replace?: (to: unknown) => Promise<unknown> | unknown;
  } | null;
  normalizedRoles: string[];
  authorized: boolean;
  capturedRouteScope: {
    studyId: string;
    siteId: string;
    subjectId: string;
  };
  intersected: {
    studyId: string;
    siteId: string;
    subjectId: string;
  };
}): Promise<void> {
  const {
    pinia,
    route,
    router,
    normalizedRoles,
    authorized,
    capturedRouteScope,
    intersected,
  } = options;
  if (!authorized) {
    const mapped = resolveRoleSplitEquivalent({
      pinia,
      route,
      normalizedRoles,
      intersectedScope: intersected,
    });
    await router?.replace?.(mapped || "/forbidden");
    return;
  }
  const isCanvasRoute =
    route?.name === "study" ||
    Boolean(route?.path && route.path.startsWith("/studies"));
  if (isCanvasRoute || typeof router?.replace !== "function") return;
  const scopeDropped =
    (capturedRouteScope.studyId &&
      capturedRouteScope.studyId !== intersected.studyId) ||
    (capturedRouteScope.siteId &&
      capturedRouteScope.siteId !== intersected.siteId) ||
    (capturedRouteScope.subjectId &&
      capturedRouteScope.subjectId !== intersected.subjectId);
  if (!scopeDropped) return;
  const nextQuery: Record<string, unknown> = { ...(route?.query || {}) };
  for (const k of [
    "studyId",
    "study_id",
    "study",
    "siteId",
    "site_id",
    "site",
    "subjectId",
    "subject_id",
    "subject",
    "participant",
  ]) {
    delete nextQuery[k];
  }
  if (intersected.studyId) nextQuery.studyId = intersected.studyId;
  if (intersected.siteId) nextQuery.siteId = intersected.siteId;
  if (intersected.subjectId) {
    nextQuery.subjectId = intersected.subjectId;
  } else {
    delete nextQuery.enrollmentId;
  }
  await router.replace({ query: nextQuery });
}

export async function completeShellPersonaSwitch(options: {
  nextPersona: string;
  authStore: {
    studyIds?: readonly string[];
    assignedStudies?: readonly string[];
    hasAllStudiesScope?: boolean;
    siteIds?: readonly string[];
    assignedSites?: readonly string[];
  };
  pinia?: Pinia;
  route?: {
    name?: unknown;
    path?: string;
    params?: Record<string, unknown>;
    query?: Record<string, unknown>;
  } | null;
  router?: {
    replace?: (to: unknown) => Promise<unknown> | unknown;
  } | null;
  normalizedRoles: string[];
  authorized: boolean;
  preQuery?: Record<string, unknown> | null;
  preStudyParam?: string;
  preClinical?: {
    activeStudyId?: string;
    activeSiteId?: string;
    activeSubjectId?: string;
  } | null;
  preFlags?: Partial<ExplicitWorkspaceScopeFlags> | null;
}): Promise<void> {
  const {
    nextPersona,
    authStore,
    pinia,
    route,
    router,
    normalizedRoles,
    authorized,
    preQuery,
    preStudyParam = "",
    preClinical,
    preFlags,
  } = options;
  const capturedRouteScope = readRouteScopeFromQuery(preQuery ?? route?.query);
  const demo = isDemoBuild();
  const allowFallbackStudy = !demo || Boolean(preFlags?.studyExplicit);
  const allowFallbackSite = !demo || Boolean(preFlags?.siteExplicit);
  const hasStandaloneScopeQuery = Boolean(
    capturedRouteScope.studyId ||
    capturedRouteScope.siteId ||
    capturedRouteScope.subjectId
  );
  const intersected = intersectWorkspaceScopeWithGrants(
    {
      reason: "persona-switch",
      personaKey: nextPersona,
      studyIds: authStore.studyIds,
      assignedStudies: authStore.assignedStudies,
      hasAllStudiesScope: authStore.hasAllStudiesScope,
      siteIds: authStore.siteIds,
      assignedSites: authStore.assignedSites,
      fallbackClinical: preClinical,
      explicitFlagsSnapshot: preFlags,
      routeScope: {
        studyId:
          preStudyParam ||
          capturedRouteScope.studyId ||
          (allowFallbackStudy ? preClinical?.activeStudyId : "") ||
          "",
        siteId: hasStandaloneScopeQuery
          ? capturedRouteScope.siteId
          : capturedRouteScope.siteId ||
            (allowFallbackSite ? preClinical?.activeSiteId : "") ||
            "",
        subjectId: hasStandaloneScopeQuery
          ? capturedRouteScope.subjectId
          : capturedRouteScope.subjectId ||
            (allowFallbackStudy ? preClinical?.activeSubjectId : "") ||
            "",
      },
    },
    pinia
  );
  if (!authorized || hasStandaloneScopeQuery) {
    await reconcileShellRouteAfterPersonaSwitch({
      pinia,
      route,
      router,
      normalizedRoles,
      authorized,
      capturedRouteScope,
      intersected,
    });
  }
}
