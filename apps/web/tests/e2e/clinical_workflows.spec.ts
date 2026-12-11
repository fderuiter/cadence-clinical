import {
  liveTest as test,
  expect,
  assertNoMswActive,
} from "./helpers/liveTest";

const seededStudyCode = process.env.LIVE_E2E_STUDY_CODE || "";
const liveTenantKey = process.env.LIVE_E2E_TENANT_KEY || "";
const liveStudyKey = process.env.LIVE_E2E_STUDY_KEY || "";
const liveSiteKey = process.env.LIVE_E2E_SITE_KEY || "";
const liveParticipantId = process.env.LIVE_E2E_PARTICIPANT_ID || "subject_001";
const liveParticipantToken = process.env.LIVE_E2E_PARTICIPANT_TOKEN || "";
const liveParticipantPassword = process.env.LIVE_E2E_PARTICIPANT_PASSWORD || "";
const liveTemplateDigest =
  process.env.LIVE_E2E_TEMPLATE_DIGEST || "0".repeat(64);
const validPngFrameBase64 =
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

test.describe("Clinical Workflows and ePRO Portal Tests", () => {
  test.describe("CRA Monitoring Query Management Workflow", () => {
    test.use({ storageState: "playwright/.auth/user.json" });

    test.afterEach(async ({ page }) => {
      await assertNoMswActive(page);
    });

    test("should navigate live CRA monitoring queries and participants stages backed by PostgreSQL 18", async ({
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

      await page.goto(
        `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=conduct&section=queries`
      );
      await page.waitForLoadState("networkidle");
      await expect(page.locator("#study-canvas")).toBeVisible();
      await expect(page.locator("#zoom-study")).toContainText(seededStudyCode);

      await page.goto(
        `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=conduct&section=participants`
      );
      await page.waitForLoadState("networkidle");
      await expect(page.locator("#study-canvas")).toBeVisible();
      expect(serverErrors).toEqual([]);
    });
  });

  test.describe("ePRO Participant Companion Portal Workflow", () => {
    test.use({ serviceWorkers: "block" });

    test("should complete participant portal ePRO and consent workflows through physically isolated Beacon.Portal without MSW or page.route stubs", async ({
      page,
    }) => {
      test.skip(
        !liveParticipantToken || !liveStudyKey,
        "Run via LiveStackBrowserE2ETests with LIVE_E2E_PARTICIPANT_TOKEN and LIVE_E2E_STUDY_KEY."
      );

      // Inject real participant session credentials before page load
      await page.addInitScript(
        ({ participantId, token, studyKey, tenantKey, siteKey }) => {
          sessionStorage.setItem("mock_user_id", participantId);
          sessionStorage.setItem("mock_token", token);
          sessionStorage.setItem("cadence_study_key", studyKey);
          sessionStorage.setItem("cadence_tenant_key", tenantKey);
          sessionStorage.setItem("cadence_site_key", siteKey);
        },
        {
          participantId: liveParticipantId,
          token: liveParticipantToken,
          studyKey: liveStudyKey,
          tenantKey: liveTenantKey,
          siteKey: liveSiteKey,
        }
      );

      // Navigate to non-demo ePRO participant portal on port 5174 (proxied to Cadence.Beacon.Portal)
      await page.goto("http://127.0.0.1:5174/subject-portal/");
      await page.waitForLoadState("networkidle");
      await assertNoMswActive(page);

      const skipLink = page.locator("#app .skip-link");
      if (
        !(await skipLink
          .waitFor({ state: "attached", timeout: 5000 })
          .then(() => true)
          .catch(() => false))
      ) {
        await page.reload();
        await page.waitForLoadState("networkidle");
      }

      // Complete initial AES-GCM PIN wrapper setup when prompted
      const pinSetupModal = page.locator("#portal-pin-setup-modal");
      if (
        await pinSetupModal
          .waitFor({ state: "visible", timeout: 4000 })
          .then(() => true)
          .catch(() => false)
      ) {
        await page.fill("#setup-pin", "246810");
        await page.fill("#confirm-setup-pin", "246810");
        await page.click("#btn-pin-setup-confirm");
        await expect(pinSetupModal).toBeHidden();
      }

      // Verify portal shell rendered without MSW
      await expect(page.locator(".portal-header .brand-title")).toContainText(
        "My Cadence"
      );

      const authHeaders = {
        Authorization: `Bearer ${liveParticipantToken}`,
        "Content-Type": "application/json",
      };

      // Verify physical perimeter isolation from the participant portal origin:
      // staff /api/v1/beacon/* routes MUST be rejected with 403 Forbidden by ParticipantPortalPerimeterMiddleware.
      const perimeterResp = await page.request.get(
        "http://127.0.0.1:5174/api/v1/beacon/subjects",
        {
          headers: { Authorization: `Bearer ${liveParticipantToken}` },
        }
      );
      expect(perimeterResp.status()).toBe(403);

      // 1. Server-graded comprehension quiz -> signed comprehension attestation token
      const compResp = await page.request.post(
        `http://127.0.0.1:5174/api/v1/participant/studies/${encodeURIComponent(liveStudyKey)}/consent/comprehension`,
        {
          headers: authHeaders,
          data: {
            tenantKey: { value: liveTenantKey },
            studyKey: { value: liveStudyKey },
            participantKey: { value: liveParticipantId },
            templateCode: "ICF-MAIN",
            consentRevision: "v1.0",
            locale: "en",
            documentDigestSha256: liveTemplateDigest,
            answers: { q1: "voluntary", q2: "withdraw-anytime" },
          },
        }
      );
      expect(compResp.status()).toBe(200);
      const compBody = await compResp.json();
      expect(compBody.passed).toBe(true);
      expect(typeof compBody.attestationToken).toBe("string");

      // 2. Biometric liveness verification -> signed liveness attestation token
      const livenessResp = await page.request.post(
        `http://127.0.0.1:5174/api/v1/participant/studies/${encodeURIComponent(liveStudyKey)}/consent/liveness`,
        {
          headers: authHeaders,
          data: {
            tenantKey: { value: liveTenantKey },
            studyKey: { value: liveStudyKey },
            siteKey: { value: liveSiteKey },
            participantKey: { value: liveParticipantId },
            videoFrames: [validPngFrameBase64],
            challengeId: "blink",
          },
        }
      );
      expect(livenessResp.status()).toBe(200);
      const livenessBody = await livenessResp.json();
      expect(livenessBody.isLive).toBe(true);
      expect(typeof livenessBody.livenessToken).toBe("string");

      // 3. Step-up signature verification -> HS256 participant X-Sig-Token
      const consentPath = `/api/v1/participant/studies/${encodeURIComponent(liveStudyKey)}/consent`;
      const stepUpResp = await page.request.post(
        "http://127.0.0.1:5174/api/v1/participant/auth/signature-verification",
        {
          headers: authHeaders,
          data: {
            username: liveParticipantId,
            password: liveParticipantPassword,
            action: consentPath,
            semantic_action: "beacon.consent.capture",
          },
        }
      );
      expect(stepUpResp.status()).toBe(200);
      const stepUpBody = await stepUpResp.json();
      expect(typeof stepUpBody.sig_token).toBe("string");

      // 4. Canonical participant consent capture through Beacon.Portal -> Platform.Host -> PostgreSQL 18
      const consentResp = await page.request.post(
        `http://127.0.0.1:5174${consentPath}`,
        {
          headers: {
            ...authHeaders,
            "X-Sig-Token": stepUpBody.sig_token,
          },
          data: {
            tenantKey: { value: liveTenantKey },
            studyKey: { value: liveStudyKey },
            siteKey: { value: liveSiteKey },
            participantKey: { value: liveParticipantId },
            templateCode: "ICF-MAIN",
            consentRevision: "v1.0",
            locale: "en",
            comprehensionAttestationToken: compBody.attestationToken,
            livenessAttestationToken: livenessBody.livenessToken,
            signingIntent: "Protocol Amendment Re-Consent",
            documentDigestSha256: liveTemplateDigest,
          },
        }
      );
      expect([200, 201, 202]).toContain(consentResp.status());

      // 5. Canonical participant ePRO single submission through Beacon.Portal -> Platform.Host -> PostgreSQL 18
      const nowIso = new Date().toISOString();
      const singleEproResp = await page.request.post(
        `http://127.0.0.1:5174/api/v1/participant/studies/${encodeURIComponent(liveStudyKey)}/epro/submissions`,
        {
          headers: authHeaders,
          data: {
            participantKey: { value: liveParticipantId },
            diaryId: "inst_daily_diary",
            idempotencyKey: `live-epro-single-${Date.now()}`,
            consentRevision: "v1.0",
            deviceTimestampUtc: nowIso,
            answersJson: JSON.stringify({
              vssbp: 120,
              vsdpb: 80,
              vshr: 72,
              has_symptoms: "No",
            }),
            offlineSyncMarkersJson: JSON.stringify({
              sequence_number: 1,
              client_id: "live-e2e-portal",
              conflict_strategy: "CLIENT_WINS",
            }),
          },
        }
      );
      expect([200, 201, 202]).toContain(singleEproResp.status());

      // 6. Canonical participant offline-submissions envelope through Beacon.Portal -> Platform.Host -> PostgreSQL 18
      const offlineKey = `live-offline-env-${Date.now()}`;
      const offlineSyncResp = await page.request.post(
        `http://127.0.0.1:5174/api/v1/participant/studies/${encodeURIComponent(liveStudyKey)}/offline-submissions`,
        {
          headers: authHeaders,
          data: {
            idempotencyKey: offlineKey,
            consentRevision: "v1.0",
            participantKey: { value: liveParticipantId },
            capturedAtUtc: nowIso,
            payloadHash: `sha256:${offlineKey}`,
            locale: "en",
          },
        }
      );
      expect([200, 201, 202]).toContain(offlineSyncResp.status());
    });
  });
});
