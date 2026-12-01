import { getCurrentInstance } from "vue";
import type { RouteLocationRaw } from "vue-router";
import type { KernelLockBlocker, KernelLockReadiness } from "../api/kernelApi";
import {
  collectionInstanceRef,
  formatNodeRef,
  observationNodeRef,
  parseNodeRef,
} from "./nodeRef";
import { seedNodeSummary } from "./nodeResolver";
import {
  buildScopedStudyLocation,
  type WorkspaceScopeSnapshot,
} from "./palette";
import {
  formatLockBlockerFallbackTitle,
  normalizeLockBlockerKind,
  toReadinessCount,
} from "../composables/useSignedKernelLock";

export interface LockBlockerChipDescriptor {
  key: string;
  ref: string;
  fallback?: string;
}

export function getLockBlockerChips(
  blocker: Partial<KernelLockBlocker>
): LockBlockerChipDescriptor[] {
  const chips: LockBlockerChipDescriptor[] = [];
  if (blocker.target_ref) {
    chips.push({
      key: `t-${blocker.target_ref}`,
      ref: blocker.target_ref,
      fallback: formatLockBlockerFallbackTitle(blocker),
    });
  }
  if (blocker.query_ref && blocker.query_ref !== blocker.target_ref) {
    chips.push({
      key: `q-${blocker.query_ref}`,
      ref: blocker.query_ref,
      fallback: blocker.query_text ?? undefined,
    });
  }
  if (blocker.finding_ref && blocker.finding_ref !== blocker.target_ref) {
    chips.push({
      key: `f-${blocker.finding_ref}`,
      ref: blocker.finding_ref,
      fallback: blocker.rule_id ?? undefined,
    });
  }
  return chips;
}

export function seedLockBlockerNodeSummaries(
  items: ReadonlyArray<Partial<KernelLockBlocker>>
): void {
  for (const blocker of items) {
    if (!blocker || blocker.masked) continue;
    if (blocker.target_ref) {
      const targetKind = (
        blocker.target_kind ||
        blocker.target_ref.split(":", 1)[0] ||
        ""
      )
        .trim()
        .toLowerCase();
      if (targetKind === "enrollment") {
        seedNodeSummary(blocker.target_ref, {
          kind: "enrollment",
          code: blocker.subject_code ?? null,
        });
      } else if (targetKind === "collection_instance") {
        seedNodeSummary(blocker.target_ref, {
          kind: "collection_instance",
          code: blocker.collection_spec_id ?? null,
          title:
            blocker.collection_title ??
            formatLockBlockerFallbackTitle(blocker) ??
            null,
        });
      } else if (targetKind === "observation") {
        seedNodeSummary(blocker.target_ref, {
          kind: "observation",
          code: blocker.item_id ?? null,
          title:
            blocker.item_label ??
            blocker.collection_title ??
            formatLockBlockerFallbackTitle(blocker) ??
            null,
        });
      } else {
        seedNodeSummary(blocker.target_ref, {
          code: blocker.subject_code ?? null,
          title: formatLockBlockerFallbackTitle(blocker) ?? null,
        });
      }
    }
    if (blocker.query_ref && blocker.query_ref !== blocker.target_ref) {
      seedNodeSummary(blocker.query_ref, {
        title: blocker.query_text ?? blocker.item_label ?? "Open query",
      });
    }
    if (blocker.finding_ref && blocker.finding_ref !== blocker.target_ref) {
      seedNodeSummary(blocker.finding_ref, {
        code: blocker.rule_id ?? null,
        title: blocker.item_label ?? blocker.collection_title ?? null,
      });
    }
  }
}

export type LockBlockerRoleFilter = "all" | "monitor" | "medical" | "site";

export interface LockBlockerRoleFilterOption {
  id: LockBlockerRoleFilter;
  label: string;
}

export const LOCK_BLOCKER_ROLE_FILTERS: readonly LockBlockerRoleFilterOption[] =
  [
    { id: "all", label: "All blockers" },
    { id: "monitor", label: "Monitor SDV" },
    { id: "medical", label: "Medical review" },
    { id: "site", label: "Site coordinator / PI" },
  ];

