import {
  liveTest as test,
  expect,
  assertNoMswActive,
} from "../helpers/liveTest";
import { setPersonaAndNavigate } from "../helpers/recorder";

const seededStudyCode = process.env.LIVE_E2E_STUDY_CODE || "";
const screenshotPath = process.env.LIVE_E2E_SCREENSHOT_PATH || "";

/**
 * Live Real-Stack Clinical Canvas & Multi-Persona Qualification Suite.
 *
 * Runs strictly against a non-demo build proxied through LiveStackSigningProxy
 * into real .NET hosts and PostgreSQL 18 under Row-Level Security without MSW
 * or page.route /api/v1/* stubs.
 */
test.describe("Live Real-Stack Clinical Canvas & Multi-Persona E2E", () => {
  test("forbids page.route /api/v1/* stubs in live real-stack suites", async ({
    page,
  }) => {
    let blocked = false;
    try {
      await page.route("**/api/v1/kernel/studies", (route) =>
        route.fulfill({ status: 200, body: "[]" })
      );
    } catch (err) {
      blocked = String(err).includes("attempted to stub API route");
    }
    expect(blocked).toBe(true);
  });

  // @req:PRD-SYS-050
  test("serves non-demo bundle without MSW, authenticates via SigningProxy, exercises Clinical Canvas and HS256 X-Sig-Token issuance", async ({
    page,
  }) => {
    test.skip(
      !seededStudyCode,
      "Run via LiveStackBrowserE2ETests with LIVE_E2E_STUDY_CODE and LiveStackSigningProxy."
    );

    // 1. Verify non-demo session hydrated via SigningProxy without MSW
    await page.goto(
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}`
    );
    await page.waitForLoadState("networkidle");
    await assertNoMswActive(page);
    await expect(page).not.toHaveURL(/\/login/);
    await expect(page.locator("#study-canvas")).toBeVisible();
    await expect(page.locator("#zoom-study")).toContainText(seededStudyCode);

    if (screenshotPath) {
      await page.screenshot({ path: screenshotPath, fullPage: false });
    }

    // 2. Navigate through live Clinical Canvas lifecycle stages backed by real PostgreSQL 18
    const canvasStageRoutes = [
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=design&section=protocol`,
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=conduct&section=participants`,
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=conduct&section=queries`,
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=closeout&section=locks`,
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=closeout&section=exports`,
    ];

    for (const route of canvasStageRoutes) {
      const serverErrors: string[] = [];
      const onResponse = (res: import("@playwright/test").Response) => {
        if (res.status() >= 500 && res.url().includes("/api/v1/")) {
          serverErrors.push(
            `${res.request().method()} ${res.url()} -> ${res.status()}`
          );
        }
      };
      page.on("response", onResponse);
      await page.goto(route);
      await page.waitForLoadState("networkidle");
      page.off("response", onResponse);
      expect(serverErrors, `Unexpected 5xx on ${route}`).toEqual([]);
      await expect(page.locator("#study-canvas")).toBeVisible();
    }

    // 3. Verify persona context switching and real HS256 X-Sig-Token issuance via SigningProxy
    await setPersonaAndNavigate(
      page,
      {
        username: "pi.live@journeys.test",
        roles: ["Principal Investigator", "Site Investigator"],
      },
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}`
    );

    const piSigResp = await page.request.post(
      "/api/v1/auth/signature-verification",
      {
        data: {
          action: "/api/v1/kernel/locks",
          semantic_action: "kernel.lock.apply",
        },
      }
    );
    expect(piSigResp.status()).toBe(200);
    const piSigBody = await piSigResp.json();
    expect(typeof piSigBody.sig_token).toBe("string");
    expect(piSigBody.sig_token.split(".")).toHaveLength(3);
    expect(piSigBody.expires_in).toBe(60);

    // 4. Switch to Auditor persona and verify 21 CFR Part 11 prohibition on X-Sig-Token issuance
    await setPersonaAndNavigate(
      page,
      {
        username: "auditor.live@journeys.test",
        roles: ["Auditor"],
      },
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}`
    );

    const auditorSigResp = await page.request.post(
      "/api/v1/auth/signature-verification",
      {
        data: {
          action: "/api/v1/kernel/locks",
          semantic_action: "kernel.lock.apply",
        },
      }
    );
    expect(auditorSigResp.status()).toBe(403);

    // Restore default Data Manager persona so subsequent workflow specs start with write privileges
    const gatewayUrl =
      process.env.CADENCE_GATEWAY_URL || "http://localhost:8000";
    const restoreResp = await page.request.post(
      `${gatewayUrl}/__e2e__/persona`,
      {
        data: { persona: "dm" },
      }
    );
    expect(restoreResp.ok()).toBe(true);
  });
});
