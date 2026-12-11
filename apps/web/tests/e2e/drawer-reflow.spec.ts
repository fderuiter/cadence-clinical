import { test, expect, type Page, type Locator } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";

interface TargetViewport {
  width: number;
  height: number;
  minBodyHeight: number;
  isShortViewport: boolean;
  isMobileBottomSheet: boolean;
}

const TARGET_VIEWPORTS: readonly TargetViewport[] = [
  {
    width: 320,
    height: 640,
    minBodyHeight: 120,
    isShortViewport: false,
    isMobileBottomSheet: true,
  },
  {
    width: 390,
    height: 844,
    minBodyHeight: 120,
    isShortViewport: false,
    isMobileBottomSheet: true,
  },
  {
    width: 768,
    height: 1024,
    minBodyHeight: 160,
    isShortViewport: false,
    isMobileBottomSheet: false,
  },
  {
    width: 1024,
    height: 768,
    minBodyHeight: 160,
    isShortViewport: false,
    isMobileBottomSheet: false,
  },
  {
    width: 1024,
    height: 416,
    minBodyHeight: 120,
    isShortViewport: true,
    isMobileBottomSheet: false,
  },
];

async function gotoHashRoute(page: Page, routePath: string) {
  await page.goto(`#${routePath}`);
}

async function expectZeroAxeViolations(
  page: Page,
  includeSelector: string,
  label: string
) {
  const results = await new AxeBuilder({ page })
    .include(includeSelector)
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
    .analyze();
  expect(
    results.violations,
    `${label}: zero axe-core WCAG 2.2 AA violations`
  ).toEqual([]);
}

async function expectElementScrollableIntoViewport(
  locator: Locator,
  viewportWidth: number,
  viewportHeight: number,
  label: string
) {
  await expect(locator, `${label}: element visible`).toBeVisible();
  await locator.scrollIntoViewIfNeeded();
  const box = await locator.boundingBox();
  expect(box, `${label}: bounding box present`).not.toBeNull();
  expect(
    box!.y,
    `${label}: top (${box!.y}) >= 0 inside ${viewportWidth}x${viewportHeight}`
  ).toBeGreaterThanOrEqual(-1);
  expect(
    box!.y + box!.height,
    `${label}: bottom (${box!.y + box!.height}) <= ${viewportHeight}`
  ).toBeLessThanOrEqual(viewportHeight + 1.5);
  expect(
    box!.x,
    `${label}: left (${box!.x}) >= 0 inside ${viewportWidth}x${viewportHeight}`
  ).toBeGreaterThanOrEqual(-1);
  expect(
    box!.x + box!.width,
    `${label}: right (${box!.x + box!.width}) <= ${viewportWidth}`
  ).toBeLessThanOrEqual(viewportWidth + 1.5);
}