export function countLockBlockersForRoleFilter(
  blockers: ReadonlyArray<Partial<KernelLockBlocker>>,
  filter: LockBlockerRoleFilter
): number {
  if (filter === "all") return blockers.length;
  return blockers.filter((b) => matchesLockBlockerRoleFilter(b, filter)).length;
}

export function estimateLockBlockerRoleFilterCount(
  readiness: Partial<KernelLockReadiness> | null | undefined,
  blockers: ReadonlyArray<Partial<KernelLockBlocker>>,
  totalCount: number,
  filter: LockBlockerRoleFilter
): number {
  if (filter === "all") {
    return Math.max(totalCount, blockers.length);
  }
  if (blockers.length > 0 && blockers.length >= totalCount) {
    return countLockBlockersForRoleFilter(blockers, filter);
  }
  if (!readiness) {
    return countLockBlockersForRoleFilter(blockers, filter);
  }
  if (filter === "monitor") {
    return Math.max(
      countLockBlockersForRoleFilter(blockers, filter),
      toReadinessCount(readiness.unverified_value_count) +
        toReadinessCount(readiness.open_error_finding_count)
    );
  }
  if (filter === "medical") {
    return Math.max(
      countLockBlockersForRoleFilter(blockers, filter),
      toReadinessCount(readiness.unreviewed_value_count)
    );
  }
  return Math.max(
    countLockBlockersForRoleFilter(blockers, filter),
    toReadinessCount(readiness.open_query_count) +
      toReadinessCount(readiness.missing_required_item_count) +
      toReadinessCount(readiness.unsigned_form_count) +
      toReadinessCount(readiness.unopened_visit_count) +
      toReadinessCount(readiness.screening_enrollment_count)
  );
}

export interface ReadinessWorkspaceQuickAction {
  id: string;
  label: string;
  testId: string;
  to: RouteLocationRaw;
}

export function buildReadinessWorkspaceQuickActions(
  studyCode: string | null | undefined,
  readiness: Partial<KernelLockReadiness> | null | undefined
): ReadinessWorkspaceQuickAction[] {
  const code = studyCode?.trim() ?? "";
  if (!code || !readiness || readiness.ready_for_lock) return [];

  const actions: ReadinessWorkspaceQuickAction[] = [];
  const unverified = toReadinessCount(readiness.unverified_value_count);
  const unreviewed = toReadinessCount(readiness.unreviewed_value_count);
  const openQueries = toReadinessCount(readiness.open_query_count);
  const errorFindings = toReadinessCount(readiness.open_error_finding_count);
  const siteOwned =
    toReadinessCount(readiness.missing_required_item_count) +
    toReadinessCount(readiness.unsigned_form_count) +
    toReadinessCount(readiness.unopened_visit_count) +
    toReadinessCount(readiness.screening_enrollment_count);

  if (unverified > 0 || unreviewed > 0) {
    const label =
      unverified > 0 && unreviewed > 0
        ? "Open SDV & review queues"
        : unreviewed > 0
          ? "Open medical review queue"
          : "Open SDV queue";
    actions.push({
      id: "work-queues",
      label,
      testId: "readiness-open-work-queues",
      to: buildScopedStudyLocation(code, { stage: "", section: "", node: "" }),
    });
  }
  if (openQueries > 0) {
    actions.push({
      id: "queries",
      label: "Open queries",
      testId: "readiness-open-queries",
      to: buildScopedStudyLocation(code, {
        stage: "data",
        section: "queries",
        node: "",
      }),
    });
  }
  if (errorFindings > 0) {
    actions.push({
      id: "validation",
      label: "Open validation",
      testId: "readiness-open-validation",
      to: buildScopedStudyLocation(code, {
        stage: "data",
        section: "validation",
        node: "",
      }),
    });
  }
  if (siteOwned > 0) {
    actions.push({
      id: "participants",
      label: "Open participants",
      testId: "readiness-open-participants",
      to: buildScopedStudyLocation(code, {
        stage: "conduct",
        section: "participants",
        node: "",
      }),
    });
  }
  return actions;
}

