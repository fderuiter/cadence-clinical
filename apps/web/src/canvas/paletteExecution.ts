import {
  isNavigationFailure,
  type LocationQuery,
  type Router,
} from "vue-router";
import type { KernelZoomStep } from "../api/kernelApi";
import {
  isScreenAvailable,
  listDemoCatalogModules,
} from "../router/availability.js";
import {
  STAFF_PRODUCT_DEFINITIONS,
  buildProductSwitcherItems,
  workspaceDestinationRegistry,
} from "../router/destinationRegistry";
import { isDemoBuild } from "../utils/demoMode.js";
import {
  openEntityPeekDrawer,
  type PeekItem,
} from "../composables/useEntityPeekDrawer";
import { formatNodeRef, parseNodeRef } from "./nodeRef";
import {
  ETMF_ROLES,
  buildDataCollectionPath,
  buildScopedStudyLocation,
  buildScopedWorkflowPath,
  buildStudiesWorkspacePath,
  canAccessDataCollection,
  canAccessKnowledgeHub,
  canAccessSupportHub,
  cleanQueryString,
  hasRequiredRole,
  readInstantiatedClinicalScope,
  resolveActiveWorkspaceScope,
  resolveSiteReadinessPath,
  syncInstantiatedClinicalScope,
  type PaletteTarget,
  type PaletteWorkspaceAction,
  type WorkspacePaletteOption,
  type WorkspaceScopeSnapshot,
} from "./paletteScope";

/**
 * Builds UX-1 compliant, backend-available, role-authorized workflow destinations
 * and workspace controls for the unified global command palette.
 */