async function verifyDrawerAcrossTargetViewports(
  page: Page,
  panelSelector: string,
  drawerName: string
) {
  const panel = page.locator(panelSelector).first();
  await expect(panel, `${drawerName}: drawer panel visible`).toBeVisible();
  await expect(panel).toHaveClass(/clinical-drawer-panel/);
  await expect(panel).toHaveAttribute("aria-modal", "true");

  // Verify parent .clinical-drawer-backdrop is position: fixed (not static)
  const backdropPosition = await panel.evaluate((el) => {
    const backdrop = el.closest(".clinical-drawer-backdrop");
    return backdrop ? window.getComputedStyle(backdrop).position : null;
  });
  expect(
    backdropPosition,
    `${drawerName}: .clinical-drawer-backdrop must mount as position: fixed`
  ).toBe("fixed");

  await expectZeroAxeViolations(page, panelSelector, drawerName);

  for (const vp of TARGET_VIEWPORTS) {
    await page.setViewportSize({ width: vp.width, height: vp.height });

    const metrics = await panel.evaluate((panelEl) => {
      const htmlEl = panelEl as HTMLElement;
      const bodyEl = htmlEl.querySelector(
        ":scope > .clinical-drawer-body"
      ) as HTMLElement | null;
      const headerEl = htmlEl.firstElementChild as HTMLElement | null;
      const footerEl = htmlEl.querySelector(
        ":scope > .clinical-drawer-footer"
      ) as HTMLElement | null;

      htmlEl.scrollTop = 0;
      if (bodyEl) bodyEl.scrollTop = 0;

      const panelRect = htmlEl.getBoundingClientRect();
      const bodyRect = bodyEl?.getBoundingClientRect() ?? null;
      const headerRect =
        headerEl && headerEl !== bodyEl && headerEl !== footerEl
          ? headerEl.getBoundingClientRect()
          : null;

      const visibleTop = bodyRect
        ? Math.max(bodyRect.top, panelRect.top, 0)
        : 0;
      const visibleBottom = bodyRect
        ? Math.min(bodyRect.bottom, panelRect.bottom, window.innerHeight)
        : 0;
      const visibleBodyHeight = Math.max(0, visibleBottom - visibleTop);

      const textControls = Array.from(
        htmlEl.querySelectorAll(
          'input:not([type="hidden"]):not([type="checkbox"]):not([type="radio"]):not([type="range"]):not([type="file"]), select, textarea'
        )
      ) as HTMLElement[];

      const undersizedFontControls = textControls
        .filter((ctrl) => ctrl.getClientRects().length > 0)
        .map((ctrl) => ({
          tag: ctrl.tagName,
          id: ctrl.id || ctrl.className,
          fontSize: parseFloat(window.getComputedStyle(ctrl).fontSize || "0"),
        }))
        .filter((entry) => entry.fontSize < 16);

      return {
        panelHeight: panelRect.height,
        panelScrollWidth: htmlEl.scrollWidth,
        panelClientWidth: htmlEl.clientWidth,
        bodyExists: Boolean(bodyEl),
        bodyScrollWidth: bodyEl ? bodyEl.scrollWidth : 0,
        bodyClientWidth: bodyEl ? bodyEl.clientWidth : 0,
        visibleBodyHeight,
        headerHeight: headerRect ? headerRect.height : 0,
        hasFooterButtons: Boolean(
          footerEl && footerEl.querySelector("button:not([disabled]), button")
        ),
        undersizedFontControls,
      };
    });

    const ctx = `${drawerName} at ${vp.width}x${vp.height}`;
    expect(metrics.bodyExists, `${ctx}: .clinical-drawer-body present`).toBe(
      true
    );
    expect(
      metrics.visibleBodyHeight,
      `${ctx}: visible .clinical-drawer-body height (${metrics.visibleBodyHeight.toFixed(1)}px) >= ${vp.minBodyHeight}px`
    ).toBeGreaterThanOrEqual(vp.minBodyHeight);

    if (vp.isShortViewport) {
      expect(
        metrics.headerHeight,
        `${ctx}: short-viewport header height (${metrics.headerHeight.toFixed(1)}px) <= 52px`
      ).toBeLessThanOrEqual(52.5);
    }

    if (vp.isMobileBottomSheet) {
      expect(
        metrics.panelHeight,
        `${ctx}: mobile bottom sheet height (${metrics.panelHeight.toFixed(1)}px) <= 90dvh`
      ).toBeLessThanOrEqual(Math.ceil(vp.height * 0.9) + 1.5);
    }

    if (vp.width === 320) {
      expect(
        metrics.panelScrollWidth,
        `${ctx}: panel scrollWidth (${metrics.panelScrollWidth}) <= clientWidth (${metrics.panelClientWidth}) under WCAG 2.2 SC 1.4.10`
      ).toBeLessThanOrEqual(metrics.panelClientWidth + 1);
      expect(
        metrics.bodyScrollWidth,
        `${ctx}: body scrollWidth (${metrics.bodyScrollWidth}) <= clientWidth (${metrics.bodyClientWidth}) under WCAG 2.2 SC 1.4.10`
      ).toBeLessThanOrEqual(metrics.bodyClientWidth + 1);
    }

    expect(
      metrics.undersizedFontControls,
      `${ctx}: touch <input>, <select>, and <textarea> controls must have >= 16px font-size`
    ).toEqual([]);

    if (metrics.hasFooterButtons) {
      const footerButtons = panel.locator(
        ":scope > .clinical-drawer-footer button"
      );
      const count = await footerButtons.count();
      for (let i = 0; i < count; i++) {
        const btn = footerButtons.nth(i);
        if (await btn.isVisible()) {
          await expectElementScrollableIntoViewport(
            btn,
            vp.width,
            vp.height,
            `${ctx} footer button[${i}]`
          );
        }
      }
    }
  }
}

