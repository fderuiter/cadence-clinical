import { computed, ref, unref } from "vue";

function resolveOption(option, arg, fallback) {
  if (typeof option === "function") {
    return option(arg);
  }
  const val = unref(option);
  return val !== undefined && val !== null ? val : fallback;
}

function toFiniteNumber(value, fallback = 0) {
  const num = typeof value === "number" ? value : Number(value);
  return Number.isFinite(num) ? num : fallback;
}

function clampAndRound(value, min, max, precision) {
  let clamped = value;
  if (Number.isFinite(min)) {
    clamped = Math.max(min, clamped);
  }
  if (Number.isFinite(max)) {
    clamped = Math.min(max, clamped);
  }
  if (typeof precision === "number" && precision >= 0) {
    const factor = 10 ** precision;
    clamped = Math.round(clamped * factor) / factor;
  }
  return Object.is(clamped, -0) ? 0 : clamped;
}

function extractClientPoint(event) {
  if (!event) {
    return { x: 0, y: 0 };
  }
  if (
    typeof event.clientX === "number" &&
    Number.isFinite(event.clientX) &&
    typeof event.clientY === "number" &&
    Number.isFinite(event.clientY)
  ) {
    return { x: event.clientX, y: event.clientY };
  }
  if (event.touches && event.touches.length > 0) {
    return {
      x: toFiniteNumber(event.touches[0].clientX, 0),
      y: toFiniteNumber(event.touches[0].clientY, 0),
    };
  }
  if (event.changedTouches && event.changedTouches.length > 0) {
    return {
      x: toFiniteNumber(event.changedTouches[0].clientX, 0),
      y: toFiniteNumber(event.changedTouches[0].clientY, 0),
    };
  }
  return { x: 0, y: 0 };
}

/**
 * Shared pointer, mode-scoped touch-action, two-tap range/endpoint,
 * and bounded keyboard step composable for accessible clinical surfaces.
 *
 * Satisfies WCAG 2.2 SC 2.5.7 (Dragging Movements) and SC 2.1.1 (Keyboard)
 * without trapping native two-axis touch scrolling or pinch-zoom.
 */
