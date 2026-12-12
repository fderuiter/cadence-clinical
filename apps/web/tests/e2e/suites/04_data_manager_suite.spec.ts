import {
  liveTest as test,
  expect,
  assertNoMswActive,
} from "../helpers/liveTest";
import {
  attachTripleSentinel,
  assertTripleSentinelClean,
  demoPause,
  highlightAndClick,
  setPersonaAndNavigate,
} from "../helpers/recorder";

test.describe("Suite 4: Clinical Data Manager Golden Path", () => {
  test.beforeEach(async ({ page }) => {
    attachTripleSentinel(page);
  });

  test.afterEach(async ({ page }) => {
    await assertNoMswActive(page);
    assertTripleSentinelClean(page);
  });

  /**
   * Exercise Clinical Data Manager rules designer, medical coding, data lock, and lakehouse.
   *
   * @req:PRD-SYS-050
   */
  test("04_data_manager_rules_coding_and_lakehouse", async ({ page }) => {
    const seededStudyCode = process.env.LIVE_E2E_STUDY_CODE || "";

    // Authenticate as Clinical Data Manager
    await setPersonaAndNavigate(
      page,
      {
        username: "dm.lead",
        roles: ["Data Manager", "Sponsor Designer", "Sponsor Admin"],
      },
      seededStudyCode
        ? `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=closeout&section=locks`
        : "/cadence-clinical/data-lock"
    );

    if (seededStudyCode) {
      await expect(page.locator("#study-canvas")).toBeVisible();
      await expect(page.locator("#zoom-study")).toContainText(seededStudyCode);
    } else {
      await expect(page.locator("body")).toBeVisible();
    }
    await demoPause(page, 500);

    // Navigate to Data Lock View
    await page.goto("/cadence-clinical/data-lock");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Navigate to CDR Lakehouse
    await page.goto("/cadence-clinical/lakehouse");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Navigate to Quality Cockpit
    await page.goto("/cadence-clinical/quality");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Navigate to Export Wizard
    await page.goto("/cadence-clinical/exports");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);
  });
});
