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

test.describe("Suite 3: CRA Clinical Monitor Golden Path", () => {
  test.beforeEach(async ({ page }) => {
    attachTripleSentinel(page);
  });

  test.afterEach(async ({ page }) => {
    await assertNoMswActive(page);
    assertTripleSentinelClean(page);
  });

  /**
   * Exercise CRA Clinical Monitor workflows across CTMS, SSU greenlight, and eTMF.
   *
   * @req:PRD-SYS-050
   */
  test("03_cra_ctms_and_ssu_monitoring", async ({ page }) => {
    // Authenticate as CRA Clinical Monitor
    await setPersonaAndNavigate(
      page,
      {
        username: "cra.monitor",
        roles: ["CRA", "Monitor", "Sponsor Admin"],
      },
      "/cadence-clinical/ctms"
    );

    // Verify CTMS Site Readiness Header & live workspace content
    await expect(page.locator("h1")).toContainText("Site readiness");
    await expect(
      page
        .locator(
          "#kpi-total-subjects, .stat-card, h2:has-text('Site readiness workspace')"
        )
        .first()
    ).toBeVisible();
    await demoPause(page, 500);

    // Navigate to Study Startup (SSU) Greenlight Console
    await page.goto("/cadence-clinical/ssu");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Navigate to live Study Conduct Queries / Inspection Workspace
    const seededStudyCode = process.env.LIVE_E2E_STUDY_CODE || "";
    await page.goto(
      seededStudyCode
        ? `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=conduct&section=queries`
        : "/cadence-clinical/studies"
    );
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);
  });
});