export function usePointerSurface(options = {}) {
  const {
    mode = "scroll",
    idleTouchAction = "manipulation",
    activeTouchAction = "none",
    dragThresholdPx = 4,
    capturePointer = true,
    canStartDrag = () => true,
    preventDefaultOnDrag = false,
    onDragStart = null,
    onDragMove = null,
    onDragEnd = null,
    onTap = null,
    onAnchorSet = null,
    onRangeComplete = null,
  } = options;

  const isDragging = ref(false);
  const activePointerId = ref(null);
  const pointerType = ref(null);
  const startPoint = ref(null);
  const lastPoint = ref(null);
  const delta = ref({ dx: 0, dy: 0 });
  const totalDelta = ref({ dx: 0, dy: 0 });
  const hasMoved = ref(false);
  const pendingAnchor = ref(null);

  let capturedTarget = null;
  let tapCandidate = null;

  const resolvedMode = computed(() => {
    return String(resolveOption(mode, undefined, "scroll"));
  });

  const touchAction = computed(() => {
    const currentMode = resolvedMode.value;
    if (isDragging.value) {
      return String(resolveOption(activeTouchAction, currentMode, "none"));
    }
    return String(resolveOption(idleTouchAction, currentMode, "manipulation"));
  });

  const surfaceStyle = computed(() => ({
    touchAction: touchAction.value,
  }));

  function releaseCaptureSafely(pointerId) {
    const target = capturedTarget;
    capturedTarget = null;
    if (!target || pointerId === null || pointerId === undefined) {
      return;
    }
    try {
      if (
        typeof target.hasPointerCapture !== "function" ||
        target.hasPointerCapture(pointerId)
      ) {
        target.releasePointerCapture?.(pointerId);
      }
    } catch {
      // Ignore release errors when element unmounted or synthetic event lacked capture
    }
  }

  function buildPayload(point, extra = {}) {
    return {
      x: point.x,
      y: point.y,
      startPoint: startPoint.value ? { ...startPoint.value } : { ...point },
      lastPoint: lastPoint.value ? { ...lastPoint.value } : { ...point },
      dx: delta.value.dx,
      dy: delta.value.dy,
      totalDx: totalDelta.value.dx,
      totalDy: totalDelta.value.dy,
      hasMoved: hasMoved.value,
      pointerId: activePointerId.value,
      pointerType: pointerType.value,
      mode: resolvedMode.value,
      ...extra,
    };
  }

  function onPointerDown(event) {
    if (typeof event?.button === "number" && event.button > 0) {
      return;
    }

    const point = extractClientPoint(event);
    const pType =
      typeof event?.pointerType === "string" && event.pointerType
        ? event.pointerType
        : event?.touches || event?.changedTouches
          ? "touch"
          : "mouse";
    const pId =
      typeof event?.pointerId === "number" && Number.isFinite(event.pointerId)
        ? event.pointerId
        : null;

    tapCandidate = {
      point,
      pointerId: pId,
      pointerType: pType,
      moved: false,
    };

    const stateSnapshot = {
      mode: resolvedMode.value,
      pointerType: pType,
      pointerId: pId,
      point,
    };

    if (!canStartDrag(event, stateSnapshot)) {
      return;
    }

    isDragging.value = true;
    activePointerId.value = pId;
    pointerType.value = pType;
    startPoint.value = { ...point };
    lastPoint.value = { ...point };
    delta.value = { dx: 0, dy: 0 };
    totalDelta.value = { dx: 0, dy: 0 };
    hasMoved.value = false;

    const shouldPrevent =
      typeof preventDefaultOnDrag === "function"
        ? preventDefaultOnDrag(event, stateSnapshot)
        : Boolean(unref(preventDefaultOnDrag));
    if (shouldPrevent) {
      event?.preventDefault?.();
    }

    const shouldCapture =
      typeof capturePointer === "function"
        ? capturePointer(event, stateSnapshot)
        : Boolean(unref(capturePointer));
    if (shouldCapture && pId !== null) {
      const target = event?.currentTarget || event?.target || null;
      if (target && typeof target.setPointerCapture === "function") {
        try {
          target.setPointerCapture(pId);
          capturedTarget = target;
        } catch {
          capturedTarget = null;
        }
      }
    }

    onDragStart?.(buildPayload(point), event);
  }

  function onPointerMove(event) {
    const point = extractClientPoint(event);
    const pId =
      typeof event?.pointerId === "number" && Number.isFinite(event.pointerId)
        ? event.pointerId
        : null;

    if (
      tapCandidate &&
      (tapCandidate.pointerId === null ||
        pId === null ||
        tapCandidate.pointerId === pId)
    ) {
      const tapDist = Math.hypot(
        point.x - tapCandidate.point.x,
        point.y - tapCandidate.point.y
      );
      if (tapDist >= dragThresholdPx) {
        tapCandidate.moved = true;
      }
    }

    if (!isDragging.value) {
      return;
    }
    if (
      activePointerId.value !== null &&
      pId !== null &&
      pId !== activePointerId.value
    ) {
      return;
    }

    const prev = lastPoint.value || point;
    const origin = startPoint.value || point;
    const dx = point.x - prev.x;
    const dy = point.y - prev.y;
    const totalDx = point.x - origin.x;
    const totalDy = point.y - origin.y;

    lastPoint.value = { ...point };
    delta.value = { dx, dy };
    totalDelta.value = { dx: totalDx, dy: totalDy };

    if (!hasMoved.value && Math.hypot(totalDx, totalDy) >= dragThresholdPx) {
      hasMoved.value = true;
    }

    onDragMove?.(buildPayload(point), event);
  }

  function onPointerUp(event) {
    const point = extractClientPoint(event);
    const pId =
      typeof event?.pointerId === "number" && Number.isFinite(event.pointerId)
        ? event.pointerId
        : null;

    const candidate = tapCandidate;
    const matchesTapPointer =
      candidate &&
      (candidate.pointerId === null ||
        pId === null ||
        candidate.pointerId === pId);
    const isTapGesture =
      Boolean(matchesTapPointer) &&
      !candidate.moved &&
      Math.hypot(point.x - candidate.point.x, point.y - candidate.point.y) <
        dragThresholdPx;

    if (isDragging.value) {
      if (
        activePointerId.value !== null &&
        pId !== null &&
        pId !== activePointerId.value
      ) {
        return;
      }
      const prevPoint = lastPoint.value || point;
      const origin = startPoint.value || point;
      delta.value = { dx: point.x - prevPoint.x, dy: point.y - prevPoint.y };
      totalDelta.value = { dx: point.x - origin.x, dy: point.y - origin.y };
      lastPoint.value = { ...point };

      releaseCaptureSafely(activePointerId.value ?? pId);
      const endPayload = buildPayload(point, { cancelled: false });
      isDragging.value = false;
      activePointerId.value = null;
      onDragEnd?.(endPayload, event);
    }

    tapCandidate = null;
    if (isTapGesture && candidate) {
      onTap?.(
        {
          x: point.x,
          y: point.y,
          pointerId: candidate.pointerId,
          pointerType: candidate.pointerType,
          mode: resolvedMode.value,
        },
        event
      );
    }
  }

  function onPointerCancel(event) {
    const point = lastPoint.value || extractClientPoint(event);
    const pId = activePointerId.value ?? event?.pointerId ?? null;
    tapCandidate = null;
    releaseCaptureSafely(pId);

    if (isDragging.value) {
      const cancelPayload = buildPayload(point, { cancelled: true });
      isDragging.value = false;
      activePointerId.value = null;
      onDragEnd?.(cancelPayload, event);
    }
  }

  function cancelDrag() {
    tapCandidate = null;
    releaseCaptureSafely(activePointerId.value);
    isDragging.value = false;
    activePointerId.value = null;
    hasMoved.value = false;
  }

  function selectTwoTapPoint(point) {
    if (pendingAnchor.value === null) {
      pendingAnchor.value = point;
      onAnchorSet?.(point);
      return { completed: false, start: point, end: null };
    }
    const start = pendingAnchor.value;
    pendingAnchor.value = null;
    const range = { start, end: point };
    onRangeComplete?.(range);
    return { completed: true, start, end: point };
  }

  function clearAnchor() {
    pendingAnchor.value = null;
  }

  function stepValue(current, stepDelta, bounds = {}) {
    const min =
      typeof bounds.min === "number" && Number.isFinite(bounds.min)
        ? bounds.min
        : -Infinity;
    const max =
      typeof bounds.max === "number" && Number.isFinite(bounds.max)
        ? bounds.max
        : Infinity;
    const defaultFallback =
      Number.isFinite(min) && Number.isFinite(max) ? (min + max) / 2 : 0;
    const fallback = toFiniteNumber(bounds.fallback, defaultFallback);
    const base = toFiniteNumber(current, fallback);
    const deltaNum = toFiniteNumber(stepDelta, 0);
    return clampAndRound(base + deltaNum, min, max, bounds.precision);
  }

  function mapArrowKeyToDelta(key, step = 1, keyOptions = {}) {
    const unit = toFiniteNumber(step, 1);
    const ySign = keyOptions.invertY ? -1 : 1;
    switch (key) {
      case "ArrowLeft":
      case "left":
        return { dx: -unit, dy: 0 };
      case "ArrowRight":
      case "right":
        return { dx: unit, dy: 0 };
      case "ArrowUp":
      case "up":
        return { dx: 0, dy: -unit * ySign };
      case "ArrowDown":
      case "down":
        return { dx: 0, dy: unit * ySign };
      default:
        return null;
    }
  }

  function stepPoint2D(point, deltaOrDirection, bounds = {}) {
    const step = toFiniteNumber(bounds.step, 1);
    const resolvedDelta =
      typeof deltaOrDirection === "string"
        ? mapArrowKeyToDelta(deltaOrDirection, step, bounds) || { dx: 0, dy: 0 }
        : {
            dx: toFiniteNumber(deltaOrDirection?.dx, 0),
            dy: toFiniteNumber(deltaOrDirection?.dy, 0),
          };

    const nextX = stepValue(point?.x, resolvedDelta.dx, {
      min: bounds.minX,
      max: bounds.maxX,
      fallback: bounds.fallbackX,
      precision: bounds.precision,
    });
    const nextY = stepValue(point?.y, resolvedDelta.dy, {
      min: bounds.minY,
      max: bounds.maxY,
      fallback: bounds.fallbackY,
      precision: bounds.precision,
    });

    return { x: nextX, y: nextY };
  }

  const pointerListeners = {
    pointerdown: onPointerDown,
    pointermove: onPointerMove,
    pointerup: onPointerUp,
    pointercancel: onPointerCancel,
  };

  return {
    isDragging,
    activePointerId,
    pointerType,
    startPoint,
    lastPoint,
    delta,
    totalDelta,
    hasMoved,
    pendingAnchor,
    resolvedMode,
    touchAction,
    surfaceStyle,
    onPointerDown,
    onPointerMove,
    onPointerUp,
    onPointerCancel,
    cancelDrag,
    selectTwoTapPoint,
    clearAnchor,
    stepValue,
    mapArrowKeyToDelta,
    stepPoint2D,
    pointerListeners,
  };
}
