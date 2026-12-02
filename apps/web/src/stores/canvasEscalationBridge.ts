import { getActivePinia, type Pinia, type StoreGeneric } from "pinia";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";

export interface CanvasEscalationContextSnapshot {
  studyCode?: string;
  stage?: string;
  section?: string;
  siteCode?: string;
  subjectCode?: string;
  nodeRef?: string;
  participantNodeRef?: string;
  form?: string;
  formId?: string;
  formSpecId?: string;
  isNewForm?: boolean;
  observationRef?: string;
  proposalRef?: string;
  [key: string]: unknown;
}

let contextByPinia = new WeakMap<
  Pinia,
  CanvasEscalationContextSnapshot | null
>();
let fallbackContext: CanvasEscalationContextSnapshot | null = null;

function getPiniaRegistry(pinia: Pinia): Map<string, StoreGeneric> | undefined {
  return (pinia as unknown as { _s?: Map<string, StoreGeneric> })._s;
}

function cloneSnapshot(
  context: CanvasEscalationContextSnapshot | null | undefined
): CanvasEscalationContextSnapshot | null {
  return context && typeof context === "object" ? { ...context } : null;
}

export function getCanvasEscalationContextSnapshot(
  explicitPinia?: Pinia
): CanvasEscalationContextSnapshot | null {
  const pinia = explicitPinia ?? getActivePinia();
  const stored = pinia ? contextByPinia.get(pinia) : fallbackContext;
  return cloneSnapshot(stored);
}

export function setCanvasEscalationContextSnapshot(
  context: CanvasEscalationContextSnapshot | null | undefined,
  explicitPinia?: Pinia
): CanvasEscalationContextSnapshot | null {
  const snapshot = cloneSnapshot(context);
  const pinia = explicitPinia ?? getActivePinia();
  if (pinia) {
    contextByPinia.set(pinia, snapshot);
    const loadedKnowledge = getPiniaRegistry(pinia)?.get("knowledge") as
      | (StoreGeneric & {
          canvasEscalationContext?: CanvasEscalationContextSnapshot | null;
        })
      | undefined;
    if (loadedKnowledge) {
      loadedKnowledge.canvasEscalationContext = cloneSnapshot(snapshot);
    }
  } else {
    fallbackContext = snapshot;
  }
  return snapshot;
}

export function clearCanvasEscalationContextSnapshot(
  explicitPinia?: Pinia
): void {
  setCanvasEscalationContextSnapshot(null, explicitPinia);
}

function resetAllCanvasEscalationContexts(): void {
  const pinia = getActivePinia();
  if (pinia) {
    clearCanvasEscalationContextSnapshot(pinia);
  }
  contextByPinia = new WeakMap<Pinia, CanvasEscalationContextSnapshot | null>();
  fallbackContext = null;
}

registerLogoutCleanup(resetAllCanvasEscalationContexts);
registerSessionCacheClearHandler(resetAllCanvasEscalationContexts);
