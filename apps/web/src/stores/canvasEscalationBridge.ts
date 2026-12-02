import { getActivePinia, type Pinia } from "pinia";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";

export type CanvasEscalationSnapshot = Record<string, unknown>;

const escalationByPinia = new WeakMap<Pinia, CanvasEscalationSnapshot | null>();

function getKnowledgeStoreInstance(
  pinia: Pinia | undefined
): { canvasEscalationContext?: CanvasEscalationSnapshot | null } | undefined {
  return (
    pinia as unknown as {
      _s?: Map<
        string,
        { canvasEscalationContext?: CanvasEscalationSnapshot | null }
      >;
    }
  )?._s?.get("knowledge");
}

export function getBridgedCanvasEscalationContext(
  pinia: Pinia | undefined = getActivePinia()
): CanvasEscalationSnapshot | null {
  if (!pinia) return null;
  return escalationByPinia.get(pinia) ?? null;
}

export function setBridgedCanvasEscalationContext(
  context: CanvasEscalationSnapshot | null | undefined,
  pinia: Pinia | undefined = getActivePinia()
): CanvasEscalationSnapshot | null {
  const next = context && typeof context === "object" ? { ...context } : null;
  if (pinia) {
    escalationByPinia.set(pinia, next);
    const store = getKnowledgeStoreInstance(pinia);
    if (store && store.canvasEscalationContext !== next) {
      store.canvasEscalationContext = next;
    }
  }
  return next;
}

export function clearBridgedCanvasEscalationContext(
  pinia: Pinia | undefined = getActivePinia()
): void {
  if (!pinia) return;
  escalationByPinia.delete(pinia);
  const store = getKnowledgeStoreInstance(pinia);
  if (store && store.canvasEscalationContext !== null) {
    store.canvasEscalationContext = null;
  }
}

registerSessionCacheClearHandler((context?: { reason?: string } | null) => {
  if (context?.reason === "persona-switch") return;
  clearBridgedCanvasEscalationContext();
});
registerLogoutCleanup(() => clearBridgedCanvasEscalationContext());
