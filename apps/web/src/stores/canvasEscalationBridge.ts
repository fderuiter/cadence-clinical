import { getActivePinia, type Pinia, type StoreGeneric } from "pinia";

const contextByPinia = new WeakMap<Pinia, Record<string, unknown> | null>();

function getRegistry(pinia: Pinia): Map<string, StoreGeneric> | undefined {
  return (pinia as unknown as { _s?: Map<string, StoreGeneric> })._s;
}

export function getSyncedCanvasEscalationContext(
  explicitPinia?: Pinia | null
): Record<string, unknown> | null {
  const pinia = explicitPinia ?? getActivePinia();
  if (!pinia) return null;
  const current = contextByPinia.get(pinia);
  return current ? { ...current } : null;
}

export function setSyncedCanvasEscalationContext(
  context: Record<string, unknown> | null,
  explicitPinia?: Pinia | null
): void {
  const pinia = explicitPinia ?? getActivePinia();
  if (!pinia) return;
  const snapshot =
    context && typeof context === "object" ? { ...context } : null;
  contextByPinia.set(pinia, snapshot);
  const knowledgeStore = getRegistry(pinia)?.get("knowledge") as
    { canvasEscalationContext?: Record<string, unknown> | null } | undefined;
  if (knowledgeStore) {
    knowledgeStore.canvasEscalationContext = snapshot ? { ...snapshot } : null;
  }
}

export function clearSyncedCanvasEscalationContext(
  explicitPinia?: Pinia | null
): void {
  setSyncedCanvasEscalationContext(null, explicitPinia);
}
