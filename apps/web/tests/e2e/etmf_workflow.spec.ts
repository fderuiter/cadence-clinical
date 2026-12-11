import {
  liveTest as test,
  expect,
  assertNoMswActive,
} from "./helpers/liveTest";
import AxeBuilder from "@axe-core/playwright";

const seededStudyCode = process.env.LIVE_E2E_STUDY_CODE || "";

test.describe("eTMF & Regulatory Inspection Workflow", () => {
  test.use({ storageState: "playwright/.auth/user.json" });

  test.afterEach(async ({ page }) => {
    await assertNoMswActive(page);
  });

  test("should render live Atlas site readiness and study closeout inspection workspace with zero WCAG violations", async ({
    page,
  }) => {
    test.skip(
      !seededStudyCode,
      "Run via LiveStackBrowserE2ETests with LIVE_E2E_STUDY_CODE."
    );

    const serverErrors: string[] = [];
    page.on("response", (res) => {
      if (res.status() >= 500 && res.url().includes("/api/v1/")) {
        serverErrors.push(
          `${res.request().method()} ${res.url()} -> ${res.status()}`
        );
      }
    });

    await page.goto("/cadence-clinical/atlas/ctms");
    await page.waitForLoadState("networkidle");
    await expect(page.locator("h1")).toContainText("Site readiness");

    const atlasAudit = await new AxeBuilder({ page })
      .include("#app")
      .analyze();
    expect(atlasAudit.violations).toEqual([]);

    await page.goto(
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=closeout&section=exports`
    );
    await page.waitForLoadState("networkidle");
    await expect(page.locator("#study-canvas")).toBeVisible();
    await expect(page.locator("#zoom-study")).toContainText(seededStudyCode);
    expect(serverErrors).toEqual([]);
  });

  test("should issue real 21 CFR Part 11 HS256 X-Sig-Token for regulatory sign-off via LiveStackSigningProxy", async ({
    page,
  }) => {
    await page.goto(
      seededStudyCode
        ? `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}`
        : "/cadence-clinical/studies"
    );
    await page.waitForLoadState("networkidle");

    const sigResp = await page.request.post(
      "/api/v1/auth/signature-verification",
      {
        data: {
          action: "/api/v1/kernel/artifacts/sign-off",
          semantic_action: "kernel.artifact.approve",
        },
      }
    );
    expect(sigResp.status()).toBe(200);
    const sigBody = await sigResp.json();
    expect(typeof sigBody.sig_token).toBe("string");
    expect(sigBody.sig_token.split(".")).toHaveLength(3);
    expect(sigBody.expires_in).toBe(60);
  });
});