export function buildWorkspacePaletteItems(options: {
  isAuthenticated: boolean;
  normalizedRoles: string[];
  availablePersonas?: Array<{ key: string; label: string }>;
  activeStudyCode?: string;
  activeSiteId?: string;
  activeExplicitSiteId?: string;
  activeSubjectCode?: string;
  activeParticipantRef?: string;
  activeEnrollmentId?: string | null;
}): WorkspacePaletteOption[] {
  if (!options.isAuthenticated) return [];
  const roles = options.normalizedRoles || [];
  const items: WorkspacePaletteOption[] = [];
  const includedRoutes = new Set<string>();

  const productItems = buildProductSwitcherItems({
    roles,
    scope: {
      studyCode: options.activeStudyCode,
      siteId: options.activeSiteId,
      subjectCode: options.activeSubjectCode,
      participantRef: options.activeParticipantRef,
    },
    activeProduct: "core",
    registry: workspaceDestinationRegistry,
  });
  for (const productItem of productItems) {
    const def = STAFF_PRODUCT_DEFINITIONS.find(
      (entry) => entry.id === productItem.product
    );
    items.push({
      key: `product:${productItem.product}`,
      group: "Products",
      label: productItem.label,
      detail: def?.description || `Switch to ${productItem.label}`,
      target: { routePath: productItem.to },
    });
  }

  if (isScreenAvailable("study")) {
    includedRoutes.add("study");
    const studyPath = buildStudiesWorkspacePath({
      studyCode: options.activeStudyCode,
      siteId: options.activeSiteId,
      subjectCode: options.activeSubjectCode,
      participantRef: options.activeParticipantRef,
    });
    items.push({
      key: "workspace:studies",
      group: "Workspace",
      label: "Studies",
      detail: "Open a study and navigate its lifecycle",
      target: { routePath: studyPath },
    });
  }

  if (canAccessDataCollection(roles)) {
    includedRoutes.add("ecrf");
    items.push({
      key: "workspace:data-collection",
      group: "Workspace",
      label: "Data collection",
      detail: "Clinical casebooks, forms, and discrepancy review",
      target: {
        routePath: buildDataCollectionPath({
          studyCode: options.activeStudyCode,
          siteId:
            options.activeExplicitSiteId !== undefined
              ? options.activeExplicitSiteId
              : options.activeSiteId,
          participantRef: options.activeParticipantRef,
          subjectCode: options.activeSubjectCode,
          enrollmentId: options.activeEnrollmentId,
        }),
      },
    });
  }

  const siteReadinessPath = resolveSiteReadinessPath(roles, {
    studyCode: options.activeStudyCode,
    siteId: options.activeSiteId,
    subjectCode: options.activeSubjectCode,
  });
  if (siteReadinessPath) {
    if (siteReadinessPath.startsWith("/ctms")) {
      includedRoutes.add("ctms");
    } else if (siteReadinessPath.startsWith("/ssu")) {
      includedRoutes.add("ssu");
    }
    items.push({
      key: "workspace:site-readiness",
      group: "Workspace",
      label: "Site readiness",
      detail: "Site activation, milestones, and readiness workflows",
      target: { routePath: siteReadinessPath },
    });
  }

  if (isScreenAvailable("etmf") && hasRequiredRole(roles, ETMF_ROLES)) {
    includedRoutes.add("etmf");
    items.push({
      key: "workspace:trial-documents",
      group: "Workspace",
      label: "Trial documents",
      detail: "Study binder, document classification, and clinical review",
      target: {
        routePath: buildScopedWorkflowPath("/etmf", {
          studyCode: options.activeStudyCode,
          siteId: options.activeSiteId,
          subjectCode: options.activeSubjectCode,
        }),
      },
    });
  }

  if (isScreenAvailable("training")) {
    includedRoutes.add("training");
    items.push({
      key: "workspace:training",
      group: "Workspace",
      label: "Study training",
      detail: "Protocol curricula, staff assignments, and delegation sign-off",
      target: {
        routePath: buildScopedWorkflowPath("/training", {
          studyCode: options.activeStudyCode,
          siteId: options.activeSiteId,
          subjectCode: options.activeSubjectCode,
        }),
      },
    });
  }

  if (canAccessSupportHub(roles)) {
    includedRoutes.add("tickets");
    items.push({
      key: "workspace:support",
      group: "Workspace",
      label: "Support tickets",
      detail: "Operational issues, deviations, and resolution sign-off",
      target: {
        routePath: buildScopedWorkflowPath("/tickets", {
          studyCode: options.activeStudyCode,
          siteId: options.activeSiteId,
          subjectCode: options.activeSubjectCode,
        }),
      },
    });
  }

  if (canAccessKnowledgeHub(roles)) {
    includedRoutes.add("knowledge");
    items.push({
      key: "workspace:knowledge",
      group: "Workspace",
      label: "Knowledge & procedures",
      detail: "Published standard operating procedures and version history",
      target: {
        routePath: buildScopedWorkflowPath("/knowledge", {
          studyCode: options.activeStudyCode,
          siteId: options.activeSiteId,
          subjectCode: options.activeSubjectCode,
        }),
      },
    });
  }

  if (isScreenAvailable("overview")) {
    includedRoutes.add("overview");
    items.push({
      key: "workspace:orientation",
      group: "Workspace",
      label: "Orientation",
      detail: "Role-tailored workspace orientation and setup",
      target: {
        routePath: buildScopedWorkflowPath("/overview", {
          studyCode: options.activeStudyCode,
          siteId: options.activeSiteId,
          subjectCode: options.activeSubjectCode,
        }),
      },
    });
  }

  if (isDemoBuild()) {
    for (const mod of listDemoCatalogModules()) {
      if (includedRoutes.has(mod.routeName)) continue;
      if (!isScreenAvailable(mod.routeName)) continue;
      if (
        mod.requiresRole.length > 0 &&
        !hasRequiredRole(roles, mod.requiresRole)
      ) {
        continue;
      }
      const routePath = buildScopedWorkflowPath(mod.defaultPath, {
        studyCode: options.activeStudyCode,
        siteId: options.activeSiteId,
        subjectCode: options.activeSubjectCode,
      });
      items.push({
        key: `preview:${mod.routeName}`,
        group: "Preview",
        label: mod.title,
        detail: `${mod.family} · ${mod.summary}`,
        target: { routePath },
      });
    }
  }

  items.push(
    {
      key: "action:open-help",
      group: "Action",
      label: "Open contextual help",
      detail: "View regulatory and standard operating procedure guidance",
      target: { action: { kind: "open-help" } },
    },
    {
      key: "action:open-checklist",
      group: "Action",
      label: "Open setup checklist",
      detail: "Review opt-in workspace setup tasks",
      target: { action: { kind: "open-checklist" } },
    },
    {
      key: "action:start-tour",
      group: "Action",
      label: "Start guided tour",
      detail: "Launch opt-in interactive workspace tour",
      target: { action: { kind: "start-tour" } },
    }
  );

  for (const persona of options.availablePersonas || []) {
    const cleanLabel = persona.label.replace(/^[^\w\s]+\s*/, "").trim();
    items.push({
      key: `action:persona:${persona.key}`,
      group: "Action",
      label: `Switch view: ${cleanLabel}`,
      detail: "Adjust workspace orientation and help emphasis",
      target: {
        action: { kind: "switch-persona", personaKey: persona.key },
      },
    });
  }

  return items;
}