export function matchesLockBlockerRoleFilter(
  blocker: Partial<KernelLockBlocker>,
  filter: LockBlockerRoleFilter
): boolean {
  if (filter === "all") return true;
  const kind = normalizeLockBlockerKind(blocker.kind);
  const owner = (blocker.owner ?? "").toLowerCase();

  if (filter === "monitor") {
    return (
      kind === "UnverifiedValue" ||
      owner.includes("clinical research associate") ||
      (owner.includes("monitor") && !owner.includes("medical monitor"))
    );
  }

  if (filter === "medical") {
    return kind === "UnreviewedValue" || owner.includes("medical monitor");
  }

  // "site" -> Site CRC / Principal Investigator owned items
  return (
    kind === "MissingRequiredItem" ||
    kind === "UnsignedForm" ||
    kind === "UnopenedVisit" ||
    kind === "ScreeningEnrollment" ||
    owner.includes("investigator") ||
    owner.includes("coordinator") ||
    owner.includes("site")
  );
}

function resolveBlockerEnrollmentRef(
  blocker: Partial<KernelLockBlocker>
): string | null {
  const candidates = [
    blocker.enrollment_ref,
    blocker.target_kind === "enrollment" ? blocker.target_ref : null,
  ];
  for (const raw of candidates) {
    if (!raw) continue;
    const parsed = parseNodeRef(raw);
    if (parsed?.kind === "enrollment") {
      return formatNodeRef({ kind: "enrollment", id: parsed.id });
    }
  }
  return null;
}

function resolveBlockerFormRef(
  blocker: Partial<KernelLockBlocker>
): string | null {
  if (blocker.form_ref) {
    const resolved = collectionInstanceRef(blocker.form_ref);
    if (resolved) return resolved;
  }
  if (blocker.target_kind === "collection_instance" && blocker.target_ref) {
    const resolved = collectionInstanceRef(blocker.target_ref);
    if (resolved) return resolved;
  }
  if (blocker.target_ref?.startsWith("collection_instance:")) {
    return collectionInstanceRef(blocker.target_ref);
  }
  return null;
}

function resolveBlockerObservationRef(
  blocker: Partial<KernelLockBlocker>
): string | null {
  if (blocker.target_kind === "observation" && blocker.target_ref) {
    return observationNodeRef(blocker.target_ref);
  }
  if (blocker.target_ref?.startsWith("observation:")) {
    return observationNodeRef(blocker.target_ref);
  }
  return null;
}

/**
 * Pure, router-safe route builder mapping an unmasked closeout readiness blocker
 * to its actionable workspace inside `StudyCanvasView`.
 */
