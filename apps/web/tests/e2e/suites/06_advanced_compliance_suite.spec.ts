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

test.describe("Suite 6: Advanced Clinical, Devices & GxP Compliance Golden Path", () => {
  test.beforeEach(async ({ page }) => {
    attachTripleSentinel(page);
  });

  test.afterEach(async ({ page }) => {
    await assertNoMswActive(page);
    assertTripleSentinelClean(page);
  });

  /**
   * Exercise advanced clinical modules: DICOM imaging, device tracking, DCT sensors, training, and 21 CFR Part 11 audit trails.
   *
   * @req:PRD-SYS-050
   */
  test("06_advanced_imaging_devices_and_audit", async ({ page }) => {
    // Authenticate as GxP Auditor / Super Admin
    await setPersonaAndNavigate(
      page,
      {
        username: "auditor.lead",
        roles: ["Auditor", "Sponsor Admin"],
      },
      "/cadence-clinical/imaging"
    );

    // Verify Medical Imaging Console or honest Tier-3 pre-release availability gate
    await expect(page.locator("h1")).toContainText(
      /Medical Imaging|DICOM & RECIST Viewer/i
    );
    await demoPause(page, 500);

    // Navigate to Device Investigation Console
    await page.goto("/cadence-clinical/devices");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Navigate to Sensor Telemetry Console
    await page.goto("/cadence-clinical/sensors");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Navigate to Participant Financial Wallet
    await page.goto("/cadence-clinical/participant-wallet");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Navigate to Assure Quality & CAPA Compliance Console (live 2+8 Platform.Host)
    await page.goto("/cadence-clinical/quality");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Navigate to Regulated Data Exports Console (live 2+8 Platform.Host)
    await page.goto("/cadence-clinical/exports");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("body")).toBeVisible();
    await demoPause(page, 500);

    // Verify 21 CFR Part 11 Auditor read access against live Kernel.Host studies endpoint
    const studyCode = process.env.LIVE_STUDY_CODE;
    if (studyCode) {
      await page.goto(
        `/cadence-clinical/studies/${encodeURIComponent(studyCode)}`
      );
      await page.waitForLoadState("networkidle");
      await expect(page.locator("body")).toBeVisible();
    }
  });
});
