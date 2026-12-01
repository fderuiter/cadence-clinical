import { describe, expect, it, vi } from "vitest";
import { ref } from "vue";
import { usePointerSurface } from "../index.js";

describe("usePointerSurface", () => {
  it("resolves mode-scoped touch-action between idle scrolling and active drag capture", () => {
    const mode = ref("POINTER");
    const surface = usePointerSurface({
      mode,
      idleTouchAction: (m) => (m === "POINTER" ? "pan-y" : "none"),
      activeTouchAction: "none",
      canStartDrag: (event, state) =>
        state.mode !== "POINTER" || event.pointerType !== "touch",
    });

    expect(surface.touchAction.value).toBe("pan-y");
    expect(surface.surfaceStyle.value).toEqual({ touchAction: "pan-y" });

    // Touch swipe in POINTER mode does not capture or start drag
    const touchTarget = {
      setPointerCapture: vi.fn(),
      releasePointerCapture: vi.fn(),
      hasPointerCapture: vi.fn(() => false),
    };
    surface.onPointerDown({
      pointerId: 7,
      pointerType: "touch",
      clientX: 100,
      clientY: 120,
      currentTarget: touchTarget,
    });
    expect(surface.isDragging.value).toBe(false);
    expect(touchTarget.setPointerCapture).not.toHaveBeenCalled();

    // Switching to CALIPER mode enables pointer capture and active drag
    mode.value = "CALIPER_RECIST";
    expect(surface.touchAction.value).toBe("none");

    const capturedTarget = {
      setPointerCapture: vi.fn(),
      releasePointerCapture: vi.fn(),
      hasPointerCapture: vi.fn(() => true),
    };
    surface.onPointerDown({
      pointerId: 8,
      pointerType: "touch",
      clientX: 40,
      clientY: 50,
      currentTarget: capturedTarget,
    });
    expect(surface.isDragging.value).toBe(true);
    expect(capturedTarget.setPointerCapture).toHaveBeenCalledWith(8);

    surface.onPointerMove({
      pointerId: 8,
      pointerType: "touch",
      clientX: 70,
      clientY: 90,
    });
    expect(surface.hasMoved.value).toBe(true);
    expect(surface.totalDelta.value).toEqual({ dx: 30, dy: 40 });

    surface.onPointerUp({
      pointerId: 8,
      pointerType: "touch",
      clientX: 70,
      clientY: 90,
    });
    expect(surface.isDragging.value).toBe(false);
    expect(capturedTarget.releasePointerCapture).toHaveBeenCalledWith(8);
  });

  it("distinguishes single-tap gestures from drags and cancels taps on pointercancel", () => {
    const onTap = vi.fn();
    const onDragEnd = vi.fn();
    const surface = usePointerSurface({
      canStartDrag: () => false,
      dragThresholdPx: 6,
      onTap,
      onDragEnd,
    });

    // Clean tap within threshold fires onTap
    surface.onPointerDown({
      pointerId: 1,
      pointerType: "touch",
      clientX: 50,
      clientY: 60,
    });
    surface.onPointerUp({
      pointerId: 1,
      pointerType: "touch",
      clientX: 52,
      clientY: 61,
    });
    expect(onTap).toHaveBeenCalledTimes(1);
    expect(onTap).toHaveBeenCalledWith(
      expect.objectContaining({ x: 52, y: 61, pointerType: "touch" }),
      expect.any(Object)
    );

    // Browser scroll takeover (pointercancel) suppresses tap
    surface.onPointerDown({
      pointerId: 2,
      pointerType: "touch",
      clientX: 50,
      clientY: 60,
    });
    surface.onPointerCancel({
      pointerId: 2,
      pointerType: "touch",
    });
    surface.onPointerUp({
      pointerId: 2,
      pointerType: "touch",
      clientX: 50,
      clientY: 60,
    });
    expect(onTap).toHaveBeenCalledTimes(1);
    expect(onDragEnd).not.toHaveBeenCalled();
  });

  it("supports two-tap anchor and range completion with explicit reset", () => {
    const onAnchorSet = vi.fn();
    const onRangeComplete = vi.fn();
    const surface = usePointerSurface({
      onAnchorSet,
      onRangeComplete,
    });

    const first = surface.selectTwoTapPoint({ row: 1, col: 2 });
    expect(first).toEqual({
      completed: false,
      start: { row: 1, col: 2 },
      end: null,
    });
    expect(surface.pendingAnchor.value).toEqual({ row: 1, col: 2 });
    expect(onAnchorSet).toHaveBeenCalledWith({ row: 1, col: 2 });

    const second = surface.selectTwoTapPoint({ row: 4, col: 5 });
    expect(second).toEqual({
      completed: true,
      start: { row: 1, col: 2 },
      end: { row: 4, col: 5 },
    });
    expect(surface.pendingAnchor.value).toBeNull();
    expect(onRangeComplete).toHaveBeenCalledWith({
      start: { row: 1, col: 2 },
      end: { row: 4, col: 5 },
    });

    surface.selectTwoTapPoint({ row: 0, col: 0 });
    surface.clearAnchor();
    expect(surface.pendingAnchor.value).toBeNull();
  });

  it("computes bounded finite 1D and 2D keyboard steps and prevents NaN coordinates", () => {
    const surface = usePointerSurface();

    // Non-finite input falls back cleanly to bounded midpoint
    expect(
      surface.stepValue(Number.NaN, 0, { min: 0, max: 100, precision: 1 })
    ).toBe(50);

    const p1 = surface.stepPoint2D(
      { x: undefined, y: Number.NaN },
      "ArrowRight",
      {
        step: 5,
        minX: 0,
        maxX: 100,
        minY: 0,
        maxY: 100,
        precision: 1,
      }
    );
    expect(p1).toEqual({ x: 55, y: 50 });

    const clamped = surface.stepPoint2D({ x: 98, y: 2 }, "ArrowUp", {
      step: 5,
      minX: 0,
      maxX: 100,
      minY: 0,
      maxY: 100,
      precision: 1,
    });
    expect(clamped).toEqual({ x: 98, y: 0 });

    const ignored = surface.mapArrowKeyToDelta("Enter", 5);
    expect(ignored).toBeNull();
  });

  it("ignores secondary mouse buttons and mismatched pointer IDs and supports cancelDrag", () => {
    const onDragEnd = vi.fn();
    const surface = usePointerSurface({ onDragEnd });

    surface.onPointerDown({ button: 2, clientX: 10, clientY: 10 });
    expect(surface.isDragging.value).toBe(false);

    surface.onPointerDown({
      pointerId: 11,
      touches: [{ clientX: 20, clientY: 30 }],
    });
    expect(surface.isDragging.value).toBe(true);

    // Mismatched pointerId is ignored
    surface.onPointerMove({ pointerId: 99, clientX: 80, clientY: 80 });
    expect(surface.totalDelta.value).toEqual({ dx: 0, dy: 0 });

    surface.cancelDrag();
    expect(surface.isDragging.value).toBe(false);
  });
});

