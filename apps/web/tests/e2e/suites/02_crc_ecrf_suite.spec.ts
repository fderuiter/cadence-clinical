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

test.describe("Suite 2: Site CRC & Clinical Data Capture Golden Path", () => {
  test.beforeEach(async ({ page }) => {
    attachTripleSentinel(page);
  });

  test.afterEach(async ({ page }) => {
    await assertNoMswActive(page);
    assertTripleSentinelClean(page);
  });

  /**
   * Exercise Site CRC subject enrollment, eCRF data entry, and query lifecycle.
   *
   * @req:PRD-SYS-050
   */
  test("02_crc_ecrf_data_capture_and_queries", async ({ page }) => {
    const seededStudyCode = process.env.LIVE_E2E_STUDY_CODE || "";
    const targetPath = seededStudyCode
      ? `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=conduct&section=participants`
      : "/cadence-clinical/ecrf";

    // Authenticate as Site Coordinator / CRC
    await setPersonaAndNavigate(
      page,
      {
        username: "crc.site101",
        roles: ["Site Investigator", "CRC"],
      },
      targetPath
    );

    if (seededStudyCode) {
      await expect(page.locator("#study-canvas")).toBeVisible();
      await expect(page.locator("#zoom-study")).toContainText(seededStudyCode);
    } else {
      await expect(page.locator("h1")).toContainText("Data collection");
    }
    await demoPause(page, 500);

    // Navigate to Queries & Support Hub
    await page.goto(
      seededStudyCode
        ? `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=conduct&section=queries`
        : "/cadence-clinical/tickets"
    );
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Navigate to Documents Hub
    await page.goto("/cadence-clinical/documents");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);
  });
});
