/**
 * Zero-dependency LIFO modal focus-trap stack and background `inert` reconciliation
 * shared by `useFocusTrap`, `useEscapeClose`, and lightweight `ui/focus-trap-stack` callers.
 */

export const NON_CONTENT_TAGS = new Set([
  "SCRIPT",
  "STYLE",
  "LINK",
  "TEMPLATE",
  "NOSCRIPT",
]);

export const SUPPORTS_NATIVE_INERT_PROP =
  typeof HTMLElement !== "undefined" && "inert" in HTMLElement.prototype;

export const activeTrapStack = [];
const managedBackgroundNodes = new Map();

export const isExemptLiveElement = (el) => {
  if (!el || typeof el.getAttribute !== "function") return false;
  if (el.getAttribute("data-focus-trap-exempt") === "true") return true;
  if (el.getAttribute("id") === "toast-container") return true;
  const cls = el.getAttribute("class") || "";
  return /\btoast-host\b/.test(cls);
};

const containsExemptLiveElement = (el) => {
  if (!el || !el.children) return false;
  const stack = Array.from(el.children);
  while (stack.length > 0) {
    const child = stack.pop();
    if (isExemptLiveElement(child)) return true;
    if (child.children && child.children.length > 0) {
      for (let i = 0; i < child.children.length; i++) {
        stack.push(child.children[i]);
      }
    }
  }
  return false;
};

const restoreManagedNode = (el, snapshot) => {
  if (!el || !snapshot) return;
  if (SUPPORTS_NATIVE_INERT_PROP) {
    el.inert = snapshot.hadInertProp;
  }
  if (snapshot.hadInertAttr) {
    if (typeof el.setAttribute === "function") {
      el.setAttribute("inert", "");
    }
  } else if (
    !snapshot.hadInertProp &&
    typeof el.removeAttribute === "function"
  ) {
    el.removeAttribute("inert");
  }
  if (snapshot.prevAriaHidden === null) {
    if (typeof el.removeAttribute === "function") {
      el.removeAttribute("aria-hidden");
    }
  } else if (typeof el.setAttribute === "function") {
    el.setAttribute("aria-hidden", snapshot.prevAriaHidden);
  }
};

const collectInertTargetsForElement = (el, targetSet) => {
  if (!el || NON_CONTENT_TAGS.has(el.tagName)) return;
  if (isExemptLiveElement(el)) return;
  if (containsExemptLiveElement(el)) {
    for (const child of Array.from(el.children || [])) {
      collectInertTargetsForElement(child, targetSet);
    }
    return;
  }
  targetSet.add(el);
};

export const reconcileBackgroundInert = () => {
  const hasBody =
    typeof document !== "undefined" &&
    Boolean(document.body) &&
    typeof document.body.contains === "function";

  let topModalContainer = null;
  if (hasBody) {
    for (let i = activeTrapStack.length - 1; i >= 0; i--) {
      const trap = activeTrapStack[i];
      if (!trap.getModal()) continue;
      const candidate = trap.getContainer();
      if (
        candidate &&
        candidate !== document.body &&
        document.body.contains(candidate)
      ) {
        topModalContainer = candidate;
        break;
      }
    }
  }

  const nextTargets = new Set();
  if (topModalContainer && hasBody) {
    let branchNode = topModalContainer;
    while (
      branchNode &&
      branchNode !== document.body &&
      branchNode.parentElement
    ) {
      const parent = branchNode.parentElement;
      for (const sibling of Array.from(parent.children || [])) {
        if (sibling === branchNode) continue;
        collectInertTargetsForElement(sibling, nextTargets);
      }
      branchNode = parent;
    }
  }

  for (const [el, snapshot] of Array.from(managedBackgroundNodes.entries())) {
    if (!nextTargets.has(el)) {
      restoreManagedNode(el, snapshot);
      managedBackgroundNodes.delete(el);
    }
  }

  for (const el of nextTargets) {
    if (!managedBackgroundNodes.has(el)) {
      managedBackgroundNodes.set(el, {
        hadInertProp: SUPPORTS_NATIVE_INERT_PROP ? Boolean(el.inert) : false,
        hadInertAttr:
          typeof el.hasAttribute === "function" && el.hasAttribute("inert"),
        prevAriaHidden:
          typeof el.getAttribute === "function"
            ? el.getAttribute("aria-hidden")
            : null,
      });
    }
    if (SUPPORTS_NATIVE_INERT_PROP) {
      el.inert = true;
    }
    if (typeof el.setAttribute === "function") {
      el.setAttribute("inert", "");
      el.setAttribute("aria-hidden", "true");
    }
  }
};

