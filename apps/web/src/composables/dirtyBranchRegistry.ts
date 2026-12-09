import {
  getCurrentInstance,
  inject,
  onUnmounted,
  provide,
  type InjectionKey,
} from "vue";
import type { RouteLocationNormalized } from "vue-router";
import { confirmDialog } from "./useConfirmDialog.js";

export interface UnsavedNavigationDialogCopy {
  title: string;
  message: string;
  confirmLabel?: string;
  cancelLabel?: string;
}

export interface DirtyBranchParticipant {
  id: string;
  label: () => string;
  isDirty: () => boolean;
  isActive: () => boolean;
  getDialogCopy: (
    to?: RouteLocationNormalized,
    from?: RouteLocationNormalized
  ) => UnsavedNavigationDialogCopy | null;
  onConfirmedDiscard?: (
    to?: RouteLocationNormalized,
    from?: RouteLocationNormalized
  ) => void;
}

export interface DirtyBranchBoundary {
  register: (participant: DirtyBranchParticipant) => () => void;
  getDirtyParticipants: () => DirtyBranchParticipant[];
  hasDirtyDescendants: () => boolean;
  confirmBranchDeparture: (options?: {
    to?: RouteLocationNormalized;
    from?: RouteLocationNormalized;
    fallbackCopy?: UnsavedNavigationDialogCopy;
  }) => Promise<boolean>;
}

export const DIRTY_BRANCH_BOUNDARY_KEY: InjectionKey<DirtyBranchBoundary> =
  Symbol("cadence.dirtyBranchBoundary");

let participantSeq = 0;
let activeDeparturePrompt: Promise<boolean> | null = null;

export function nextDirtyParticipantId(prefix: string): string {
  return `${prefix}-${++participantSeq}`;
}

/**
 * Coalesces concurrent departure confirmation requests (nested route guards, scope-bar
 * switches, drawer closes, or sign-out) through a single in-flight prompt lock so at most
 * one accessible ConfirmationDialogHost (`role="alertdialog"`) is shown per departure attempt.
 */
export function confirmDepartureOnce(
  copy: UnsavedNavigationDialogCopy
): Promise<boolean> {
  if (activeDeparturePrompt) {
    return activeDeparturePrompt;
  }
  const promptPromise = Promise.resolve(
    confirmDialog({
      title: copy.title,
      message: copy.message,
      confirmLabel: copy.confirmLabel ?? "Leave without saving",
      cancelLabel: copy.cancelLabel ?? "Stay on form",
      variant: "warning",
    })
  )
    .then((result) => Boolean(result))
    .finally(() => {
      if (activeDeparturePrompt === promptPromise) {
        activeDeparturePrompt = null;
      }
    });
  activeDeparturePrompt = promptPromise;
  return promptPromise;
}

function resolveBranchCopy(
  dirtyList: DirtyBranchParticipant[],
  boundaryLabel: string,
  to?: RouteLocationNormalized,
  from?: RouteLocationNormalized,
  fallbackCopy?: UnsavedNavigationDialogCopy
): UnsavedNavigationDialogCopy | null {
  for (const participant of dirtyList) {
    const copy = participant.getDialogCopy(to, from);
    if (copy) return copy;
  }
  if (fallbackCopy) return fallbackCopy;
  const names = dirtyList
    .map((p) => p.label())
    .filter((name) => name.trim().length > 0);
  const contextName = names.length > 0 ? names.join(", ") : boundaryLabel;
  return {
    title: `Unsaved changes in ${contextName}`,
    message: `You have unsaved clinical changes in ${contextName}. Leave without saving or stay on form?`,
    confirmLabel: "Leave without saving",
    cancelLabel: "Stay on form",
  };
}

/**
 * Creates and provides a hierarchical dirty-branch boundary (`provide`/`inject`) that
 * aggregates dirty descendants (views, panels, and slide-over drawers) and propagates
 * dirty status up to any enclosing parent boundary.
 */
export function provideDirtyBranchBoundary(
  boundaryLabel = "Clinical workspace"
): DirtyBranchBoundary {
  const parentBoundary = getCurrentInstance()
    ? inject(DIRTY_BRANCH_BOUNDARY_KEY, null)
    : null;
  const participants = new Set<DirtyBranchParticipant>();

  function getDirtyParticipants(): DirtyBranchParticipant[] {
    const dirty: DirtyBranchParticipant[] = [];
    for (const participant of participants) {
      if (participant.isActive() && participant.isDirty()) {
        dirty.push(participant);
      }
    }
    return dirty;
  }

  function hasDirtyDescendants(): boolean {
    return getDirtyParticipants().length > 0;
  }

  async function confirmBranchDeparture(options?: {
    to?: RouteLocationNormalized;
    from?: RouteLocationNormalized;
    fallbackCopy?: UnsavedNavigationDialogCopy;
  }): Promise<boolean> {
    const dirtyList = getDirtyParticipants();
    if (dirtyList.length === 0) return true;
    const copy = resolveBranchCopy(
      dirtyList,
      boundaryLabel,
      options?.to,
      options?.from,
      options?.fallbackCopy
    );
    if (!copy) return true;
    const confirmed = await confirmDepartureOnce(copy);
    if (confirmed) {
      for (const participant of dirtyList) {
        participant.onConfirmedDiscard?.(options?.to, options?.from);
      }
    }
    return confirmed;
  }

  const boundary: DirtyBranchBoundary = {
    register(participant: DirtyBranchParticipant) {
      participants.add(participant);
      return () => {
        participants.delete(participant);
      };
    },
    getDirtyParticipants,
    hasDirtyDescendants,
    confirmBranchDeparture,
  };

  if (getCurrentInstance()) {
    provide(DIRTY_BRANCH_BOUNDARY_KEY, boundary);
    if (parentBoundary) {
      const unregisterFromParent = parentBoundary.register({
        id: nextDirtyParticipantId("dirty-boundary"),
        label: () => {
          const labels = getDirtyParticipants()
            .map((p) => p.label())
            .filter(Boolean);
          return labels.length > 0 ? labels.join(", ") : boundaryLabel;
        },
        isDirty: hasDirtyDescendants,
        isActive: () => true,
        getDialogCopy: (to, from) =>
          resolveBranchCopy(getDirtyParticipants(), boundaryLabel, to, from),
        onConfirmedDiscard: (to, from) => {
          for (const participant of getDirtyParticipants()) {
            participant.onConfirmedDiscard?.(to, from);
          }
        },
      });
      onUnmounted(() => {
        unregisterFromParent();
      });
    }
  }

  return boundary;
}

export function useDirtyBranchBoundary(): DirtyBranchBoundary | null {
  return getCurrentInstance() ? inject(DIRTY_BRANCH_BOUNDARY_KEY, null) : null;
}