describe("custom-vue/no-pointer-scroll-traps ESLint rule", () => {
  it("flags unguarded @dblclick, @touch*.prevent, and ancestor touch-action: pan-y while allowing usePointerSurface bindings", async () => {
    const { Linter } = await import("eslint");
    const vueParser = await import("vue-eslint-parser");
    const { noPointerScrollTrapsRule } =
      await import("../../../scripts/eslint/rules/no-pointer-scroll-traps.mjs");

    const linter = new Linter({ configType: "flat" });
    const config = [
      {
        files: ["**/*.vue"],
        languageOptions: { parser: vueParser },
        plugins: {
          "custom-vue": {
            rules: { "no-pointer-scroll-traps": noPointerScrollTrapsRule },
          },
        },
        rules: { "custom-vue/no-pointer-scroll-traps": "error" },
      },
    ];

    const badMessages = linter.verify(
      `<template>
        <td @dblclick="edit">Cell</td>
        <canvas @touchmove.prevent="drag" />
      </template>
      <style scoped>
      .drawer-body { touch-action: pan-y; }
      </style>`,
      config,
      "apps/web/src/components/ExampleTrap.vue"
    );
    expect(badMessages.map((m) => m.messageId)).toEqual([
      "unguardedDblclick",
      "touchPreventDefault",
      "ancestorTouchActionPanY",
    ]);

    const cleanMessages = linter.verify(
      `<template>
        <td>
          <button type="button" @click="edit">Edit taxonomy</button>
        </td>
        <canvas :style="surfaceStyle" @pointerdown="onPointerDown" />
      </template>
      <style scoped>
      .drawer-body { overflow-y: auto; }
      </style>`,
      config,
      "apps/web/src/components/CleanSurface.vue"
    );
    expect(cleanMessages).toEqual([]);
  });
});
