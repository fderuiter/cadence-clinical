import { DEMO_PARTICIPANTS, DEMO_STUDY } from "demo-fixtures";
import { ref, watch, type Ref } from "vue";
import {
  getActivePinia,
  setActivePinia,
  type Pinia,
  type StoreGeneric,
} from "pinia";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";
import { isDemoBuild } from "../utils/demoMode.js";

export interface ExplicitWorkspaceScopeFlags {
  studyExplicit: boolean;
  siteExplicit: boolean;
}

export interface PersonaScopeGrantContext {
  reason?: string;
  personaKey?: string | null;
  studyIds?: readonly string[];
  assignedStudies?: readonly string[];
  hasAllStudiesScope?: boolean;
  siteIds?: readonly string[];
  assignedSites?: readonly string[];
  routeScope?: {
    studyId?: string | null;
    siteId?: string | null;
    subjectId?: string | null;
  } | null;
}

const scopeByPinia = new WeakMap<Pinia, Ref<string>>();
const explicitScopeByPinia = new WeakMap<Pinia, ExplicitWorkspaceScopeFlags>();
const installedPinias = new WeakSet<Pinia>();
const watchedStores = new WeakSet<object>();
let syncing = false;

export function getExplicitWorkspaceScopeFlags(
  pinia?: Pinia
): ExplicitWorkspaceScopeFlags | undefined {
  return pinia ? explicitScopeByPinia.get(pinia) : undefined;
}

export function getOrCreateExplicitWorkspaceScopeFlags(
  pinia: Pinia
): ExplicitWorkspaceScopeFlags {
  let flags = explicitScopeByPinia.get(pinia);
  if (!flags) {
    flags = { studyExplicit: false, siteExplicit: false };
    explicitScopeByPinia.set(pinia, flags);
  }
  return flags;
}

export function normalizeStudyCode(value: unknown): string {
  const item = Array.isArray(value) ? value[0] : value;
  return typeof item === "string" ? item.trim() : "";
}

function getRegistry(pinia: Pinia): Map<string, StoreGeneric> | undefined {
  return (pinia as unknown as { _s?: Map<string, StoreGeneric> })._s;
}

export function getPiniaStudyScopeRef(
  pinia: Pinia | undefined = getActivePinia()
): Ref<string> | null {
  if (!pinia) return null;
  let scopeRef = scopeByPinia.get(pinia);
  if (!scopeRef) {
    scopeRef = ref("");
    scopeByPinia.set(pinia, scopeRef);
  }
  return scopeRef;
}

const STORE_PROP_BY_ID: Record<string, string> = {
  studyCanvas: "studyCode",
  clinicalScope: "activeStudyId",
  clinical: "activeStudyId",
  etmf: "currentStudyId",
};

function attachWatcher(pinia: Pinia, store: StoreGeneric): void {
  const prop =
    store && typeof store === "object" && STORE_PROP_BY_ID[store.$id];
  if (!prop || watchedStores.has(store)) return;
  watchedStores.add(store);

  const read = () =>
    normalizeStudyCode((store as Record<string, unknown>)[prop]);
  const scopeRef = getPiniaStudyScopeRef(pinia);
  const initial = read();
  if (scopeRef && !scopeRef.value && initial) {
    // Only seed bridged study scope from clinicalScope/clinical when not a passive demo seed default
    const isClinicalStore =
      store.$id === "clinicalScope" || store.$id === "clinical";
    const flags = explicitScopeByPinia.get(pinia);
    if (!isClinicalStore || !isDemoBuild() || flags?.studyExplicit) {
      scopeRef.value = initial;
    }
  }
  watch(read, (code) => {
    if (code) syncActiveStudyScope(code, pinia);
  });
}

export function ensureStudyScopeBridge(
  pinia: Pinia | undefined = getActivePinia()
): Ref<string> | null {
  if (!pinia) return null;
  const scopeRef = getPiniaStudyScopeRef(pinia);
  if (!installedPinias.has(pinia)) {
    installedPinias.add(pinia);
    pinia.use(({ store }) => attachWatcher(pinia, store));
  }
  getRegistry(pinia)?.forEach((store) => attachWatcher(pinia, store));
  return scopeRef;
}

export function getSyncedStudyScope(
  pinia: Pinia | undefined = getActivePinia()
): string {
  return normalizeStudyCode(ensureStudyScopeBridge(pinia)?.value);
}

