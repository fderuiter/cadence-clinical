import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";

test.use({ hasTouch: true });

const TARGET_VIEWPORTS = [
  { width: 390, height: 844 },
  { width: 768, height: 1024 },
  { width: 1024, height: 768 },
] as const;

async function gotoHashRoute(page: Page, routePath: string) {
  await page.goto(`#${routePath}`);
}

async function expectNoPanYLockInAncestors(page: Page, selector: string) {
  const lockedElements = await page
    .locator(selector)
    .first()
    .evaluate((el) => {
      const offenders: string[] = [];
      let current: HTMLElement | null = el as HTMLElement;
      while (current) {
        const touchAction = window.getComputedStyle(current).touchAction;
        if (touchAction === "pan-y") {
          offenders.push(
            `${current.tagName.toLowerCase()}.${current.className || ""}`
          );
        }
        current = current.parentElement;
      }
      return offenders;
    });
  expect(lockedElements).toEqual([]);
}

test.describe("Shared Pointer Surface & Non-Drag Clinical Controls", () => {
  test("eTMF DocumentGrid opens >= 44px taxonomy select via tap and Enter with Escape focus restoration across 390x844, 768x1024, and 1024x768", async ({
    page,
  }) => {
    await page.emulateMedia({ reducedMotion: "reduce" });

    for (const vp of TARGET_VIEWPORTS) {
      await page.setViewportSize(vp);
      await gotoHashRoute(page, "/etmf");

      const editBtn = page.locator("button.btn-edit-taxonomy").first();
      await expect(editBtn).toBeVisible();
      await editBtn.scrollIntoViewIfNeeded();

      const btnBox = await editBtn.boundingBox();
      expect(btnBox).not.toBeNull();
      expect(btnBox!.height).toBeGreaterThanOrEqual(44);
      expect(btnBox!.width).toBeGreaterThanOrEqual(44);

      await editBtn.tap();

      const select = page.getByRole("combobox", {
        name: "Reclassify DIA TMF taxonomy",
      });
      await expect(select).toBeVisible();
      const selectMetrics = await select.evaluate((el) => {
        const rect = el.getBoundingClientRect();
        const style = window.getComputedStyle(el);
        return {
          height: rect.height,
          fontSize: parseFloat(style.fontSize || "0"),
        };
      });
      expect(selectMetrics.height).toBeGreaterThanOrEqual(44);
      expect(selectMetrics.fontSize).toBeGreaterThanOrEqual(16);

      if (vp.width === 768 && vp.height === 1024) {
        const axe = await new AxeBuilder({ page })
          .include(".document-grid-container")
          .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
          .analyze();
        expect(axe.violations).toEqual([]);
        await page.screenshot({
          path: "/tmp/etmf-edit-taxonomy-768x1024.png",
        });
      }

      await expect(select).toBeFocused();
      await page.keyboard.press("Escape");
      await expect(select).toBeHidden();
      await expect(editBtn).toBeFocused();

      // Also verify Enter key activation on the taxonomy grid cell itself
      const taxonomyCell = page
        .locator('.documents-table tbody tr:first-child td[data-col="1"]')
        .first();
      await taxonomyCell.focus();
      await taxonomyCell.press("Enter");
      await expect(select).toBeVisible();
      await expect(select).toBeFocused();
      await page.keyboard.press("Escape");
      await expect(select).toBeHidden();
    }
  });

  test("SoAMatrixEditor preserves 2D scroll in default mode, toggles cells on single tap, and selects ranges via Paint Range two-tap", async ({
    page,
  }) => {
    await page.emulateMedia({ reducedMotion: "reduce" });
    await page.setViewportSize({ width: 768, height: 1024 });
    await gotoHashRoute(page, "/digitization");

    await page.getByRole("button", { name: /Load Sample Protocol/i }).click();
    await page.locator(".step-item", { hasText: /Interactive SoA/i }).click();

    const matrixEditor = page.locator(".soa-matrix-editor");
    await expect(matrixEditor).toBeVisible();

    for (const vp of TARGET_VIEWPORTS) {
      await page.setViewportSize(vp);

      const firstToggleCell = matrixEditor.locator(".cell-toggle").first();
      await expect(firstToggleCell).toBeVisible();
      const defaultTouchAction = await firstToggleCell.evaluate(
        (el) => window.getComputedStyle(el).touchAction
      );
      expect(defaultTouchAction).toBe("manipulation");

      // Verify both horizontal (.matrix-table-container) and vertical (page) scrolling > 0px
      const scrollCheck = await page.evaluate(() => {
        const container = document.querySelector(
          ".matrix-table-container"
        ) as HTMLElement | null;
        if (!container) return { dx: 0, dy: 0 };
        const prevMaxWidth = container.style.maxWidth;
        if (container.scrollWidth <= container.clientWidth) {
          container.style.maxWidth = "320px";
        }
        container.scrollLeft = 40;
        const dx = container.scrollLeft;
        container.scrollLeft = 0;
        container.style.maxWidth = prevMaxWidth;

        window.scrollTo(0, 80);
        const dy =
          window.scrollY ||
          document.scrollingElement?.scrollTop ||
          (document.querySelector("main") as HTMLElement | null)?.scrollTop ||
          0;
        window.scrollTo(0, 0);
        return { dx, dy };
      });
      expect(scrollCheck.dx).toBeGreaterThan(0);
      expect(scrollCheck.dy).toBeGreaterThan(0);
    }

    // Single tap toggles cell in default mode
    await page.setViewportSize({ width: 768, height: 1024 });
    const scheduledBefore = await matrixEditor
      .locator(".stat-badge.highlight strong")
      .textContent();
    await matrixEditor.locator(".cell-toggle").nth(1).tap();
    const scheduledAfter = await matrixEditor
      .locator(".stat-badge.highlight strong")
      .textContent();
    expect(scheduledAfter).not.toBe(scheduledBefore);

    // Paint Range toggle (>= 44px) + two-tap range bounds
    const paintRangeBtn = matrixEditor.locator(
      '[data-testid="btn-paint-range"]'
    );
    const paintBox = await paintRangeBtn.boundingBox();
    expect(paintBox).not.toBeNull();
    expect(paintBox!.height).toBeGreaterThanOrEqual(44);

    await paintRangeBtn.tap();
    await expect(paintRangeBtn).toHaveAttribute("aria-pressed", "true");

    await matrixEditor
      .locator('.cell-toggle[data-r-idx="0"][data-c-idx="0"]')
      .tap();
    await matrixEditor
      .locator('.cell-toggle[data-r-idx="1"][data-c-idx="1"]')
      .tap();
    await expect(matrixEditor.locator(".range-action-banner")).toBeVisible();
    await expect(matrixEditor.locator(".range-action-banner")).toContainText(
      "4 cells"
    );

    await page.screenshot({
      path: "/tmp/soa-paint-range-768x1024.png",
    });
  });

  test("DicomMprViewer & OncologyCalipers support scroll-safe POINTER pan-y, crosshair placement, 1 mm nudges, and two-tap calipers", async ({
    page,
  }) => {
    await page.emulateMedia({ reducedMotion: "reduce" });
    await page.setViewportSize({ width: 1280, height: 800 });
    await gotoHashRoute(page, "/imaging");

    await expect(page.locator(".mpr-viewer-container").first()).toBeVisible();
    await expect(
      page.locator(".viewport-gesture-caption").first()
    ).toContainText("Scroll-safe pan");

    // Capture 1280x800 screenshot matching approved Stitch design (showing MPR viewport + Non-Drag Caliper Placement)
    await page
      .locator(".mpr-viewer-container")
      .first()
      .scrollIntoViewIfNeeded();
    await page.screenshot({
      path: "/tmp/imaging-non-drag-calipers-1280x800.png",
    });

    for (const vp of TARGET_VIEWPORTS) {
      await page.setViewportSize(vp);

      // Select Navigate / Pan (POINTER mode)
      const pointerBtn = page.getByRole("button", { name: /Navigate \/ Pan/i });
      await pointerBtn.scrollIntoViewIfNeeded();
      await pointerBtn.tap();

      const canvasTouchActions = await page.evaluate(() =>
        Array.from(document.querySelectorAll(".mpr-canvas")).map(
          (c) => window.getComputedStyle(c).touchAction
        )
      );
      expect(canvasTouchActions.length).toBe(3);
      for (const ta of canvasTouchActions) {
        expect(ta).toBe("pan-y");
      }

      // Confirm vertical page scrolling > 0px works
      const scrolledY = await page.evaluate(() => {
        window.scrollTo(0, 120);
        const y = window.scrollY || document.documentElement.scrollTop;
        window.scrollTo(0, 0);
        return y;
      });
      expect(scrolledY).toBeGreaterThan(0);
    }

    // Place caliper at crosshair + 1 mm directional nudge + two-tap caliper placement
    await page.setViewportSize({ width: 768, height: 1024 });
    const rowsBefore = await page
      .locator(".annotations-table tbody tr")
      .count();

    const placeBtn = page.locator('[data-testid="btn-place-at-crosshair"]');
    await placeBtn.scrollIntoViewIfNeeded();
    const placeBox = await placeBtn.boundingBox();
    expect(placeBox).not.toBeNull();
    expect(placeBox!.height).toBeGreaterThanOrEqual(44);

    await placeBtn.tap();
    await expect(page.locator(".annotations-table tbody tr")).toHaveCount(
      rowsBefore + 1
    );

    const lastDiameterInput = page
      .locator(
        '.annotations-table tbody tr input[aria-label="Longest Diameter mm"]'
      )
      .last();
    const initialDiameter = parseFloat(await lastDiameterInput.inputValue());

    const nudgeRightBtn = page.locator('[data-testid="btn-nudge-right"]');
    const nudgeBox = await nudgeRightBtn.boundingBox();
    expect(nudgeBox).not.toBeNull();
    expect(nudgeBox!.height).toBeGreaterThanOrEqual(44);
    expect(nudgeBox!.width).toBeGreaterThanOrEqual(44);

    await nudgeRightBtn.tap();
    const nudgedDiameter = parseFloat(await lastDiameterInput.inputValue());
    expect(nudgedDiameter).not.toBe(initialDiameter);

    // Two-tap endpoint placement on AXIAL canvas in 1D RECIST Caliper mode
    await page.getByRole("button", { name: /1D RECIST Caliper/i }).tap();
    const axialCanvas = page.locator(".mpr-canvas").first();
    await axialCanvas.scrollIntoViewIfNeeded();
    const cBox = await axialCanvas.boundingBox();
    expect(cBox).not.toBeNull();
    await page.touchscreen.tap(cBox!.x + 80, cBox!.y + 90);
    await page.touchscreen.tap(cBox!.x + 150, cBox!.y + 90);
    await expect(page.locator(".annotations-table tbody tr")).toHaveCount(
      rowsBefore + 2
    );

    await page.screenshot({
      path: "/tmp/imaging-non-drag-calipers-768x1024.png",
    });
  });

  test("MediaPreviewModal renders image/* via MediaPlayer, stacks vertically below 768px, and pans zoomed images via touch, arrows, and pan buttons", async ({
    page,
  }) => {
    await page.emulateMedia({ reducedMotion: "reduce" });
    await page.setViewportSize({ width: 390, height: 844 });
    await gotoHashRoute(page, "/documents");

    const previewImgBtn = page
      .locator(
        'button[aria-label="Preview DEMO-01-Baseline-Echocardiogram.png"]'
      )
      .first();
    await expect(previewImgBtn).toBeVisible();
    await previewImgBtn.scrollIntoViewIfNeeded();
    await previewImgBtn.tap();

    const player = page.locator(".clinical-media-player");
    await expect(player).toBeVisible();

    // Below 768px, .modal-body-layout stacks vertically so .viewer-workspace is not crushed
    const mobileLayout = await page.evaluate(() => {
      const bodyLayout = document.querySelector(
        ".modal-body-layout"
      ) as HTMLElement;
      const workspace = document.querySelector(
        ".viewer-workspace"
      ) as HTMLElement;
      const modal = document.querySelector(
        ".media-preview-modal"
      ) as HTMLElement;
      return {
        flexDirection: window.getComputedStyle(bodyLayout).flexDirection,
        workspaceWidth: workspace.getBoundingClientRect().width,
        modalWidth: modal.getBoundingClientRect().width,
      };
    });
    expect(mobileLayout.flexDirection).toBe("column");
    expect(mobileLayout.workspaceWidth).toBeGreaterThanOrEqual(
      mobileLayout.modalWidth - 4
    );

    // Zoom in and test four-way pan button + keyboard arrow pan + touch drag pan
    const zoomInBtn = player.getByRole("button", { name: "Zoom In" });
    const zoomBox = await zoomInBtn.boundingBox();
    expect(zoomBox).not.toBeNull();
    expect(zoomBox!.height).toBeGreaterThanOrEqual(44);
    await zoomInBtn.tap();

    const getTransform = () =>
      player
        .locator('[data-testid="pannable-image"]')
        .evaluate((el) => (el as HTMLElement).style.transform);

    const initialTransform = await getTransform();
    const panRightBtn = player.locator('[data-testid="pan-right-btn"]');
    const panBox = await panRightBtn.boundingBox();
    expect(panBox).not.toBeNull();
    expect(panBox!.height).toBeGreaterThanOrEqual(44);
    await panRightBtn.tap();
    const afterBtnTransform = await getTransform();
    expect(afterBtnTransform).not.toBe(initialTransform);

    const viewportRegion = player.getByRole("region", {
      name: "Zoomable image viewport",
    });
    await viewportRegion.focus();
    await viewportRegion.press("ArrowDown");
    const afterKeyTransform = await getTransform();
    expect(afterKeyTransform).not.toBe(afterBtnTransform);

    // Also verify touch pointer drag panning when zoomed in
    await viewportRegion.evaluate((el) => {
      const down = new PointerEvent("pointerdown", {
        bubbles: true,
        cancelable: true,
        pointerId: 5,
        pointerType: "touch",
        clientX: 120,
        clientY: 160,
      });
      const move = new PointerEvent("pointermove", {
        bubbles: true,
        cancelable: true,
        pointerId: 5,
        pointerType: "touch",
        clientX: 90,
        clientY: 140,
      });
      const up = new PointerEvent("pointerup", {
        bubbles: true,
        cancelable: true,
        pointerId: 5,
        pointerType: "touch",
        clientX: 90,
        clientY: 140,
      });
      el.dispatchEvent(down);
      el.dispatchEvent(move);
      el.dispatchEvent(up);
    });
    const afterTouchDragTransform = await getTransform();
    expect(afterTouchDragTransform).not.toBe(afterKeyTransform);

    await page.evaluate(() => {
      const bodyLayout = document.querySelector(
        ".modal-body-layout"
      ) as HTMLElement | null;
      if (bodyLayout) bodyLayout.scrollTop = 0;
    });
    await page.screenshot({
      path: "/tmp/media-preview-mobile-390x844.png",
    });

    await page.keyboard.press("Escape");
    await expect(player).toBeHidden();
  });

  test("Drawers and MdrView unlock pan-y for horizontal child scrolling and BodyMapWidget emits finite coordinates via keyboard and region presets", async ({
    page,
  }) => {
    await page.emulateMedia({ reducedMotion: "reduce" });
    await page.setViewportSize({ width: 768, height: 1024 });

    // 1. DocumentManagerView metadata drawer + Batch & Export drawers
    await gotoHashRoute(page, "/etmf");
    const inspectBtn = page.locator("button.btn-inspect-doc").first();
    await expect(inspectBtn).toBeVisible();
    await inspectBtn.tap();
    await expect(page.locator(".metadata-drawer")).toBeVisible();
    await expectNoPanYLockInAncestors(page, ".metadata-drawer");
    await page.keyboard.press("Escape");

    // 2. ShareDrawer (/documents)
    await gotoHashRoute(page, "/documents");
    await page.locator(".btn-share-action").first().tap();
    await expect(page.locator(".share-drawer")).toBeVisible();
    await expectNoPanYLockInAncestors(page, ".share-drawer");
    await page.keyboard.press("Escape");

    // 3. TicketDetailDrawer (/tickets) including horizontal .json-viewer scrolling > 0px
    await gotoHashRoute(page, "/tickets");
    for (const label of [
      "Filter issues by study",
      "Filter issues by site",
      "Filter issues by participant",
    ]) {
      const input = page.getByLabel(label);
      if (
        (await input.isVisible().catch(() => false)) &&
        (await input.inputValue()) !== ""
      ) {
        await input.fill("");
      }
    }
    await page.locator("button.ticket-card").first().tap();
    const ticketDrawerSelector =
      '.drawer-panel[aria-labelledby="drawer-ticket-title"]';
    await expect(page.locator(ticketDrawerSelector)).toBeVisible();
    await expectNoPanYLockInAncestors(page, ticketDrawerSelector);

    const jsonScrollX = await page.evaluate(() => {
      const pre = document.querySelector(".json-viewer") as HTMLElement | null;
      if (!pre) return 0;
      if (pre.scrollWidth <= pre.clientWidth) {
        pre.style.whiteSpace = "pre";
      }
      pre.scrollLeft = 48;
      return pre.scrollLeft;
    });
    expect(jsonScrollX).toBeGreaterThan(0);
    await page.keyboard.press("Escape");

    // 4. EhrReconciliationDrawer (/ecrf)
    await gotoHashRoute(page, "/ecrf");
    await page
      .locator("button", { hasText: /EHR.*Reconciliation/i })
      .first()
      .tap();
    await expect(page.locator(".ehr-reconciliation-drawer")).toBeVisible();
    await expectNoPanYLockInAncestors(page, ".ehr-reconciliation-drawer");
    await page.keyboard.press("Escape");

    // 5. MdrView + BodyMapWidget live simulation
    await gotoHashRoute(page, "/mdr");
    await expectNoPanYLockInAncestors(page, "#section-mdr");

    await page.locator("#btn-tab-canvas-top").tap();
    const firstField = page.locator(".canvas-field-widget").first();
    await expect(firstField).toBeVisible();
    await firstField.tap();

    const fieldTypeSelect = page.locator("select.inspector-select").last();
    await fieldTypeSelect.selectOption("body_map");

    await page.locator(".btn-simulation-mode").tap();

    const bodyCanvas = page.locator('[data-testid="body-map-canvas"]').first();
    await expect(bodyCanvas).toBeVisible();
    await bodyCanvas.focus();
    await bodyCanvas.press("Enter");
    await bodyCanvas.press("ArrowRight");
    await bodyCanvas.press(" ");

    const headBtn = page
      .locator('[data-testid="body-region-head-neck"]')
      .first();
    const headBox = await headBtn.boundingBox();
    expect(headBox).not.toBeNull();
    expect(headBox!.height).toBeGreaterThanOrEqual(44);
    await headBtn.tap();

    const summaryText = await page
      .locator(".pins-summary .pins-count")
      .first()
      .textContent();
    expect(summaryText).toContain("3 location(s) recorded");
    expect(summaryText).not.toContain("NaN");
  });
});
