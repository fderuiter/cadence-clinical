import {
  getCurrentInstance,
  getCurrentScope,
  isRef,
  nextTick,
  onBeforeUnmount,
  onMounted,
  onScopeDispose,
  unref,
  watch,
} from "vue";

const FOCUSABLE_SELECTOR =
  'button:not([disabled]), [href], input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

const NON_CONTENT_TAGS = new Set([
  "SCRIPT",
  "STYLE",
  "LINK",
  "TEMPLATE",
  "NOSCRIPT",
]);

const DETACHMENT_OBSERVER_OPTIONS = {
  childList: true,
  subtree: true,
  attributes: true,
  attributeFilter: [
    "disabled",
    "hidden",
    "inert",
    "aria-hidden",
    "style",
    "class",
  ],
};

const activeTrapStack = [];
const handledEvents = new WeakSet();
const managedBackgroundNodes = new Map();

export const resolveOption = (val) =>
  typeof val === "function" ? val() : unref(val);

const isExemptLiveElement = (el) => {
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

const SUPPORTS_NATIVE_INERT_PROP =
  typeof HTMLElement !== "undefined" && "inert" in HTMLElement.prototype;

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

const reconcileBackgroundInert = () => {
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

export const isJSDOMEnv = () =>
  typeof navigator !== "undefined" &&
  (navigator.userAgent.includes("jsdom") ||
    navigator.userAgent.includes("Node.js") ||
    (typeof window !== "undefined" && typeof window.happyDOM !== "undefined"));

export const isElementInertOrHidden = (el, container) => {
  if (!el || el.disabled) return true;
  let node = el;
  while (node && node !== container) {
    if (
      node.inert ||
      node.hidden === true ||
      (typeof node.hasAttribute === "function" &&
        (node.hasAttribute("inert") || node.hasAttribute("hidden"))) ||
      (typeof node.getAttribute === "function" &&
        node.getAttribute("aria-hidden") === "true")
    ) {
      return true;
    }
    if (typeof window !== "undefined") {
      const style = window.getComputedStyle(node);
      if (style.display === "none" || style.visibility === "hidden") {
        return true;
      }
    }
    node = node.parentElement;
  }
  if (container) {
    if (
      container.inert ||
      container.hidden === true ||
      (typeof container.hasAttribute === "function" &&
        (container.hasAttribute("inert") ||
          container.hasAttribute("hidden"))) ||
      (typeof container.getAttribute === "function" &&
        container.getAttribute("aria-hidden") === "true")
    ) {
      return true;
    }
    if (typeof window !== "undefined") {
      const containerStyle = window.getComputedStyle(container);
      if (
        containerStyle.display === "none" ||
        containerStyle.visibility === "hidden"
      ) {
        return true;
      }
    }
  }
  if (typeof window === "undefined" || isJSDOMEnv()) {
    return false;
  }
  return !(
    el.offsetWidth > 0 ||
    el.offsetHeight > 0 ||
    el.getClientRects().length > 0
  );
};

export function getFocusableElements(container) {
  if (!container || typeof container.querySelectorAll !== "function") {
    return [];
  }
  return Array.from(container.querySelectorAll(FOCUSABLE_SELECTOR)).filter(
    (el) => !isElementInertOrHidden(el, container)
  );
}

const collectExemptRoots = (root, container, out) => {
  if (!root || !root.children) return;
  for (const child of Array.from(root.children)) {
    if (!child || NON_CONTENT_TAGS.has(child.tagName)) continue;
    if (container && (child === container || container.contains(child))) {
      continue;
    }
    if (isExemptLiveElement(child)) {
      if (!isElementInertOrHidden(child, null)) {
        out.push(child);
      }
      continue;
    }
    collectExemptRoots(child, container, out);
  }
};

const getExemptFocusableElements = (container) => {
  if (typeof document === "undefined" || !document.body) {
    return [];
  }
  const exemptRoots = [];
  collectExemptRoots(document.body, container, exemptRoots);
  const seen = new Set();
  const focusables = [];
  for (const root of exemptRoots) {
    for (const el of getFocusableElements(root)) {
      if (!seen.has(el) && !isElementInertOrHidden(el, null)) {
        seen.add(el);
        focusables.push(el);
      }
    }
  }
  return focusables;
};

const findElementInSubtree = (root, predicate) => {
  if (!root || !root.children) return null;
  for (const child of Array.from(root.children)) {
    if (!child || NON_CONTENT_TAGS.has(child.tagName)) continue;
    if (predicate(child)) return child;
    const nested = findElementInSubtree(child, predicate);
    if (nested) return nested;
  }
  return null;
};

const EMPTY_TRIGGER_CONTEXT = Object.freeze([]);

const snapshotTriggerContext = (el) => {
  if (
    !el ||
    typeof document === "undefined" ||
    el === document.body ||
    el === document.documentElement
  ) {
    return EMPTY_TRIGGER_CONTEXT;
  }
  const ids = [];
  let curr = el;
  while (curr && curr !== document.body && curr !== document.documentElement) {
    const id = curr.getAttribute?.("id") || curr.id;
    if (id && !ids.includes(id)) ids.push(id);
    curr = curr.parentElement;
  }
  return ids;
};

const isSelectableFallbackControl = (el) =>
  Boolean(
    el &&
    typeof el.focus === "function" &&
    !el.disabled &&
    el.getAttribute?.("aria-disabled") !== "true" &&
    !isElementInertOrHidden(el, null)
  );

const resolveVisibleRestoreFallback = (
  staleTarget,
  staleContext = EMPTY_TRIGGER_CONTEXT
) => {
  if (typeof document === "undefined" || !document.body) return null;

  const candidateControlledIds = [...snapshotTriggerContext(staleTarget)];
  for (const snapId of staleContext || EMPTY_TRIGGER_CONTEXT) {
    if (snapId && !candidateControlledIds.includes(snapId)) {
      candidateControlledIds.push(snapId);
    }
  }

  for (const controlledId of candidateControlledIds) {
    const controller = findElementInSubtree(
      document.body,
      (el) =>
        el.getAttribute?.("aria-controls") === controlledId &&
        isSelectableFallbackControl(el)
    );
    if (controller) return controller;
  }

  const mainLandmark = findElementInSubtree(
    document.body,
    (el) =>
      typeof el.focus === "function" &&
      !isElementInertOrHidden(el, null) &&
      ((el.getAttribute?.("id") || el.id) === "main-content" ||
        el.tagName === "MAIN" ||
        el.getAttribute?.("role") === "main")
  );
  if (mainLandmark) {
    if (!mainLandmark.hasAttribute?.("tabindex")) {
      mainLandmark.setAttribute?.("tabindex", "-1");
    }
    return mainLandmark;
  }

  for (const fallbackId of [
    "btn-header-actions-menu",
    "btn-open-palette",
    "btn-mobile-menu-toggle",
  ]) {
    const btn = findElementInSubtree(
      document.body,
      (el) =>
        el.getAttribute?.("id") === fallbackId &&
        isSelectableFallbackControl(el)
    );
    if (btn) return btn;
  }

  const bodyFocusables = getFocusableElements(document.body);
  return bodyFocusables.length > 0 ? bodyFocusables[0] : null;
};

const pruneDisconnectedTraps = () => {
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

export function trapTabFocus(e, container) {
  if (!e || e.key !== "Tab" || !container || handledEvents.has(e)) {
    return false;
  }
  handledEvents.add(e);
  const containerFocusables = getFocusableElements(container);
  const exemptFocusables = getExemptFocusableElements(container);

  if (containerFocusables.length === 0 && exemptFocusables.length === 0) {
    e.preventDefault();
    if (typeof container.focus === "function") {
      container.focus();
    }
    return true;
  }

  const activeEl =
    typeof document !== "undefined" ? document.activeElement : null;

  if (exemptFocusables.length === 0) {
    const firstEl = containerFocusables[0];
    const lastEl = containerFocusables[containerFocusables.length - 1];
    if (e.shiftKey) {
      if (activeEl === firstEl || !container.contains(activeEl)) {
        e.preventDefault();
        lastEl.focus();
      }
    } else if (activeEl === lastEl || !container.contains(activeEl)) {
      e.preventDefault();
      firstEl.focus();
    }
    return true;
  }

  const firstContainerEl = containerFocusables[0] || null;
  const lastContainerEl =
    containerFocusables[containerFocusables.length - 1] || null;
  const firstExemptEl = exemptFocusables[0];
  const lastExemptEl = exemptFocusables[exemptFocusables.length - 1];
  const exemptIdx = exemptFocusables.indexOf(activeEl);
  const inContainer = Boolean(activeEl && container.contains(activeEl));

  if (e.shiftKey) {
    if (exemptIdx > 0) {
      e.preventDefault();
      exemptFocusables[exemptIdx - 1].focus();
    } else if (exemptIdx === 0) {
      e.preventDefault();
      (lastContainerEl || lastExemptEl).focus();
    } else if (activeEl === firstContainerEl || !inContainer) {
      e.preventDefault();
      lastExemptEl.focus();
    }
  } else if (exemptIdx !== -1 && exemptIdx < exemptFocusables.length - 1) {
    e.preventDefault();
    exemptFocusables[exemptIdx + 1].focus();
  } else if (exemptIdx === exemptFocusables.length - 1) {
    e.preventDefault();
    (firstContainerEl || firstExemptEl).focus();
  } else if (activeEl === lastContainerEl) {
    e.preventDefault();
    firstExemptEl.focus();
  } else if (!inContainer) {
    e.preventDefault();
    (firstContainerEl || firstExemptEl).focus();
  }
  return true;
}

const handleTrapKeyDown = (e, trapEntry) => {
  if (!e || handledEvents.has(e)) return;
  if (e.key !== "Tab" && e.key !== "Escape") return;
  pruneDisconnectedTraps();
  if (activeTrapStack.length === 0) return;

  const topTrap = activeTrapStack[activeTrapStack.length - 1];
  if (topTrap !== trapEntry) return;

  if (e.key === "Escape") {
    if (topTrap.getEscapeDeactivates() === false) {
      handledEvents.add(e);
      e.preventDefault();
      e.stopPropagation();
      return;
    }
    if (e.defaultPrevented) {
      handledEvents.add(e);
      return;
    }
    if (getTopEscapeEntryOrder() > (topTrap.order || 0)) {
      return;
    }
    const onEscape = topTrap.onEscape;
    if (typeof onEscape === "function") {
      handledEvents.add(e);
      e.preventDefault();
      e.stopPropagation();
      onEscape(e);
    }
    return;
  }

  const container = topTrap.getContainer();
  if (!container) return;

  // Tab / Shift+Tab containment applies only while the top trap is modal
  if (!topTrap.getModal()) return;
  trapTabFocus(e, container);
};

/**
 * Reactive dialog focus trap composable.
 *
 * Moves focus inside an overlay when opened, wraps Tab and Shift+Tab inside,
 * optionally closes on Escape (or blocks Escape when `escapeDeactivates: false`),
 * supports nested modal stacks, and restores focus to the trigger when closed.
 *
 * @param {import("vue").Ref<HTMLElement | null> | (() => HTMLElement | null)} targetRef
 * @param {Object} [options]
 * @param {import("vue").Ref<boolean> | (() => boolean) | boolean} [options.isOpen]
 * @param {(event: KeyboardEvent) => void} [options.onEscape]
 * @param {import("vue").Ref<boolean> | (() => boolean) | boolean} [options.escapeDeactivates=true]
 * @param {import("vue").Ref<HTMLElement | null> | (() => HTMLElement | null) | string} [options.initialFocus]
 * @param {boolean | (() => HTMLElement | null)} [options.restoreFocus=true]
 */
export function useFocusTrap(
  targetRef,
  isOpenOrOptions = {},
  maybeOptions = {}
) {
  const options =
    isRef(isOpenOrOptions) ||
    typeof isOpenOrOptions === "function" ||
    typeof isOpenOrOptions === "boolean"
      ? { ...(maybeOptions || {}), isOpen: isOpenOrOptions }
      : isOpenOrOptions || {};

  const hasExplicitIsOpen =
    options !== null &&
    typeof options === "object" &&
    Object.prototype.hasOwnProperty.call(options, "isOpen") &&
    options.isOpen !== undefined;

  let candidateTrigger =
    typeof document !== "undefined" ? document.activeElement : null;
  let candidateTriggerContext = snapshotTriggerContext(candidateTrigger);
  let previousActiveElement = null;
  let previousActiveContext = EMPTY_TRIGGER_CONTEXT;
  let isActive = false;
  let detachmentObserver = null;
  let observedContainer = null;
  let detachmentCheckPending = false;

  const getContainer = () => resolveOption(targetRef) || null;
  const getIsOpen = () =>
    hasExplicitIsOpen ? Boolean(resolveOption(options.isOpen)) : true;
  const getModal = () =>
    options.modal === undefined ? true : Boolean(resolveOption(options.modal));
  const getEscapeDeactivates = () =>
    options.escapeDeactivates === undefined
      ? true
      : Boolean(resolveOption(options.escapeDeactivates));

  const resolveInitialFocusTarget = (container) => {
    if (!container) return null;
    if (options.initialFocus) {
      const raw = resolveOption(options.initialFocus);
      const resolved =
        typeof raw === "string" ? container.querySelector(raw) : raw;
      if (
        resolved &&
        typeof resolved.focus === "function" &&
        !isElementInertOrHidden(resolved, container)
      ) {
        return resolved;
      }
    }
    const focusables = getFocusableElements(container);
    if (focusables.length > 0) {
      return focusables[0];
    }
    if (
      !isElementInertOrHidden(container, null) &&
      typeof container.focus === "function"
    ) {
      return container;
    }
    return null;
  };

  const focusIntoContainer = (container) => {
    if (!container || typeof document === "undefined") return false;
    if (
      document.activeElement &&
      document.activeElement !== container &&
      container.contains(document.activeElement) &&
      !isElementInertOrHidden(document.activeElement, container)
    ) {
      return true;
    }
    const target = resolveInitialFocusTarget(container);
    if (target) {
      target.focus();
      return document.activeElement === target;
    }
    return false;
  };

  const trapEntry = {
    getContainer,
    getModal,
    getEscapeDeactivates,
    get escapeDeactivates() {
      return getEscapeDeactivates();
    },
    onEscape: options.onEscape,
    wasConnected: false,
  };

  const onTrapKeyDown = (e) => {
    handleTrapKeyDown(e, trapEntry);
  };

  const disconnectDetachmentObserver = () => {
    if (detachmentObserver) {
      detachmentObserver.disconnect();
      detachmentObserver = null;
    }
    observedContainer = null;
  };

  const scheduleDetachmentFocusRecovery = () => {
    if (detachmentCheckPending) return;
    detachmentCheckPending = true;
    nextTick(async () => {
      await Promise.resolve();
      detachmentCheckPending = false;
      if (
        !isActive ||
        typeof document === "undefined" ||
        !getModal() ||
        activeTrapStack[activeTrapStack.length - 1] !== trapEntry
      ) {
        return;
      }
      const latestContainer = getContainer();
      if (
        !latestContainer ||
        (typeof document.contains === "function" &&
          !document.contains(latestContainer))
      ) {
        return;
      }
      const activeEl = document.activeElement;
      if (
        !activeEl ||
        activeEl === document.body ||
        activeEl === document.documentElement
      ) {
        focusIntoContainer(latestContainer);
      }
    });
  };

  const observeContainerDetachment = (container) => {
    if (
      !container ||
      !getModal() ||
      typeof MutationObserver !== "function" ||
      typeof container.querySelectorAll !== "function"
    ) {
      disconnectDetachmentObserver();
      return;
    }
    if (detachmentObserver && observedContainer === container) {
      return;
    }
    disconnectDetachmentObserver();
    try {
      const observer = new MutationObserver(() => {
        if (!isActive || typeof document === "undefined") return;
        const activeEl = document.activeElement;
        if (
          !activeEl ||
          activeEl === document.body ||
          activeEl === document.documentElement ||
          !container.contains(activeEl) ||
          isElementInertOrHidden(activeEl, container)
        ) {
          scheduleDetachmentFocusRecovery();
        }
      });
      observer.observe(container, DETACHMENT_OBSERVER_OPTIONS);
      detachmentObserver = observer;
      observedContainer = container;
    } catch {
      // Synthetic non-DOM test doubles are ignored gracefully; real DOM Nodes attach cleanly.
      disconnectDetachmentObserver();
    }
  };

  const syncContainerFocus = (container) => {
    if (!container) return;
    if (
      typeof document !== "undefined" &&
      typeof document.contains === "function" &&
      document.contains(container)
    ) {
      trapEntry.wasConnected = true;
    }
    observeContainerDetachment(container);
    reconcileBackgroundInert();
    focusIntoContainer(container);
    nextTick(() => {
      if (
        isActive &&
        activeTrapStack[activeTrapStack.length - 1] === trapEntry
      ) {
        const latestContainer = getContainer();
        if (latestContainer) {
          if (
            typeof document !== "undefined" &&
            typeof document.contains === "function" &&
            document.contains(latestContainer)
          ) {
            trapEntry.wasConnected = true;
          }
          observeContainerDetachment(latestContainer);
          reconcileBackgroundInert();
          focusIntoContainer(latestContainer);
        }
      }
    });
  };

  const activate = (container) => {
    if (isActive) return;
    if (!hasExplicitIsOpen && !container) return;
    isActive = true;
    trapEntry.wasConnected = Boolean(
      container &&
      typeof document !== "undefined" &&
      typeof document.contains === "function" &&
      document.contains(container)
    );

    if (typeof document !== "undefined") {
      const currentActive = document.activeElement;
      if (
        currentActive &&
        currentActive !== document.body &&
        (!container || !container.contains(currentActive))
      ) {
        previousActiveElement = currentActive;
        previousActiveContext = snapshotTriggerContext(currentActive);
      } else {
        previousActiveElement = candidateTrigger;
        previousActiveContext = candidateTriggerContext;
      }
    }

    trapEntry.order = nextOverlayOrder();
    activeTrapStack.push(trapEntry);
    if (container) {
      if (SUPPORTS_NATIVE_INERT_PROP) {
        container.inert = false;
      }
      if (typeof container.removeAttribute === "function") {
        container.removeAttribute("inert");
        if (container.getAttribute?.("aria-hidden") === "true") {
          container.removeAttribute("aria-hidden");
        }
      }
    }
    if (typeof document !== "undefined") {
      document.addEventListener("keydown", onTrapKeyDown);
    }
    if (typeof window !== "undefined") {
      window.addEventListener("keydown", onTrapKeyDown);
    }

    reconcileBackgroundInert();
    if (container) {
      syncContainerFocus(container);
    }
  };

  const resolveExternalFocusTarget = (source) => {
    if (!source || source === true || typeof document === "undefined") {
      return null;
    }
    const raw = resolveOption(source);
    if (!raw || raw === true) return null;
    const unwrapped = isRef(raw) ? raw.value : raw;
    if (!unwrapped) return null;
    if (typeof unwrapped === "string") {
      const queryRoot =
        typeof document.querySelector === "function" ? document : document.body;
      return typeof queryRoot?.querySelector === "function"
        ? queryRoot.querySelector(unwrapped)
        : null;
    }
    return unwrapped;
  };

  const isValidRestoreTarget = (el) => {
    if (
      !el ||
      typeof el.focus !== "function" ||
      typeof document === "undefined"
    ) {
      return false;
    }
    if (typeof document.contains === "function" && !document.contains(el)) {
      return false;
    }
    if (el.disabled || el.getAttribute?.("aria-disabled") === "true") {
      return false;
    }
    if (isElementInertOrHidden(el, null)) {
      return false;
    }
    return true;
  };

  const resolveParentTrapFocusTarget = (parentTrap) => {
    if (!parentTrap) return null;
    const parentContainer = parentTrap.getContainer?.();
    if (!parentContainer || typeof document === "undefined") return null;
    if (
      typeof document.contains === "function" &&
      !document.contains(parentContainer)
    ) {
      return null;
    }
    const focusables = getFocusableElements(parentContainer);
    if (focusables.length > 0) {
      return focusables[0];
    }
    if (
      !isElementInertOrHidden(parentContainer, null) &&
      typeof parentContainer.focus === "function"
    ) {
      return parentContainer;
    }
    return null;
  };

  const restoreFocusWithFallback = (
    capturedPrev,
    fallbackParentTrap,
    capturedPrevContext = EMPTY_TRIGGER_CONTEXT
  ) => {
    if (options.restoreFocus === false || typeof document === "undefined") {
      return false;
    }
    const activeParentTrap =
      activeTrapStack.length > 0
        ? activeTrapStack[activeTrapStack.length - 1]
        : fallbackParentTrap;

    const candidates = [
      resolveExternalFocusTarget(options.restoreFocus),
      capturedPrev,
      resolveExternalFocusTarget(options.fallbackFocus),
      resolveParentTrapFocusTarget(activeParentTrap),
    ];

    for (const candidate of candidates) {
      if (isValidRestoreTarget(candidate)) {
        candidate.focus();
        if (document.activeElement === candidate) {
          return true;
        }
      }
    }

    if (!activeParentTrap) {
      const staleTarget =
        resolveExternalFocusTarget(options.restoreFocus) || capturedPrev;
      const visibleFallback = resolveVisibleRestoreFallback(
        staleTarget,
        capturedPrevContext
      );
      if (visibleFallback && typeof visibleFallback.focus === "function") {
        visibleFallback.focus();
        if (document.activeElement === visibleFallback) {
          return true;
        }
      }
    }

    return false;
  };

  const deactivate = () => {
    if (!isActive) return;
    isActive = false;
    disconnectDetachmentObserver();

    if (typeof document !== "undefined") {
      document.removeEventListener("keydown", onTrapKeyDown);
    }
    if (typeof window !== "undefined") {
      window.removeEventListener("keydown", onTrapKeyDown);
    }

    const idx = activeTrapStack.lastIndexOf(trapEntry);
    if (idx !== -1) {
      activeTrapStack.splice(idx, 1);
    }

    reconcileBackgroundInert();

    const capturedPrev = previousActiveElement;
    const capturedPrevContext = previousActiveContext;
    const parentTrapSnapshot =
      activeTrapStack.length > 0
        ? activeTrapStack[activeTrapStack.length - 1]
        : null;
    previousActiveElement = null;
    previousActiveContext = EMPTY_TRIGGER_CONTEXT;

    if (options.restoreFocus !== false && typeof document !== "undefined") {
      const topModalContainer = getTopActiveModalContainer();
      const focusAlreadyInsideTopModal = Boolean(
        topModalContainer &&
        document.activeElement &&
        document.activeElement !== document.body &&
        topModalContainer.contains(document.activeElement) &&
        !isElementInertOrHidden(document.activeElement, topModalContainer)
      );
      if (!focusAlreadyInsideTopModal) {
        restoreFocusWithFallback(
          capturedPrev,
          parentTrapSnapshot,
          capturedPrevContext
        );
      }
      nextTick(() => {
        if (isActive || typeof document === "undefined") return;
        const current = document.activeElement;
        const latestTopModal = getTopActiveModalContainer();
        if (
          latestTopModal &&
          current &&
          current !== document.body &&
          latestTopModal.contains(current) &&
          !isElementInertOrHidden(current, latestTopModal)
        ) {
          return;
        }
        const lostToBodyOrInvalid =
          !current ||
          current === document.body ||
          !isValidRestoreTarget(current);
        if (lostToBodyOrInvalid) {
          restoreFocusWithFallback(
            capturedPrev,
            parentTrapSnapshot,
            capturedPrevContext
          );
        }
      });
    }
  };

  let stopOpenWatch = null;
  if (hasExplicitIsOpen) {
    stopOpenWatch = watch(
      () => getIsOpen(),
      (open, prevOpen) => {
        if (open && !prevOpen && typeof document !== "undefined") {
          if (
            document.activeElement &&
            document.activeElement !== document.body
          ) {
            candidateTrigger = document.activeElement;
            candidateTriggerContext = snapshotTriggerContext(candidateTrigger);
          }
        }
      },
      { flush: "sync", immediate: true }
    );
  }

  const stopActiveWatch = watch(
    () => {
      const open = getIsOpen();
      const container = getContainer();
      if (!open) return { active: false, container: null };
      if (hasExplicitIsOpen) return { active: true, container };
      return { active: Boolean(container), container };
    },
    (state, prevState) => {
      if (state.active) {
        if (!isActive) {
          activate(state.container);
        } else if (
          state.container &&
          state.container !== prevState?.container
        ) {
          syncContainerFocus(state.container);
        }
      } else if (isActive) {
        deactivate();
      }
    },
    { flush: "sync", immediate: true }
  );

  const stopModalWatch = watch(
    () => getModal(),
    (modal, prevModal) => {
      if (!isActive || modal === prevModal) return;
      const container = getContainer();
      observeContainerDetachment(container);
      reconcileBackgroundInert();
      if (
        modal &&
        container &&
        activeTrapStack[activeTrapStack.length - 1] === trapEntry
      ) {
        focusIntoContainer(container);
      }
    },
    { flush: "sync" }
  );

  if (getCurrentInstance()) {
    onMounted(() => {
      const container = getContainer();
      if (getIsOpen() && container && !isActive) {
        activate(container);
      }
    });

    onBeforeUnmount(() => {
      if (stopOpenWatch) stopOpenWatch();
      stopActiveWatch();
      stopModalWatch();
      deactivate();
    });
  } else if (getCurrentScope()) {
    onScopeDispose(() => {
      if (stopOpenWatch) stopOpenWatch();
      stopActiveWatch();
      stopModalWatch();
      deactivate();
    });
  }

  return {
    activate: () => activate(getContainer()),
    deactivate,
  };
}