function unpinNodeRefString(raw: string | null | undefined): string {
  const clean = cleanQueryString(raw);
  if (!clean) return "";
  const parsed = parseNodeRef(clean);
  if (parsed) {
    return formatNodeRef({ kind: parsed.kind, id: parsed.id });
  }
  return clean.split("@")[0]?.trim() || "";
}

async function tryFetchZoomPath(
  nodeRef: string | undefined
): Promise<KernelZoomStep[] | null> {
  const clean = cleanQueryString(nodeRef);
  if (!clean) {
    return null;
  }
  try {
    const { kernelApi } = await import("../api/kernelApi");
    if (typeof kernelApi.getZoomPath !== "function") {
      return null;
    }
    const steps = await kernelApi.getZoomPath(clean);
    return Array.isArray(steps) ? steps : null;
  } catch {
    return null;
  }
}

function syncWorkspaceStoresNonBlocking(options: {
  studyId: string;
  siteId: string;
}): void {
  const current = readInstantiatedClinicalScope();
  syncInstantiatedClinicalScope({
    activeStudyId: options.studyId,
    activeSiteId: options.siteId,
    activeSubjectId:
      current?.activeStudyId === options.studyId
        ? (current?.activeSubjectId ?? "")
        : "",
  });
  void import("../stores/workspaceScope").then(({ syncWorkspaceScope }) => {
    syncWorkspaceScope(options);
  });
}