export const pruneDisconnectedTraps = () => {
  if (
    typeof document === "undefined" ||
    typeof document.contains !== "function"
  ) {
    return;
  }
  let removedAny = false;
  for (let i = activeTrapStack.length - 1; i >= 0; i--) {
    const trap = activeTrapStack[i];
    const container = trap.getContainer();
    if (container && document.contains(container)) {
      trap.wasConnected = true;
    } else if (
      trap.wasConnected &&
      (!container || !document.contains(container))
    ) {
      activeTrapStack.splice(i, 1);
      removedAny = true;
    }
  }
  if (removedAny) {
    reconcileBackgroundInert();
  }
};

let overlayOrderSequence = 0;
let getTopEscapeEntryOrder = () => 0;

export function nextOverlayOrder() {
  overlayOrderSequence += 1;
  return overlayOrderSequence;
}

export function setTopEscapeOrderGetter(fn) {
  getTopEscapeEntryOrder = typeof fn === "function" ? fn : () => 0;
}

export function readTopEscapeEntryOrder() {
  return getTopEscapeEntryOrder();
}

export function getTopActiveModalContainer() {
  pruneDisconnectedTraps();
  const hasBody =
    typeof document !== "undefined" &&
    Boolean(document.body) &&
    typeof document.body.contains === "function";
  for (let i = activeTrapStack.length - 1; i >= 0; i--) {
    const trap = activeTrapStack[i];
    if (!trap.getModal()) continue;
    const candidate = trap.getContainer();
    if (!candidate || candidate === document?.body) continue;
    if (hasBody && !document.body.contains(candidate)) continue;
    return candidate;
  }
  return null;
}

export function hasActiveModalFocusTrap(options = {}) {
  pruneDisconnectedTraps();
  const { excludeId = null, excludeElement = null } = options || {};
  const hasBody =
    typeof document !== "undefined" &&
    Boolean(document.body) &&
    typeof document.body.contains === "function";

  for (let i = activeTrapStack.length - 1; i >= 0; i--) {
    const trap = activeTrapStack[i];
    if (!trap.getModal()) continue;
    const candidate = trap.getContainer();
    if (!candidate || candidate === document?.body) continue;
    if (hasBody && !document.body.contains(candidate)) continue;
    if (
      excludeElement &&
      (candidate === excludeElement ||
        (typeof candidate.contains === "function" &&
          candidate.contains(excludeElement)))
    ) {
      continue;
    }
    if (excludeId) {
      const candidateId =
        typeof candidate.getAttribute === "function"
          ? candidate.getAttribute("id")
          : candidate.id;
      if (candidateId === excludeId) continue;
      if (
        typeof candidate.querySelector === "function" &&
        candidate.querySelector(`#${excludeId}`)
      ) {
        continue;
      }
    }
    return true;
  }
  return false;
}

export function getTopActiveTrapEscapeInfo() {
  pruneDisconnectedTraps();
  if (activeTrapStack.length === 0) {
    return { active: false, order: 0, locked: false, handlesEscape: false };
  }
  const topTrap = activeTrapStack[activeTrapStack.length - 1];
  const locked = topTrap.getEscapeDeactivates() === false;
  return {
    active: true,
    order: topTrap.order || 0,
    locked,
    handlesEscape: locked || typeof topTrap.onEscape === "function",
  };
}

export function isTopTrapEscapeLocked() {
  return getTopActiveTrapEscapeInfo().locked;
}

export function hasActiveFocusTrapWithEscape() {
  return getTopActiveTrapEscapeInfo().handlesEscape;
}