function applyScopeToStores(
  pinia: Pinia,
  code: string,
  forceClear = false
): void {
  const prevPinia = getActivePinia();
  syncing = true;
  try {
    const registry = getRegistry(pinia);
    const canvas = registry?.get("studyCanvas") as
      { studyCode?: string; openStudy?: (next: string) => void } | undefined;
    if (canvas && (forceClear || canvas.studyCode !== code)) {
      if (typeof canvas.openStudy === "function") {
        canvas.openStudy(code);
      } else {
        canvas.studyCode = code;
      }
    }
    for (const [id, prop] of [
      ["clinicalScope", "activeStudyId"],
      ["clinical", "activeStudyId"],
      ["etmf", "currentStudyId"],
    ] as const) {
      const store = registry?.get(id) as Record<string, unknown> | undefined;
      if (!store) continue;
      const previousStudy = normalizeStudyCode(store[prop]);
      const switchingFromAnotherStudy = Boolean(
        previousStudy && previousStudy !== code
      );
      if (forceClear || previousStudy !== code) {
        store[prop] = code;
      }
      if (forceClear || switchingFromAnotherStudy) {
        if (id === "clinicalScope" || id === "clinical") {
          store.activeSiteId = "";
          store.activeSubjectId = "";
        } else if (id === "etmf") {
          store.currentSiteId = "";
        }
      }
    }
  } finally {
    syncing = false;
    if (prevPinia && getActivePinia() !== prevPinia) {
      setActivePinia(prevPinia);
    }
  }
}

export function syncActiveStudyScope(
  rawStudyCode: unknown,
  explicitPinia?: Pinia
): string {
  const code = normalizeStudyCode(rawStudyCode);
  const pinia = explicitPinia ?? getActivePinia();
  if (!code || !pinia) return code;
  const scopeRef = ensureStudyScopeBridge(pinia);
  if (scopeRef) scopeRef.value = code;
  if (!syncing) applyScopeToStores(pinia, code);
  return code;
}

export function clearActiveStudyScope(): void {
  const pinia = getActivePinia();
  if (!pinia || syncing) return;
  const scopeRef = getPiniaStudyScopeRef(pinia);
  if (scopeRef) scopeRef.value = "";
  applyScopeToStores(pinia, "", true);
}

function findSubjectSiteInMountedStores(
  pinia: Pinia,
  studyCode: string,
  subjectCode: string
): string {
  if (!studyCode || !subjectCode) return "";
  const reg = getRegistry(pinia);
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
  context: PersonaScopeGrantContext
): { studyId: string; siteId: string; subjectId: string } {
  const pinia = getActivePinia();
  if (!pinia) return { studyId: "", siteId: "", subjectId: "" };

  const reg = getRegistry(pinia);
  const clinicalStores = ["clinicalScope", "clinical"]
    .map((id) => reg?.get(id))
    .filter(Boolean) as Array<{
    activeStudyId?: string;
    activeSiteId?: string;
    activeSubjectId?: string;
    $reset?: () => void;
  }>;
  const primaryStore = clinicalStores[0];
  const canvas = reg?.get("studyCanvas") as
    | { studyCode?: string; participantsFilter?: { siteId?: string } }
    | undefined;
  const etmf = reg?.get("etmf") as
    { currentStudyId?: string; currentSiteId?: string } | undefined;
  const existingFlags = explicitScopeByPinia.get(pinia);

  const routeStudy = normalizeStudyCode(context.routeScope?.studyId);
  const canvasStudy = normalizeStudyCode(canvas?.studyCode);
  const bridgedStudy = normalizeStudyCode(scopeByPinia.get(pinia)?.value);
  const storeStudy = normalizeStudyCode(primaryStore?.activeStudyId);

  if (!(
    routeStudy ||
    canvasStudy ||
    bridgedStudy ||
    existingFlags?.studyExplicit ||
    (!isDemoBuild() && storeStudy)
  )) {
    if (existingFlags) {
      existingFlags.studyExplicit = false;
      existingFlags.siteExplicit = false;
    }
    const scopeRef = scopeByPinia.get(pinia);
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
          ? normalizeStudyCode(primaryStore?.activeSiteId)
          : "") || normalizeStudyCode(canvas?.participantsFilter?.siteId);
  const prevSubject =
    context.routeScope?.subjectId !== undefined
      ? normalizeStudyCode(context.routeScope.subjectId)
      : canReadStoreSite || Boolean(existingFlags?.studyExplicit)
        ? normalizeStudyCode(primaryStore?.activeSubjectId)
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

  syncing = true;
  try {
    for (const s of clinicalStores) {
      s.activeStudyId = studyId;
      s.activeSiteId = siteId;
      s.activeSubjectId = subjectId;
    }
    if (etmf) {
      etmf.currentStudyId = studyId;
      etmf.currentSiteId = siteId;
    }
  } finally {
    syncing = false;
  }

  return { studyId, siteId, subjectId };
}

registerSessionCacheClearHandler((context?: PersonaScopeGrantContext) => {
  if (context?.reason === "persona-switch") {
    intersectWorkspaceScopeWithGrants(context);
    return;
  }
  clearActiveStudyScope();
});
registerLogoutCleanup(clearActiveStudyScope);