export async function executePaletteTarget(
  target: PaletteTarget,
  context: {
    router: Router;
    currentRouteName?: string | symbol | null;
    currentQuery?: LocationQuery;
    activeStudyCode?: string;
    workspaceScope?: Partial<WorkspaceScopeSnapshot> | null;
    triggerEl?: HTMLElement | null;
    onAction?: (action: PaletteWorkspaceAction) => void;
    onFocusInspector?: (nodeRef?: string | null) => void | Promise<void>;
    onPeekEntity?: (item: PeekItem) => void;
  }
): Promise<void> {
  if (target.action) {
    context.onAction?.(target.action);
    return;
  }
  if (target.routePath) {
    await context.router.push(target.routePath);
    return;
  }
  const priorStudyCode = cleanQueryString(
    context.workspaceScope?.studyCode ?? context.activeStudyCode
  );
  const effectiveScope: Partial<WorkspaceScopeSnapshot> =
    context.workspaceScope ??
    resolveActiveWorkspaceScope(
      {
        params:
          context.currentRouteName === "study" && priorStudyCode
            ? { studyCode: priorStudyCode }
            : {},
        query: context.currentQuery,
      },
      null
    );

  const openPeek = context.onPeekEntity ?? openEntityPeekDrawer;
  const peekableKinds = new Set([
    "enrollment",
    "participant",
    "site",
    "study_site",
    "protocol_version",
  ]);
  const inferredKind =
    cleanQueryString(target.nodeKind) ||
    parseNodeRef(cleanQueryString(target.nodeRef))?.kind ||
    (target.participant ? "enrollment" : "");
  const peekNodeRef =
    cleanQueryString(target.nodeRef) ||
    cleanQueryString(target.participant?.enrollment_ref) ||
    (target.participant?.id ? `enrollment:${target.participant.id}` : "");

  if (
    !target.directNavigate &&
    peekNodeRef &&
    !peekNodeRef.startsWith("masked:") &&
    peekableKinds.has(inferredKind)
  ) {
    openPeek({
      nodeRef: peekNodeRef,
      label:
        cleanQueryString(target.nodeLabel) ||
        cleanQueryString(target.nodeCode) ||
        cleanQueryString(target.participant?.subject_id) ||
        undefined,
      studyCode:
        cleanQueryString(target.studyCode) ||
        cleanQueryString(target.participant?.study_id) ||
        priorStudyCode ||
        undefined,
      triggerEl: context.triggerEl ?? null,
    });
    return;
  }

  if (
    target.nodeRef &&
    (!target.participant ||
      parseNodeRef(unpinNodeRefString(target.nodeRef))?.kind !== "participant")
  ) {
    const steps = await tryFetchZoomPath(target.nodeRef);
    const stepOf = (level: string) =>
      steps?.find((step) => step.level === level && !step.mask);
    const zoomStudyCode = cleanQueryString(stepOf("study")?.label);
    const zoomSiteCode = cleanQueryString(stepOf("study_site")?.label);
    const zoomDirectorySiteCode = cleanQueryString(stepOf("site")?.label);
    const zoomEnrollmentStep = stepOf("enrollment");
    const zoomEnrollmentRef = unpinNodeRefString(zoomEnrollmentStep?.ref);
    const zoomSubjectCode = cleanQueryString(zoomEnrollmentStep?.label);
    const zoomCollectionRef = unpinNodeRefString(
      stepOf("collection_instance")?.ref
    );
    const zoomObservationRef = unpinNodeRefString(stepOf("observation")?.ref);
    const unpinnedTargetRef = unpinNodeRefString(target.nodeRef);
    const kind =
      cleanQueryString(target.nodeKind) ||
      parseNodeRef(unpinnedTargetRef)?.kind ||
      "";

    const resolvedStudy =
      zoomStudyCode || cleanQueryString(target.studyCode) || priorStudyCode;
    const resolvedSite =
      zoomSiteCode ||
      cleanQueryString(target.site) ||
      (kind === "site" || kind === "study_site"
        ? zoomDirectorySiteCode || cleanQueryString(target.nodeCode)
        : "");

    const pushScopedStudy = async (
      study: string,
      site: string,
      query: Record<string, string>,
      inspectorRef?: string | null
    ) => {
      const failure = await context.router.push({
        name: "study",
        params: { studyCode: study },
        query,
      });
      if (isNavigationFailure(failure)) {
        return;
      }
      syncWorkspaceStoresNonBlocking({ studyId: study, siteId: site });
      if (inspectorRef !== undefined) {
        await context.onFocusInspector?.(inspectorRef);
      }
    };

    if (kind === "study") {
      const studyTarget =
        zoomStudyCode ||
        cleanQueryString(target.studyCode) ||
        cleanQueryString(target.nodeCode);
      if (studyTarget) {
        await pushScopedStudy(studyTarget, "", {});
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (kind === "study_site" || kind === "site") {
      if (resolvedStudy) {
        const query: Record<string, string> =
          kind === "study_site"
            ? { stage: "start", section: "site-activation" }
            : { stage: "conduct", section: "sites" };
        if (resolvedSite) query.site = resolvedSite;
        if (unpinnedTargetRef) query.node = unpinnedTargetRef;
        await pushScopedStudy(
          resolvedStudy,
          resolvedSite,
          query,
          unpinnedTargetRef || null
        );
      } else {
        await context.router.push({
          name: "study",
          query: resolvedSite ? { site: resolvedSite } : {},
        });
      }
      return;
    }

    if (kind === "enrollment") {
      if (resolvedStudy) {
        const participantParam = zoomEnrollmentRef || unpinnedTargetRef;
        const query: Record<string, string> = { stage: "conduct" };
        if (resolvedSite) query.site = resolvedSite;
        if (participantParam) query.participant = participantParam;
        await pushScopedStudy(
          resolvedStudy,
          resolvedSite,
          query,
          participantParam || null
        );
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (kind === "collection_instance") {
      if (resolvedStudy) {
        const formParam = unpinnedTargetRef || zoomCollectionRef;
        const query: Record<string, string> = { stage: "conduct" };
        if (resolvedSite) query.site = resolvedSite;
        if (zoomEnrollmentRef) query.participant = zoomEnrollmentRef;
        if (formParam) query.form = formParam;
        await pushScopedStudy(resolvedStudy, resolvedSite, query);
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (kind === "observation") {
      if (resolvedStudy) {
        const obsParam = unpinnedTargetRef || zoomObservationRef;
        const query: Record<string, string> = { stage: "conduct" };
        if (resolvedSite) query.site = resolvedSite;
        if (zoomEnrollmentRef) query.participant = zoomEnrollmentRef;
        if (zoomCollectionRef) query.form = zoomCollectionRef;
        if (obsParam) query.observation = obsParam;
        await pushScopedStudy(resolvedStudy, resolvedSite, query);
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (kind === "form_query") {
      if (resolvedStudy) {
        const query: Record<string, string> = {
          stage: "data",
          section: "queries",
        };
        if (resolvedSite) query.site = resolvedSite;
        if (zoomSubjectCode) query.subject = zoomSubjectCode;
        if (unpinnedTargetRef) query.node = unpinnedTargetRef;
        await pushScopedStudy(
          resolvedStudy,
          resolvedSite,
          query,
          unpinnedTargetRef || null
        );
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (kind === "validation_finding") {
      if (resolvedStudy) {
        const query: Record<string, string> = {
          stage: "data",
          section: "validation",
        };
        if (resolvedSite) query.site = resolvedSite;
        if (unpinnedTargetRef) query.node = unpinnedTargetRef;
        await pushScopedStudy(
          resolvedStudy,
          resolvedSite,
          query,
          unpinnedTargetRef || null
        );
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (kind === "proposal") {
      if (resolvedStudy) {
        const query: Record<string, string> = {};
        if (resolvedSite) query.site = resolvedSite;
        if (unpinnedTargetRef) query.proposal = unpinnedTargetRef;
        await pushScopedStudy(resolvedStudy, resolvedSite, query);
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (kind === "protocol_version") {
      if (resolvedStudy) {
        const query: Record<string, string> = {
          stage: "design",
          section: "protocol-versions",
        };
        if (unpinnedTargetRef) query.node = unpinnedTargetRef;
        await pushScopedStudy(
          resolvedStudy,
          "",
          query,
          unpinnedTargetRef || null
        );
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (kind === "artifact") {
      if (resolvedStudy) {
        const query: Record<string, string> = {
          stage: "start",
          section: "documents",
        };
        if (resolvedSite) query.site = resolvedSite;
        if (unpinnedTargetRef) query.node = unpinnedTargetRef;
        await pushScopedStudy(
          resolvedStudy,
          resolvedSite,
          query,
          unpinnedTargetRef || null
        );
      } else if (isScreenAvailable("etmf")) {
        await context.router.push("/etmf");
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (kind === "qualification") {
      if (resolvedStudy) {
        const query: Record<string, string> = {
          stage: "start",
          section: "training",
        };
        if (unpinnedTargetRef) query.node = unpinnedTargetRef;
        await pushScopedStudy(
          resolvedStudy,
          "",
          query,
          unpinnedTargetRef || null
        );
      } else if (isScreenAvailable("training")) {
        await context.router.push("/training");
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (
      kind === "concept" ||
      kind === "code_system" ||
      kind === "code_system_version" ||
      kind === "standard_version" ||
      kind === "library_item"
    ) {
      if (resolvedStudy && context.currentRouteName === "study") {
        const query: Record<string, string> = {};
        if (unpinnedTargetRef) query.node = unpinnedTargetRef;
        await pushScopedStudy(
          resolvedStudy,
          resolvedSite,
          query,
          unpinnedTargetRef || null
        );
      } else if (isScreenAvailable("knowledge")) {
        await context.router.push(
          buildScopedWorkflowPath(
            "/knowledge",
            resolvedStudy ? { studyCode: resolvedStudy } : {}
          )
        );
      } else if (resolvedStudy) {
        const query: Record<string, string> = {};
        if (unpinnedTargetRef) query.node = unpinnedTargetRef;
        await pushScopedStudy(
          resolvedStudy,
          resolvedSite,
          query,
          unpinnedTargetRef || null
        );
      } else {
        await context.router.push({ name: "study" });
      }
      return;
    }

    if (resolvedStudy) {
      const query: Record<string, string> = {};
      if (resolvedSite) query.site = resolvedSite;
      if (unpinnedTargetRef) query.node = unpinnedTargetRef;
      await pushScopedStudy(
        resolvedStudy,
        resolvedSite,
        query,
        unpinnedTargetRef || null
      );
      return;
    }
  }

  const studyCode = cleanQueryString(target.studyCode) || priorStudyCode;
  if (!studyCode) {
    await context.router.push({ name: "study" });
    return;
  }
  const isCrossStudy = Boolean(priorStudyCode && studyCode !== priorStudyCode);
  const onStudyRoute = context.currentRouteName === "study";
  const previousScope = readInstantiatedClinicalScope();
  if (isCrossStudy && onStudyRoute) {
    syncInstantiatedClinicalScope({
      activeStudyId: studyCode,
      activeSiteId: "",
      activeSubjectId: "",
    });
  }
  const restorePreviousScope = () => {
    if (previousScope) {
      syncInstantiatedClinicalScope({
        activeStudyId: previousScope.activeStudyId ?? "",
        activeSiteId: previousScope.activeSiteId ?? "",
        activeSubjectId: previousScope.activeSubjectId ?? "",
      });
    }
  };
  if (target.ask) {
    const baseQuery =
      !isCrossStudy && onStudyRoute && context.currentQuery
        ? { ...context.currentQuery }
        : {};
    const failure = await context.router.push({
      name: "study",
      params: { studyCode },
      query: { ...baseQuery, ask: target.ask },
    });
    if (isNavigationFailure(failure)) {
      if (onStudyRoute) restorePreviousScope();
      return;
    }
    if (isCrossStudy && !onStudyRoute) {
      syncInstantiatedClinicalScope({
        activeStudyId: studyCode,
        activeSiteId: "",
        activeSubjectId: "",
      });
    }
    await context.onFocusInspector?.(null);
    return;
  }

  let resolvedParticipantTarget = target.participant ?? null;
  if (
    resolvedParticipantTarget?.enrollment_ref &&
    !resolvedParticipantTarget.site_id
  ) {
    const steps = await tryFetchZoomPath(
      resolvedParticipantTarget.enrollment_ref
    );
    const zoomSite = cleanQueryString(
      steps?.find((s) => s.level === "study_site" && !s.mask)?.label
    );
    if (zoomSite) {
      resolvedParticipantTarget = {
        ...resolvedParticipantTarget,
        site_id: zoomSite,
      };
    }
  }

  const scopedWithStudy: Partial<WorkspaceScopeSnapshot> = {
    ...effectiveScope,
    studyCode: priorStudyCode || effectiveScope.studyCode || "",
  };
  const location = buildScopedStudyLocation(
    studyCode,
    {
      stage: target.stage,
      section: target.section,
      site: target.site,
      participant: target.participantRef,
      subject: target.subject,
      form: target.form,
      observation: target.observation,
      proposal: target.proposal,
      targetParticipant: resolvedParticipantTarget,
    },
    scopedWithStudy
  );
  const applyTargetScope = () => {
    if (
      resolvedParticipantTarget ||
      target.site !== undefined ||
      target.participantRef !== undefined
    ) {
      syncWorkspaceStoresNonBlocking({
        studyId: studyCode,
        siteId: location.query.site ?? "",
      });
    } else if (isCrossStudy) {
      syncInstantiatedClinicalScope({
        activeStudyId: studyCode,
        activeSiteId: "",
        activeSubjectId: "",
      });
    } else if (location.query.site !== undefined) {
      syncInstantiatedClinicalScope({
        activeStudyId: studyCode,
        activeSiteId: location.query.site,
        activeSubjectId: previousScope?.activeSubjectId ?? "",
      });
    }
  };
  if (onStudyRoute) {
    applyTargetScope();
  }
  const failure = await context.router.push(location);
  if (isNavigationFailure(failure)) {
    if (onStudyRoute) {
      restorePreviousScope();
    }
    return;
  }
  if (!onStudyRoute) {
    applyTargetScope();
  }
  if (resolvedParticipantTarget || target.participantRef) {
    await context.onFocusInspector?.(
      location.query.participant ?? location.query.node ?? null
    );
  }
}
