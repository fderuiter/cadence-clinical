import {
  liveTest as test,
  expect,
  assertNoMswActive,
} from "./helpers/liveTest";

const seededStudyCode = process.env.LIVE_E2E_STUDY_CODE || "";
const liveEnrollmentId = process.env.LIVE_E2E_ENROLLMENT_ID || "";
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

    test("should navigate live CRA monitoring stages and execute full query raise, answer, and close lifecycle backed by PostgreSQL 18", async ({
      page,
    }) => {
      test.skip(
        !seededStudyCode || !liveEnrollmentId,
        "Run via LiveStackBrowserE2ETests with LIVE_E2E_STUDY_CODE and LIVE_E2E_ENROLLMENT_ID."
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

      const gatewayUrl =
        process.env.CADENCE_GATEWAY_URL || "http://localhost:8000";
      const runTag = `live-qry-${Date.now()}`;

      // 1. Switch to CRC persona, open an eCRF vitals form, and record a systolic blood pressure value
      const toCrc = await page.request.post(`${gatewayUrl}/__e2e__/persona`, {
        data: { persona: "crc" },
      });
      expect(toCrc.ok()).toBe(true);

      const openFormResp = await page.request.post("/api/v1/execution/forms", {
        headers: {
          "Idempotency-Key": `${runTag}-open`,
          "X-Change-Reason": "Week 12 visit performed",
        },
        data: {
          enrollment_id: liveEnrollmentId,
          collection_spec_id: "cs.vitals",
          planned_activity_id: "act.week12",
          collected_at: new Date(Date.now() - 30_000).toISOString(),
        },
      });
      expect(openFormResp.status()).toBe(201);
      const openedForm = await openFormResp.json();
      const formId: string = openedForm.form_id ?? openedForm.formId;
      expect(formId).toBeTruthy();

      const saveValuesResp = await page.request.put(
        `/api/v1/execution/forms/${encodeURIComponent(formId)}/values`,
        {
          headers: {
            "Idempotency-Key": `${runTag}-save`,
            "X-Change-Reason": "Entered systolic reading from source document",
          },
          data: {
            values: [
              {
                item_id: "item.sbp",
                value: { type: "quantity", value: 128, unit: "mm[Hg]" },
                expected_revision: 0,
              },
            ],
          },
        }
      );
      expect(saveValuesResp.status()).toBe(200);
      const savedValues = await saveValuesResp.json();
      const observationId: string =
        savedValues.values?.[0]?.observation_id ??
        savedValues.values?.[0]?.observationId;
      expect(observationId).toBeTruthy();

      // 2. Switch to CRA monitor persona and raise a discrepancy query on revision 1
      const toCra = await page.request.post(`${gatewayUrl}/__e2e__/persona`, {
        data: { persona: "cra" },
      });
      expect(toCra.ok()).toBe(true);

      const raiseQueryResp = await page.request.post(
        `/api/v1/execution/forms/${encodeURIComponent(formId)}/queries`,
        {
          headers: {
            "Idempotency-Key": `${runTag}-raise`,
            "X-Change-Reason": "CRA raised systolic discrepancy query",
          },
          data: {
            observation_id: observationId,
            revision: 1,
            text: "Systolic reading of 128 mmHg requires clinical verification of resting state.",
            owner_role: "site",
            priority: "normal",
          },
        }
      );
      expect(raiseQueryResp.status()).toBe(201);
      const raisedQuery = await raiseQueryResp.json();
      const queryId: string = raisedQuery.query_id ?? raisedQuery.queryId;
      expect(queryId).toBeTruthy();
      expect(raisedQuery.status).toBe("open");

      // 3. Switch back to CRC persona and answer the open query
      const toCrcAnswer = await page.request.post(
        `${gatewayUrl}/__e2e__/persona`,
        {
          data: { persona: "crc" },
        }
      );
      expect(toCrcAnswer.ok()).toBe(true);

      const answerQueryResp = await page.request.post(
        `/api/v1/execution/forms/${encodeURIComponent(formId)}/queries/${encodeURIComponent(queryId)}/answer`,
        {
          headers: {
            "Idempotency-Key": `${runTag}-answer`,
            "X-Change-Reason": "CRC answered discrepancy query from source",
          },
          data: {
            text: "Confirmed: participant rested 15 minutes prior to measurement.",
          },
        }
      );
      expect(answerQueryResp.status()).toBe(200);
      const answeredQuery = await answerQueryResp.json();
      expect(answeredQuery.status).toBe("answered");

      // 4. Switch to CRA monitor persona and close the answered query (separation of duties)
      const toCraClose = await page.request.post(
        `${gatewayUrl}/__e2e__/persona`,
        {
          data: { persona: "cra" },
        }
      );
      expect(toCraClose.ok()).toBe(true);

      const closeQueryResp = await page.request.post(
        `/api/v1/execution/forms/${encodeURIComponent(formId)}/queries/${encodeURIComponent(queryId)}/close`,
        {
          headers: {
            "Idempotency-Key": `${runTag}-close`,
            "X-Change-Reason": "CRA verified response and closed query",
          },
          data: {
            text: "Source verification complete; closing query.",
          },
        }
      );
      expect(closeQueryResp.status()).toBe(200);
      const closedQuery = await closeQueryResp.json();
      expect(closedQuery.status).toBe("closed");

      // 5. Verify closed query persisted in PostgreSQL 18
      const listQueriesResp = await page.request.get(
        `/api/v1/execution/forms/${encodeURIComponent(formId)}/queries`
      );
      expect(listQueriesResp.status()).toBe(200);
      const persistedQueries = await listQueriesResp.json();
      const persisted = persistedQueries.find(
        (q: { query_id?: string; queryId?: string }) =>
          (q.query_id ?? q.queryId) === queryId
      );
      expect(persisted?.status).toBe("closed");

      // Restore default Data Manager persona for subsequent specs
      const restoreDm = await page.request.post(
        `${gatewayUrl}/__e2e__/persona`,
        {
          data: { persona: "dm" },
        }
      );
      expect(restoreDm.ok()).toBe(true);
      expect(serverErrors).toEqual([]);
    });
  });

  test.describe("ePRO Participant Companion Portal Workflow", () => {
    test.use({ serviceWorkers: "block" });

    test("should complete participant portal ePRO and consent workflows through physically isolated Beacon.Portal without MSW or page.route stubs", async ({
      page,
      browser,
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

      // 0. Verify seeded pending protocol amendment re-consent requirement (v2.0) is open before signing
      const eligibilityUrl = `http://127.0.0.1:5174/api/v1/participant/studies/${encodeURIComponent(liveStudyKey)}/eligibility`;
      const beforeEligibilityResp = await page.request.get(eligibilityUrl, {
        headers: authHeaders,
      });
      expect(beforeEligibilityResp.status()).toBe(200);
      const beforeEligibility = await beforeEligibilityResp.json();
      expect(beforeEligibility.hasActiveConsent).toBe(false);
      expect(beforeEligibility.activeConsentRevision ?? null).toBeNull();
      expect(beforeEligibility.pendingReconsentRevisions).toContain("v2.0");

      // 1. Server-graded comprehension quiz for v2.0 -> signed comprehension attestation token
      const compResp = await page.request.post(
        `http://127.0.0.1:5174/api/v1/participant/studies/${encodeURIComponent(liveStudyKey)}/consent/comprehension`,
        {
          headers: authHeaders,
          data: {
            tenantKey: { value: liveTenantKey },
            studyKey: { value: liveStudyKey },
            participantKey: { value: liveParticipantId },
            templateCode: "ICF-MAIN",
            consentRevision: "v2.0",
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

      // 4. Canonical participant consent capture for v2.0 through Beacon.Portal -> Platform.Host -> PostgreSQL 18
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
            consentRevision: "v2.0",
            locale: "en",
            comprehensionAttestationToken: compBody.attestationToken,
            livenessAttestationToken: livenessBody.livenessToken,
            signingIntent: "Protocol Amendment Re-Consent",
            documentDigestSha256: liveTemplateDigest,
          },
        }
      );
      expect([200, 201, 202]).toContain(consentResp.status());

      // 4b. Open a fresh browser context/session to confirm the v2.0 re-consent requirement is durably closed server-side and stays cleared
      const freshContext = await browser.newContext({
        serviceWorkers: "block",
      });
      try {
        const freshPage = await freshContext.newPage();
        await freshPage.addInitScript(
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
        await freshPage.goto("http://127.0.0.1:5174/subject-portal/");
        await freshPage.waitForLoadState("networkidle");
        const afterEligibilityResp = await freshPage.request.get(
          eligibilityUrl,
          { headers: authHeaders }
        );
        expect(afterEligibilityResp.status()).toBe(200);
        const afterEligibility = await afterEligibilityResp.json();
        expect(afterEligibility.isEligible).toBe(true);
        expect(afterEligibility.hasActiveConsent).toBe(true);
        expect(afterEligibility.activeConsentRevision).toBe("v2.0");
        expect(afterEligibility.pendingReconsentRevisions).toEqual([]);
        await expect(
          freshPage.locator("#reconsent-modal-backdrop")
        ).toBeHidden();
      } finally {
        await freshContext.close();
      }

      // 5. Multiple real participant ePRO submissions through Beacon.Portal -> Platform.Host -> PostgreSQL 18
      const nowIso = new Date().toISOString();
      const laterIso = new Date(Date.now() + 1000).toISOString();
      const firstKey = `live-epro-item1-${Date.now()}`;
      const secondKey = `live-epro-item2-${Date.now()}`;

      const firstSubmissionPayload = {
        participantKey: { value: liveParticipantId },
        diaryId: "inst_daily_diary",
        idempotencyKey: firstKey,
        consentRevision: "v2.0",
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
      };

      const secondSubmissionPayload = {
        participantKey: { value: liveParticipantId },
        diaryId: "inst_evening_diary",
        idempotencyKey: secondKey,
        consentRevision: "v2.0",
        deviceTimestampUtc: laterIso,
        answersJson: JSON.stringify({
          vssbp: 118,
          vsdpb: 76,
          vshr: 68,
          has_symptoms: "No",
        }),
        offlineSyncMarkersJson: JSON.stringify({
          sequence_number: 2,
          client_id: "live-e2e-portal",
          conflict_strategy: "CLIENT_WINS",
        }),
      };

      const eproPath = `/api/v1/participant/studies/${encodeURIComponent(liveStudyKey)}/epro/submissions`;
      const eproUrl = `http://127.0.0.1:5174${eproPath}`;
      const mintEproSigToken = async () => {
        const resp = await page.request.post(
          "http://127.0.0.1:5174/api/v1/participant/auth/signature-verification",
          {
            headers: authHeaders,
            data: {
              username: liveParticipantId,
              password: liveParticipantPassword,
              action: eproPath,
              semantic_action: "beacon.epro.submit",
            },
          }
        );
        expect(resp.status()).toBe(200);
        const body = await resp.json();
        expect(typeof body.sig_token).toBe("string");
        return body.sig_token as string;
      };

      const firstResp = await page.request.post(eproUrl, {
        headers: {
          ...authHeaders,
          "X-Sig-Token": await mintEproSigToken(),
        },
        data: firstSubmissionPayload,
      });
      expect(firstResp.status()).toBe(201);
      const firstBody = await firstResp.json();
      expect(firstBody.accepted).toBe(true);
      expect(firstBody.wasDuplicateReplay).toBe(false);
      expect(firstBody.recordId).toBeTruthy();

      const secondResp = await page.request.post(eproUrl, {
        headers: {
          ...authHeaders,
          "X-Sig-Token": await mintEproSigToken(),
        },
        data: secondSubmissionPayload,
      });
      expect(secondResp.status()).toBe(201);
      const secondBody = await secondResp.json();
      expect(secondBody.accepted).toBe(true);
      expect(secondBody.recordId).toBeTruthy();
      expect(secondBody.recordId).not.toBe(firstBody.recordId);

      // 6. Duplicate replay returns 200 DUPLICATE_REPLAY with the original recordId
      const duplicateResp = await page.request.post(eproUrl, {
        headers: {
          ...authHeaders,
          "X-Sig-Token": await mintEproSigToken(),
        },
        data: firstSubmissionPayload,
      });
      expect(duplicateResp.status()).toBe(200);
      const duplicateBody = await duplicateResp.json();
      expect(duplicateBody.accepted).toBe(true);
      expect(duplicateBody.wasDuplicateReplay).toBe(true);
      expect(duplicateBody.outcome).toBe("DUPLICATE_REPLAY");
      expect(duplicateBody.recordId).toBe(firstBody.recordId);

      // 7. Invalid ePRO submission is server-quarantined (202 QUARANTINED)
      const quarantineResp = await page.request.post(eproUrl, {
        headers: {
          ...authHeaders,
          "X-Sig-Token": await mintEproSigToken(),
        },
        data: {
          participantKey: { value: liveParticipantId },
          diaryId: "inst_daily_diary",
          idempotencyKey: `live-epro-quar-${Date.now()}`,
          consentRevision: "v2.0",
          deviceTimestampUtc: laterIso,
          answersJson: JSON.stringify({ vssbp: 999 }),
          offlineSyncMarkersJson: JSON.stringify({
            sequence_number: 3,
            client_id: "live-e2e-portal",
            conflict_strategy: "CLIENT_WINS",
          }),
          validationErrors: ["Systolic blood pressure out of clinical range"],
        },
      });
      expect(quarantineResp.status()).toBe(202);
      const quarantineBody = await quarantineResp.json();
      expect(quarantineBody.accepted).toBe(false);
      expect(quarantineBody.outcome).toBe("QUARANTINED");

      // 8. Canonical participant offline-submissions envelope with real SHA-256 payloadHash over serialized submissions + duplicate replay
      const offlineKey = `live-offline-env-${Date.now()}`;
      const serializedBatch = JSON.stringify([
        firstSubmissionPayload,
        secondSubmissionPayload,
      ]);
      const payloadSha256Hex = await page.evaluate(async (serialized) => {
        const buf = await crypto.subtle.digest(
          "SHA-256",
          new TextEncoder().encode(serialized)
        );
        return Array.from(new Uint8Array(buf), (b) =>
          b.toString(16).padStart(2, "0")
        ).join("");
      }, serializedBatch);

      const offlineUrl = `http://127.0.0.1:5174/api/v1/participant/studies/${encodeURIComponent(liveStudyKey)}/offline-submissions`;
      const offlineEnvelope = {
        idempotencyKey: offlineKey,
        consentRevision: "v2.0",
        participantKey: { value: liveParticipantId },
        capturedAtUtc: nowIso,
        payloadHash: `sha256:${payloadSha256Hex}`,
        locale: "en",
      };
      const offlineSyncResp = await page.request.post(offlineUrl, {
        headers: authHeaders,
        data: offlineEnvelope,
      });
      expect(offlineSyncResp.status()).toBe(201);
      const offlineBody = await offlineSyncResp.json();
      expect(offlineBody.accepted).toBe(true);
      expect(offlineBody.wasDuplicateReplay).toBe(false);

      const offlineReplayResp = await page.request.post(offlineUrl, {
        headers: authHeaders,
        data: offlineEnvelope,
      });
      expect(offlineReplayResp.status()).toBe(200);
      const offlineReplayBody = await offlineReplayResp.json();
      expect(offlineReplayBody.accepted).toBe(true);
      expect(offlineReplayBody.wasDuplicateReplay).toBe(true);
      expect(offlineReplayBody.receiptId).toBe(offlineBody.receiptId);
    });
  });
});