test.describe("Bounded ClinicalDrawer Viewport Reflow & Scrollable Body Verification (ADR-2674)", () => {
  test("Verifies visible .clinical-drawer-body height, 320px zero horizontal overflow, 16px touch inputs, and reachable footer controls across all 13 web drawers and 5 target viewports", async ({
    page,
  }) => {
    test.setTimeout(120000);
    const captureScreenshots = process.env.CAPTURE_OVERLAY_SCREENSHOTS === "1";
    await page.emulateMedia({ reducedMotion: "reduce" });

    // 1 & 2. ContextualHelpDrawer & OnboardingChecklistDrawer (/overview)
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(page, "/overview");
    const headerActionsToggle = page.locator("#btn-header-actions-menu");
    if (await headerActionsToggle.isVisible()) {
      await headerActionsToggle.click();
    }
    await expect(page.locator("#btn-contextual-help-trigger")).toBeVisible();

    await page.locator("#btn-contextual-help-trigger").click();
    await verifyDrawerAcrossTargetViewports(
      page,
      "#contextual-help-drawer",
      "ContextualHelpDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(page.locator("#contextual-help-drawer")).toBeHidden();

    await page.setViewportSize({ width: 1024, height: 768 });
    if (await headerActionsToggle.isVisible()) {
      await headerActionsToggle.click();
    }
    await expect(
      page.locator("#btn-onboarding-checklist-trigger")
    ).toBeVisible();
    await page.locator("#btn-onboarding-checklist-trigger").click();
    await verifyDrawerAcrossTargetViewports(
      page,
      "#onboarding-checklist-drawer",
      "OnboardingChecklistDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(page.locator("#onboarding-checklist-drawer")).toBeHidden();

    // 3 & 4. SynonymImportDrawer & UpversioningImpactDrawer (/coding)
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(page, "/coding");
    await expect(page.locator(".synonym-import-btn")).toBeVisible();

    await page.locator(".synonym-import-btn").click();
    await verifyDrawerAcrossTargetViewports(
      page,
      ".synonym-drawer-panel",
      "SynonymImportDrawer"
    );
    await page.setViewportSize({ width: 768, height: 1024 });
    await expectZeroAxeViolations(
      page,
      ".synonym-drawer-panel",
      "SynonymImportDrawer"
    );
    if (captureScreenshots) {
      await page.screenshot({
        path: "/tmp/synonym-import-drawer-768x1024.png",
      });
    }
    await page.keyboard.press("Escape");
    await expect(page.locator(".synonym-drawer-panel")).toBeHidden();

    await page.setViewportSize({ width: 1024, height: 768 });
    await page
      .locator("button", { hasText: /Up-Versioning Impact/i })
      .first()
      .click();
    await verifyDrawerAcrossTargetViewports(
      page,
      '.drawer-panel[aria-labelledby="upversioning-impact-title"]',
      "UpversioningImpactDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(
      page.locator('.drawer-panel[aria-labelledby="upversioning-impact-title"]')
    ).toBeHidden();

    // 5. UsdmConceptStagingDrawer (/digitization)
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(page, "/digitization");
    await expect(page.locator("#btn-stage-biomedical-concepts")).toBeVisible();
    await page.locator("#btn-stage-biomedical-concepts").click();
    await verifyDrawerAcrossTargetViewports(
      page,
      ".usdm-concept-staging-drawer",
      "UsdmConceptStagingDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(page.locator(".usdm-concept-staging-drawer")).toBeHidden();

    // 6 & 7. ReadabilityDrawer & QuizTemplateDrawer (/icf-builder)
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(page, "/icf-builder");
    await expect(page.locator(".readability-btn").first()).toBeVisible();
    await page.locator(".readability-btn").first().click();
    await verifyDrawerAcrossTargetViewports(
      page,
      ".readability-drawer.open",
      "ReadabilityDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(page.locator(".readability-drawer.open")).toHaveCount(0);

    await page.setViewportSize({ width: 1024, height: 768 });
    await page
      .locator(".outline-item", { hasText: /Comprehension Quiz/i })
      .click();
    await expect(page.locator(".btn-import-template")).toBeVisible();
    await page.locator(".btn-import-template").click();
    await verifyDrawerAcrossTargetViewports(
      page,
      ".quiz-template-drawer",
      "QuizTemplateDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(page.locator(".quiz-template-drawer")).toBeHidden();

    // 8 & 9. BatchUploadDrawer & ExportJobDrawer (/etmf)
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(page, "/etmf");
    const batchUploadTrigger = page
      .getByRole("button", { name: /Batch Ingestion|Batch Upload/i })
      .first();
    await expect(batchUploadTrigger).toBeVisible();
    await batchUploadTrigger.click();
    await verifyDrawerAcrossTargetViewports(
      page,
      ".batch-drawer",
      "BatchUploadDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(page.locator(".batch-drawer")).toBeHidden();

    await page.setViewportSize({ width: 1024, height: 768 });
    await page
      .getByRole("button", { name: /Export Complete Study Binder/i })
      .first()
      .click();
    await verifyDrawerAcrossTargetViewports(
      page,
      ".export-drawer",
      "ExportJobDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(page.locator(".export-drawer")).toBeHidden();

    // 10. ShareDrawer (/documents)
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(page, "/documents");
    const shareBtn = page.locator(".btn-share-action").first();
    await expect(shareBtn).toBeVisible();
    await shareBtn.click();
    await verifyDrawerAcrossTargetViewports(
      page,
      ".share-drawer",
      "ShareDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(page.locator(".share-drawer")).toBeHidden();

    // 11. TicketDetailDrawer (/tickets) — also expand .resolve-panel inside .clinical-drawer-body
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(page, "/tickets");
    for (const filterLabel of [
      "Filter issues by study",
      "Filter issues by site",
      "Filter issues by participant",
    ]) {
      const filterInput = page.getByLabel(filterLabel);
      if (
        (await filterInput.isVisible().catch(() => false)) &&
        (await filterInput.inputValue()) !== ""
      ) {
        await filterInput.fill("");
        // The scope filters apply on `change`, which a user triggers by leaving the field.
        await filterInput.blur();
      }
    }
    const ticketCard = page.locator("button.ticket-card").first();
    await expect(ticketCard).toBeVisible();
    await ticketCard.click();
    const resolveToggle = page.locator("#btn-open-resolve");
    if (await resolveToggle.isVisible().catch(() => false)) {
      await resolveToggle.click();
    }
    await verifyDrawerAcrossTargetViewports(
      page,
      '.drawer-panel[aria-labelledby="drawer-ticket-title"]',
      "TicketDetailDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(
      page.locator('.drawer-panel[aria-labelledby="drawer-ticket-title"]')
    ).toBeHidden();

    // 12. EhrReconciliationDrawer (/ecrf) — including batch bar & nested ClinicalModal LIFO Escape
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(page, "/ecrf");
    const openEhrBtn = page
      .locator("button", { hasText: /EHR.*Reconciliation/i })
      .first();
    await expect(openEhrBtn).toBeVisible();
    await openEhrBtn.click();
    const ehrDrawer = page.locator(".ehr-reconciliation-drawer");
    await expect(ehrDrawer).toBeVisible();
    await expect(
      ehrDrawer.locator(".reconciliation-card").first()
    ).toBeVisible();

    const selectHighConfBtn = ehrDrawer.locator(".btn-select-high-confidence");
    if (await selectHighConfBtn.isVisible().catch(() => false)) {
      await selectHighConfBtn.click();
    }

    await verifyDrawerAcrossTargetViewports(
      page,
      ".ehr-reconciliation-drawer",
      "EhrReconciliationDrawer"
    );

    await page.setViewportSize({ width: 390, height: 844 });
    await expectZeroAxeViolations(
      page,
      ".ehr-reconciliation-drawer",
      "EhrReconciliationDrawer"
    );
    if (captureScreenshots) {
      await page.screenshot({
        path: "/tmp/ehr-reconciliation-drawer-390x844.png",
      });
    }

    // Verify nested ClinicalModal (Reject with Reason) opens cleanly and LIFO Escape keeps drawer open
    await page.setViewportSize({ width: 390, height: 844 });
    const rejectBtn = ehrDrawer.locator(".btn-reject").first();
    if (await rejectBtn.isVisible().catch(() => false)) {
      await rejectBtn.scrollIntoViewIfNeeded();
      await rejectBtn.click();
      const rejectDialog = page.locator(
        '[role="dialog"][aria-labelledby="reject-modal-title"]'
      );
      await expect(rejectDialog).toBeVisible();
      await expectZeroAxeViolations(
        page,
        '[role="dialog"][aria-labelledby="reject-modal-title"]',
        "EhrReconciliationDrawer Reject ClinicalModal"
      );
      await page.keyboard.press("Escape");
      await expect(rejectDialog).toBeHidden();
      await expect(ehrDrawer).toBeVisible();
    }

    await page.keyboard.press("Escape");
    const discardBtn = page.getByRole("button", { name: /Discard and close/i });
    if (await discardBtn.isVisible({ timeout: 2000 }).catch(() => false)) {
      await discardBtn.click();
    }
    await expect(ehrDrawer).toBeHidden();

    // 13. BulkIpKitReconciliationDrawer (/studies/CADENCE-101?stage=conduct&section=supply&site=SITE-101)
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(
      page,
      "/studies/CADENCE-101?stage=conduct&section=supply&site=SITE-101"
    );
    const openKitBtn = page.locator("#btn-open-kit-reconciliation");
    if (!(await openKitBtn.isVisible().catch(() => false))) {
      const supplyScopeForm = page.getByRole("form", {
        name: "Investigational supply scope",
      });
      await supplyScopeForm.getByLabel("Site").fill("SITE-101");
      await supplyScopeForm
        .getByRole("button", { name: /Load supply status/i })
        .click();
    }
    await expect(openKitBtn).toBeVisible();
    await openKitBtn.click();
    await verifyDrawerAcrossTargetViewports(
      page,
      ".bulk-ip-reconciliation-drawer",
      "BulkIpKitReconciliationDrawer"
    );
    await page.keyboard.press("Escape");
    await expect(page.locator(".bulk-ip-reconciliation-drawer")).toBeHidden();
  });

  test("BulkIpKitReconciliationDrawer barcode scanning at 1024x416 and 320x640 keeps signature inputs and .btn-submit-batch scrollable into view with zero horizontal overflow", async ({
    page,
  }) => {
    const captureScreenshots = process.env.CAPTURE_OVERLAY_SCREENSHOTS === "1";
    await page.emulateMedia({ reducedMotion: "reduce" });

    await page.setViewportSize({ width: 1024, height: 416 });
    await gotoHashRoute(
      page,
      "/studies/CADENCE-101?stage=conduct&section=supply&site=SITE-101"
    );
    const openKitBtn = page.locator("#btn-open-kit-reconciliation");
    if (!(await openKitBtn.isVisible().catch(() => false))) {
      const supplyScopeForm = page.getByRole("form", {
        name: "Investigational supply scope",
      });
      await supplyScopeForm.getByLabel("Site").fill("SITE-101");
      await supplyScopeForm
        .getByRole("button", { name: /Load supply status/i })
        .click();
    }
    await expect(openKitBtn).toBeVisible();
    await openKitBtn.click();

    const drawer = page.locator(".bulk-ip-reconciliation-drawer");
    await expect(drawer).toBeVisible();

    const scannerInput = drawer.locator("#barcode-scanner-input");
    await expect(scannerInput).toBeVisible();

    // Verify #barcode-scanner-input lives inside .clinical-drawer-body
    const scannerInsideScrollBody = await scannerInput.evaluate((el) =>
      Boolean(el.closest(".clinical-drawer-body"))
    );
    expect(scannerInsideScrollBody).toBe(true);

    // Scan barcode at 1024x416 (landscape tablet with open keyboard)
    await scannerInput.fill("KIT-1001|LOT-2026A");
    await scannerInput.press("Enter");
    await expect(drawer.locator("tbody tr").first()).toBeVisible();
    await expectZeroAxeViolations(
      page,
      ".bulk-ip-reconciliation-drawer",
      "BulkIpKitReconciliationDrawer with scanned kit"
    );

    for (const vp of [
      { width: 1024, height: 416 },
      { width: 320, height: 640 },
    ]) {
      await page.setViewportSize(vp);
      const label = `BulkIpKitReconciliationDrawer scanned kit at ${vp.width}x${vp.height}`;

      // Scan a second barcode at 320x640 to prove live scanning works in narrow mobile bottom sheet too
      if (vp.width === 320) {
        await expectElementScrollableIntoViewport(
          scannerInput,
          vp.width,
          vp.height,
          `${label} #barcode-scanner-input`
        );
        await scannerInput.fill("KIT-1002|LOT-2026B");
        await scannerInput.press("Enter");
        await expect(drawer.locator("tbody tr")).toHaveCount(2);

        // Verify stacked kit record cards at <= 480px
        const rowDisplay = await drawer
          .locator("tbody tr")
          .first()
          .evaluate((tr) => window.getComputedStyle(tr).display);
        expect(["block", "flex", "grid"]).toContain(rowDisplay);
      }

      if (captureScreenshots && vp.width === 1024) {
        await page.screenshot({
          path: "/tmp/bulk-ip-kit-drawer-1024x416.png",
        });
      }
      if (captureScreenshots && vp.width === 320) {
        await page.screenshot({
          path: "/tmp/bulk-ip-kit-drawer-320x640.png",
        });
      }

      await expectElementScrollableIntoViewport(
        drawer.locator("#pharmacist-signature-id"),
        vp.width,
        vp.height,
        `${label} #pharmacist-signature-id`
      );
      await expectElementScrollableIntoViewport(
        drawer.locator("#reason-for-change-input"),
        vp.width,
        vp.height,
        `${label} #reason-for-change-input`
      );
      await expectElementScrollableIntoViewport(
        drawer.locator(".btn-submit-batch"),
        vp.width,
        vp.height,
        `${label} .btn-submit-batch`
      );

      // Verify zero horizontal overflow across panel and scroll body
      const overflowCheck = await drawer.evaluate((panelEl) => {
        const htmlEl = panelEl as HTMLElement;
        const bodyEl = htmlEl.querySelector(
          ":scope > .clinical-drawer-body"
        ) as HTMLElement;
        return {
          panelScrollWidth: htmlEl.scrollWidth,
          panelClientWidth: htmlEl.clientWidth,
          bodyScrollWidth: bodyEl.scrollWidth,
          bodyClientWidth: bodyEl.clientWidth,
        };
      });
      expect(overflowCheck.panelScrollWidth).toBeLessThanOrEqual(
        overflowCheck.panelClientWidth + 1
      );
      expect(overflowCheck.bodyScrollWidth).toBeLessThanOrEqual(
        overflowCheck.bodyClientWidth + 1
      );
    }
  });

  test("ClinicalGovernanceBanner keeps all 4 lock surfaces <= 52px above the fold on tablets, reflows at 200% zoom, and aligns single-surface form=new across all 6 viewports", async ({
    page,
  }) => {
    const captureScreenshots = process.env.CAPTURE_OVERLAY_SCREENSHOTS === "1";
    const enrollmentParam = "enrollment:00000000-0000-0000-0000-000000001001";
    const formParam =
      "collection_instance:00000000-0000-0000-0000-000000002001";
    const obsParam = "observation:00000000-0000-0000-0000-000000000001";

    for (const vp of [
      { width: 768, height: 1024 },
      { width: 1024, height: 768 },
    ]) {
      await page.setViewportSize(vp);

      // 1. ParticipantRecord
      await gotoHashRoute(
        page,
        `/studies/DEMO-01?stage=conduct&participant=${enrollmentParam}`
      );
      await expect(page.locator("#participant-record")).toBeVisible();
      await expect(page.locator("#casebook-matrix")).toBeVisible();
      const participantBannerBox = await page
        .locator("#participant-lock-banner .clinical-governance-banner")
        .boundingBox();
      const matrixBox = await page.locator("#casebook-matrix").boundingBox();
      expect(participantBannerBox).not.toBeNull();
      expect(participantBannerBox!.height).toBeLessThanOrEqual(52);
      expect(matrixBox).not.toBeNull();
      expect(matrixBox!.y).toBeLessThan(vp.height);

      if (captureScreenshots && vp.width === 1024) {
        await page.screenshot({
          path: "/tmp/participant-governance-1024x768.png",
        });
      }

      // 2. EcrfFormPanel (EcrfSdvToolbar)
      await gotoHashRoute(
        page,
        `/studies/DEMO-01?stage=conduct&participant=${enrollmentParam}&form=${formParam}`
      );
      const ecrfBanner = page
        .locator("#canvas-form-workspace .clinical-governance-banner")
        .first();
      await expect(ecrfBanner).toBeVisible();
      const ecrfBannerBox = await ecrfBanner.boundingBox();
      expect(ecrfBannerBox).not.toBeNull();
      expect(ecrfBannerBox!.height).toBeLessThanOrEqual(52);
      const firstEcrfItem = page
        .locator("#ecrf-item-observation-item-sysbp")
        .first();
      await expect(firstEcrfItem).toBeVisible();
      const firstEcrfItemBox = await firstEcrfItem.boundingBox();
      expect(firstEcrfItemBox).not.toBeNull();
      expect(firstEcrfItemBox!.y).toBeLessThan(vp.height);

      // 3. ObservationView
      await gotoHashRoute(
        page,
        `/studies/DEMO-01?stage=conduct&participant=${enrollmentParam}&form=${formParam}&item=item-sysbp&observation=${obsParam}`
      );
      const obsNewValue = page.locator("#observation-new-value");
      await expect(obsNewValue).toBeVisible();
      const obsBanner = page.locator(".clinical-governance-banner").first();
      await expect(obsBanner).toBeVisible();
      const obsBannerBox = await obsBanner.boundingBox();
      const obsInputBox = await obsNewValue.boundingBox();
      expect(obsBannerBox).not.toBeNull();
      expect(obsBannerBox!.height).toBeLessThanOrEqual(52);
      expect(obsInputBox).not.toBeNull();
      expect(obsInputBox!.y).toBeLessThan(vp.height);

      // 4. LocksSection (LocksApplyForm)
      await gotoHashRoute(page, "/studies/DEMO-01?stage=data&section=locks");
      await expect(page.locator("#study-locks-section")).toBeVisible();
      const locksBanner = page
        .locator("#study-locks-apply-form .clinical-governance-banner")
        .first();
      await expect(locksBanner).toBeVisible();
      const locksBannerBox = await locksBanner.boundingBox();
      const applyLockBtnBox = await page
        .locator("#btn-apply-study-lock")
        .boundingBox();
      expect(locksBannerBox).not.toBeNull();
      expect(locksBannerBox!.height).toBeLessThanOrEqual(52);
      expect(applyLockBtnBox).not.toBeNull();
      expect(applyLockBtnBox!.y).toBeLessThan(vp.height);
    }

    // Verify LocksSection blocker drawer across slide-over, 90dvh mobile bottom-sheet, Escape focus return, and 200% text zoom
    await page.setViewportSize({ width: 1024, height: 768 });
    await gotoHashRoute(page, "/studies/DEMO-01?stage=data&section=locks");
    const reviewBlockersBtn = page.locator(
      '[data-testid="study-locks-review-blockers"]'
    );
    await expect(reviewBlockersBtn).toBeVisible();
    await reviewBlockersBtn.click();
    const blockersList = page.locator(
      '[data-testid="study-locks-readiness-blockers"]'
    );
    await expect(blockersList).toBeVisible();
    await expectZeroAxeViolations(
      page,
      ".clinical-drawer-panel.open",
      "StudyLocksBlockerDrawer"
    );
    if (captureScreenshots) {
      await page.screenshot({
        path: "/tmp/locks-blocker-drawer-1024x768.png",
      });
    }

    // Check 90dvh bottom-sheet behavior at 390x844 and 320x568
    for (const mobileVp of [
      { width: 390, height: 844 },
      { width: 320, height: 568 },
    ]) {
      await page.setViewportSize(mobileVp);
      const sheetBox = await page
        .locator(".clinical-drawer-panel.open")
        .boundingBox();
      expect(sheetBox).not.toBeNull();
      expect(sheetBox!.height).toBeLessThanOrEqual(mobileVp.height * 0.91);
      expect(sheetBox!.y).toBeGreaterThanOrEqual(mobileVp.height * 0.08);
    }

    await page.setViewportSize({ width: 1024, height: 768 });
    await page.keyboard.press("Escape");
    await expect(blockersList).toBeHidden();
    await expect(reviewBlockersBtn).toBeFocused();

    // Verify 200% root text zoom reflows without horizontal overflow
    await page.evaluate(() => {
      document.documentElement.style.fontSize = "200%";
    });
    const zoomOverflow = await page.evaluate(() => ({
      scrollWidth: document.documentElement.scrollWidth,
      clientWidth: document.documentElement.clientWidth,
    }));
    expect(zoomOverflow.scrollWidth).toBeLessThanOrEqual(
      zoomOverflow.clientWidth + 2
    );
    await page.evaluate(() => {
      document.documentElement.style.fontSize = "";
    });

    // Verify single-surface form=new entry, Switch visit or form drawer, and sticky-chrome clearance across all 6 viewports
    const sixViewports = [
      { width: 768, height: 1024 },
      { width: 1024, height: 768 },
      { width: 1280, height: 800 },
      { width: 1440, height: 900 },
      { width: 390, height: 844 },
      { width: 320, height: 568 },
    ];

    for (const vp of sixViewports) {
      await page.setViewportSize(vp);
      await gotoHashRoute(
        page,
        `/studies/DEMO-01?stage=conduct&participant=${enrollmentParam}`
      );
      await expect(page.locator("#casebook-matrix")).toBeVisible();
      await page
        .locator("#matrix-open-form-vital-signs-visit-screening")
        .click();

      await expect(page.locator("#ecrf-form-new")).toBeVisible();
      // Zero inline ParticipantFormsPanel (#casebook-matrix) mounted
      await expect(page.locator("#casebook-matrix")).toHaveCount(0);
      await expect(page.locator("#ecrf-collected-at")).toBeFocused();

      const openMetrics = await page.evaluate(() => {
        const formRect = document
          .getElementById("ecrf-form-new")!
          .getBoundingClientRect();
        const rawOffset = parseFloat(
          getComputedStyle(document.documentElement).getPropertyValue(
            "--sticky-chrome-offset"
          ) || "0"
        );
        return { formTop: formRect.top, stickyOffset: rawOffset };
      });
      expect(openMetrics.formTop).toBeGreaterThanOrEqual(
        Math.max(0, openMetrics.stickyOffset - 8)
      );

      if (captureScreenshots && vp.width === 1024 && vp.height === 768) {
        await page.screenshot({
          path: "/tmp/new-form-single-surface-1024x768.png",
        });
      }

      // Open Switch visit or form drawer, check Escape focus restoration once, then switch scheduled visit cell
      const switcherBtn = page.locator("#btn-switch-visit-or-form");
      await expect(switcherBtn).toBeVisible();
      await switcherBtn.click();
      await expect(
        page.locator("#workspace-visit-switcher-drawer #casebook-matrix")
      ).toBeVisible();

      if (captureScreenshots && vp.width === 390 && vp.height === 844) {
        await page.screenshot({
          path: "/tmp/visit-switcher-bottom-sheet-390x844.png",
        });
      }

      if (vp.width === 1024 && vp.height === 768) {
        await page.keyboard.press("Escape");
        await expect(page.locator("#casebook-matrix")).toHaveCount(0);
        await expect(switcherBtn).toBeFocused();
        await switcherBtn.click();
        await expect(
          page.locator("#workspace-visit-switcher-drawer #casebook-matrix")
        ).toBeVisible();
      }

      await page.locator("#matrix-open-form-vital-signs-visit-week4").click();
      await expect(page.locator("#casebook-matrix")).toHaveCount(0);
      await expect(page.locator("#ecrf-collected-at")).toBeFocused();

      const switchedMetrics = await page.evaluate(() => {
        const formRect = document
          .getElementById("ecrf-form-new")!
          .getBoundingClientRect();
        const rawOffset = parseFloat(
          getComputedStyle(document.documentElement).getPropertyValue(
            "--sticky-chrome-offset"
          ) || "0"
        );
        return { formTop: formRect.top, stickyOffset: rawOffset };
      });
      expect(switchedMetrics.formTop).toBeGreaterThanOrEqual(
        Math.max(0, switchedMetrics.stickyOffset - 8)
      );
    }
  });
});