export function resolveLockBlockerLocation(
  studyCode: string | null | undefined,
  blocker: Partial<KernelLockBlocker>,
  currentScope?: Partial<WorkspaceScopeSnapshot> | null
): RouteLocationRaw | null {
  const code = studyCode?.trim() ?? "";
  if (!code || blocker.masked) return null;

  const kind = normalizeLockBlockerKind(blocker.kind);
  const site = blocker.site_code?.trim() || undefined;
  const participant = resolveBlockerEnrollmentRef(blocker) ?? undefined;
  const formRef = resolveBlockerFormRef(blocker);
  const obsRef = resolveBlockerObservationRef(blocker);
  const itemId = blocker.item_id?.trim() || undefined;

  if (kind === "ErrorFinding") {
    return buildScopedStudyLocation(
      code,
      {
        stage: "data",
        section: "validation",
        site,
        participant,
        node: "",
        ...(formRef ? { form: formRef } : {}),
        ...(formRef && itemId ? { item: itemId } : {}),
        ...(!formRef && obsRef ? { observation: obsRef } : {}),
      },
      currentScope
    );
  }

  if (kind === "UnopenedVisit") {
    if (participant) {
      const spec = blocker.collection_spec_id?.trim() || undefined;
      const visit = blocker.planned_activity_id?.trim() || undefined;
      const built = buildScopedStudyLocation(
        code,
        {
          stage: "conduct",
          site,
          participant,
          node: "",
          ...(spec || visit ? { form: "new" } : {}),
        },
        currentScope
      );
      if (spec) built.query.spec = spec;
      if (visit) built.query.visit = visit;
      return built;
    }
    return buildScopedStudyLocation(
      code,
      {
        stage: "conduct",
        section: "participants",
        site,
        node: "",
      },
      currentScope
    );
  }

  if (formRef) {
    return buildScopedStudyLocation(
      code,
      {
        stage: "conduct",
        site,
        participant,
        node: "",
        form: formRef,
        ...(itemId ? { item: itemId } : {}),
      },
      currentScope
    );
  }

  if (obsRef) {
    return buildScopedStudyLocation(
      code,
      {
        stage: "conduct",
        site,
        participant,
        node: "",
        observation: obsRef,
      },
      currentScope
    );
  }

  if (participant) {
    return buildScopedStudyLocation(
      code,
      {
        stage: "conduct",
        site,
        participant,
        node: "",
      },
      currentScope
    );
  }

  if (kind === "OpenQuery") {
    return buildScopedStudyLocation(
      code,
      {
        stage: "data",
        section: "queries",
        site,
        node: "",
      },
      currentScope
    );
  }

  return null;
}

export function resolveLockBlockerActionLabel(
  blocker: Partial<KernelLockBlocker>
): string {
  const kind = normalizeLockBlockerKind(blocker.kind);
  if (kind === "ErrorFinding") return "Open validation";
  if (kind === "UnopenedVisit") return "Open visit";
  if (kind === "ScreeningEnrollment") return "Open participant";
  if (resolveBlockerFormRef(blocker)) {
    if (kind === "OpenQuery") return "Open query in form";
    if (kind === "UnverifiedValue") return "Open form to verify";
    if (kind === "UnreviewedValue") return "Open form to review";
    if (kind === "UnsignedForm") return "Open form to sign";
    if (kind === "MissingRequiredItem") return "Open item in form";
    return blocker.item_id?.trim() ? "Open item" : "Open form";
  }
  if (resolveBlockerObservationRef(blocker)) {
    if (kind === "UnverifiedValue") return "Verify observation";
    if (kind === "UnreviewedValue") return "Review observation";
    return "Open observation";
  }
  if (kind === "OpenQuery") return "Open queries";
  return "Open workspace";
}

export { resolveInspectorNodeWorkspaceLocation } from "./inspectorWorkspaceLinks";

export function getLockBlockerBadgeModifier(
  kind: string | null | undefined
): string {
  switch (normalizeLockBlockerKind(kind)) {
    case "OpenQuery":
      return "clinical-badge--queried";
    case "UnverifiedValue":
      return "clinical-badge--regulatory";
    case "UnreviewedValue":
      return "clinical-badge--in-progress";
    case "UnsignedForm":
      return "clinical-badge--signed";
    case "ErrorFinding":
      return "clinical-badge--error";
    default:
      return "clinical-badge--warning";
  }
}

export function useOptionalBlockerRouter(onNavigate: () => void) {
  const instance = getCurrentInstance();
  const globalProps = instance?.appContext.config.globalProperties as
    | { $router?: unknown; $route?: { params?: Record<string, unknown> } }
    | undefined;
  const hasRouter = Boolean(globalProps?.$router);
  const routerLinkComponent =
    instance?.appContext.components.RouterLink ?? null;
  const rawStudyCode = globalProps?.$route?.params?.studyCode;
  const routeStudyCode =
    typeof rawStudyCode === "string" ? rawStudyCode.trim() : "";

  function handleWorkspaceNavigate() {
    void Promise.resolve().then(() => {
      onNavigate();
    });
  }

  return {
    hasRouter,
    routerLinkComponent,
    routeStudyCode,
    handleWorkspaceNavigate,
  };
}
