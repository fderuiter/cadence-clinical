// CAD-3319 in a real browser: IndexedDB contents, the shared PIN attempt cap, the idle
// lock screen, and one server record per signed diary.
import AxeBuilder from "@axe-core/playwright";
import { expect, test } from "@playwright/test";

const WCAG_AA_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const PIN = "246810";
const PARTICIPANT = "subject_mocked_001";
const FREE_TEXT = "Dizzy after the evening dose";
const CLAUSE_TEXT = "Participation in this study is voluntary at all times.";
const PAST_IDLE_LIMIT_MS = 15 * 60 * 1000 + 5000;

const json = (body, status = 200) => ({
  status,
  contentType: "application/json",
  body: JSON.stringify(body),
});

async function setUpPin(page) {
  await expect(page.locator("#portal-pin-setup-modal")).toBeVisible();
  await page.fill("#setup-pin", PIN);
  await page.fill("#confirm-setup-pin", PIN);
  await page.click("#btn-pin-setup-confirm");
  await expect(page.locator("#portal-pin-setup-modal")).toBeHidden();
}

/** Every record on the device, read past the portal's own code. */
function readSubmissionsOnDevice(page) {
  return page.evaluate(async () => {
    const records = [];
    for (const { name } of await indexedDB.databases()) {
      if (!name.startsWith("SubjectPortalSyncDB_")) continue;
      const db = await new Promise((resolve, reject) => {
        const req = indexedDB.open(name);
        req.onsuccess = () => resolve(req.result);
        req.onerror = () => reject(req.error);
      });
      if (db.objectStoreNames.contains("submissions")) {
        records.push(
          ...(await new Promise((resolve, reject) => {
            const req = db
              .transaction("submissions", "readonly")
              .objectStore("submissions")
              .getAll();
            req.onsuccess = () => resolve(req.result);
            req.onerror = () => reject(req.error);
          }))
        );
      }
      db.close();
    }
    return records;
  });
}

test.describe("Idle lock on the deployed portal build", () => {
  test.use({
    baseURL: "http://127.0.0.1:5174/subject-portal/",
    serviceWorkers: "block",
  });

  test.beforeEach(async ({ page }) => {
    await page.clock.install();
    await page.route("**/api/**", (route) =>
      route.fulfill(json({ error: "Not available" }, 503))
    );
    await page.route("**/consent/template**", (route) =>
      route.fulfill(
        json({
          template_code: "ICF-MAIN",
          template_title: "Main Informed Consent Form",
          consent_revision: "v2.0",
          locale: "en",
          protocol_version: "1.0",
          document_digest_sha256: "a".repeat(64),
          minimum_comprehension_score: 80,
          requires_reconsent: false,
          published_at_utc: "2026-12-01T00:00:00Z",
          supported_locales: ["en"],
          study_id: "CADENCE-101",
          clauses: [{ id: "c1", title: "Your choice", text: CLAUSE_TEXT }],
          questions: [],
        })
      )
    );
    // Stands in for the identity provider: it remembers the browser, as Keycloak
    // does, and a login returns to the page signed in.
    await page.addInitScript(() => {
      window.Keycloak = class {
        constructor() {
          this.authenticated = false;
          this.token = null;
          this.tokenParsed = null;
          this.subject = null;
        }
        async init(options) {
          const returning = sessionStorage.getItem("idp_returning") === "1";
          sessionStorage.removeItem("idp_returning");
          this.authenticated = returning || options.onLoad === "check-sso";
          if (this.authenticated) {
            this.subject = "subject.site101";
            this.token = "oidc_stub_access_token"; // pragma: allowlist secret
            this.tokenParsed = {
              sub: "subject.site101",
              preferred_username: "subject.site101",
              study_id: "CADENCE-101",
              site_id: "SITE-101",
            };
          }
          return this.authenticated;
        }
        async login(options) {
          sessionStorage.setItem("idp_login", JSON.stringify(options));
          sessionStorage.setItem("idp_returning", "1");
          window.location.assign(options.redirectUri);
        }
        async updateToken() {
          return false;
        }
        async logout() {}
      };
    });
  });

  test("without a PIN, 15 idle minutes empty the page behind a lock that a reload doesn't open", async ({
    page,
  }, testInfo) => {
    await page.goto("");
    // The participant leaves without choosing a PIN.
    await expect(page.locator("#portal-pin-setup-modal")).toBeVisible();
    await expect(page.locator("#view-consent")).toContainText(CLAUSE_TEXT);

    await page.clock.fastForward(PAST_IDLE_LIMIT_MS);

    const lock = page.locator("#portal-idle-lock-modal");
    await expect(lock).toBeVisible();
    await expect(page.locator("#portal-pin-setup-modal")).toBeHidden();
    await expect(page.locator("#btn-idle-lock-signin")).toBeFocused();
    expect(await page.content()).not.toContain(CLAUSE_TEXT);
    const left = await page.evaluate(async () => {
      const { state } = await import("/subject-portal/src/index.js");
      return {
        userId: state.session.userId,
        token: state.session.token,
        consentContent: state.consentContent,
        assignments: state.assignments.length,
        submissions: state.submissions.length,
      };
    });
    expect(left).toEqual({
      userId: null,
      token: null,
      consentContent: null,
      assignments: 0,
      submissions: 0,
    });

    const axe = await new AxeBuilder({ page })
      .include("#portal-idle-lock-modal")
      .withTags(WCAG_AA_TAGS)
      .analyze();
    expect(axe.violations).toEqual([]);
    await page.screenshot({ path: testInfo.outputPath("idle-lock.png") });

    await page.keyboard.press("Escape");
    await expect(lock).toBeVisible();

    const authorizedCalls = [];
    page.on("request", (request) => {
      if (request.headers().authorization) authorizedCalls.push(request.url());
    });
    await page.reload();
    await expect(lock).toBeVisible();
    expect(await page.content()).not.toContain(CLAUSE_TEXT);
    expect(authorizedCalls).toEqual([]);

    // Signing in asks for the password again and then opens the portal.
    await page.click("#btn-idle-lock-signin");
    await expect(page.locator("#view-consent")).toContainText(CLAUSE_TEXT);
    await expect(lock).toBeHidden();
    const loginOptions = await page.evaluate(() =>
      JSON.parse(sessionStorage.getItem("idp_login"))
    );
    expect(loginOptions.prompt).toBe("login");
  });

  test("with a PIN, a leftover reset marker doesn't erase queued answers when the portal locks", async ({
    page,
  }) => {
    await page.goto("");
    await setUpPin(page);
    await page.evaluate(async (note) => {
      const { queueSubmission } =
        await import("/subject-portal/src/sync-queue.js");
      await queueSubmission({
        subject_id: "subject.site101",
        diary_id: "inst_daily_diary",
        assignment_id: "assign_01",
        answers: { vssbp: 120, symptom_note: note },
        change_reason: `Signed late because: ${note}`,
        username: "subject.site101",
      });
      sessionStorage.setItem("oidc_pending_pin_reset", "true");
    }, FREE_TEXT);

    await page.clock.fastForward(PAST_IDLE_LIMIT_MS);

    await expect(page.locator("#portal-pin-unlock-modal")).toBeVisible();
    await expect(page.locator("#portal-pin-setup-modal")).toBeHidden();
    const onDevice = await readSubmissionsOnDevice(page);
    expect(onDevice).toHaveLength(1);
    expect(onDevice[0].status).toBe("QUEUED");
    expect(JSON.stringify(onDevice)).not.toContain(FREE_TEXT);

    await page.fill("#unlock-pin", PIN);
    await page.click("#btn-pin-unlock-confirm");
    await expect(page.locator("#portal-pin-unlock-modal")).toBeHidden();
    const reopened = await page.evaluate(async () => {
      const { refreshSubmissionsState, state } =
        await import("/subject-portal/src/index.js");
      await refreshSubmissionsState();
      return JSON.parse(JSON.stringify(state.submissions));
    });
    expect(reopened).toHaveLength(1);
    expect(reopened[0]).toMatchObject({
      status: "QUEUED",
      answers: { vssbp: 120, symptom_note: FREE_TEXT },
    });
  });
});

// After five wrong PINs, on the build a participant uses. The stand-in for the
// identity provider keeps its own sign-in time and, like Keycloak, moves it only
// when the password is entered again.
test.describe("New PIN tries after an online sign-in", () => {
  test.use({
    baseURL: "http://127.0.0.1:5174/subject-portal/",
    serviceWorkers: "block",
  });

  const OWNER = "subject.site101";
  const OTHER = "subject.site102";

  test.beforeEach(async ({ page }) => {
    await page.route("**/api/**", (route) =>
      route.fulfill(json({ error: "Not available" }, 503))
    );
    await page.addInitScript((owner) => {
      const read = () => JSON.parse(localStorage.getItem("idp") || "null");
      const write = (session) =>
        localStorage.setItem("idp", JSON.stringify(session));
      const typePassword = (sub) =>
        write({
          sub,
          authTime: Math.max(
            Math.floor(Date.now() / 1000),
            (read()?.authTime || 0) + 1
          ),
        });
      if (!read()) typePassword(owner);
      window.Keycloak = class {
        async init() {
          const { sub, authTime } = read();
          const iat = Math.max(Math.floor(Date.now() / 1000), authTime);
          this.authenticated = true;
          this.subject = sub;
          this.token = "oidc_stub_access_token"; // pragma: allowlist secret
          this.tokenParsed = { sub, study_ids: ["CADENCE-101"], iat };
          this.idTokenParsed = { sub, auth_time: authTime, iat };
          return true;
        }
        async login(options) {
          if (options.prompt === "login") {
            typePassword(localStorage.getItem("idp_next_user") || owner);
          }
          window.location.assign(options.redirectUri);
        }
        async updateToken() {
          return false;
        }
        async logout() {}
      };
    }, OWNER);
  });

  async function lockOutWithAnUnsentAnswer(page) {
    await page.goto("");
    await setUpPin(page);
    await page.evaluate(
      async ({ note, owner }) => {
        const { queueSubmission } =
          await import("/subject-portal/src/sync-queue.js");
        await queueSubmission({
          subject_id: owner,
          diary_id: "inst_daily_diary",
          assignment_id: "assign_01",
          answers: { vssbp: 120, symptom_note: note },
          change_reason: "Initial Questionnaire Completion",
          username: owner,
        });
      },
      { note: FREE_TEXT, owner: OWNER }
    );
    await page.reload();
    for (let left = 4; left >= 0; left--) {
      await page.fill("#unlock-pin", "111111");
      await page.click("#btn-pin-unlock-confirm");
      if (left > 0) {
        await expect(page.locator("#pin-attempts-remaining")).toContainText(
          `${left} of 5`
        );
      }
    }
    await expect(page.locator("#pin-lockout-banner")).toBeVisible();
  }

  /** On a desktop and on a small phone, where the dialog has to scroll. */
  async function expectAccessibleLockScreen(page) {
    const desktop = page.viewportSize();
    for (const viewport of [{ width: 375, height: 667 }, desktop]) {
      await page.setViewportSize(viewport);
      const axe = await new AxeBuilder({ page })
        .include("#portal-pin-unlock-modal")
        .withTags(WCAG_AA_TAGS)
        .analyze();
      expect(axe.violations).toEqual([]);
    }
  }

  test("after three sets of new tries, only the reset is left, with its warning", async ({
    page,
  }) => {
    await lockOutWithAnUnsentAnswer(page);
    await page.evaluate(async (owner) => {
      const db = await new Promise((resolve, reject) => {
        const req = indexedDB.open(`SubjectPortalSyncDB_${owner}`);
        req.onsuccess = () => resolve(req.result);
        req.onerror = () => reject(req.error);
      });
      await new Promise((resolve, reject) => {
        const tx = db.transaction("config", "readwrite");
        const config = tx.objectStore("config");
        const req = config.get("pin_sign_in");
        req.onsuccess = () => {
          req.result.value.newTrySets = 3;
          config.put(req.result);
        };
        tx.oncomplete = resolve;
        tx.onerror = () => reject(tx.error);
      });
      db.close();
    }, OWNER);
    await page.reload();

    await expect(page.locator("#pin-lockout-banner")).toContainText(
      "clears the answers you have not sent"
    );
    await expect(page.locator("#btn-pin-sign-in-new-tries")).toBeHidden();
    await expectAccessibleLockScreen(page);
    await page.click("#btn-pin-unlock-reset");
    await expect(page.locator("#pin-reset-warning")).toContainText(
      "will permanently clear unsent survey drafts"
    );
    expect(await readSubmissionsOnDevice(page)).toHaveLength(1);
  });

  test("a reload keeps the lock, a fresh sign-in gives new tries, and the PIN opens the unsent answers", async ({
    page,
  }, testInfo) => {
    await lockOutWithAnUnsentAnswer(page);

    // The browser is still signed in, which is not enough.
    await page.reload();
    await expect(page.locator("#pin-lockout-banner")).toBeVisible();
    await expect(page.locator("#unlock-pin")).toBeDisabled();

    const signIn = page.locator("#btn-pin-sign-in-new-tries");
    await expect(signIn).toBeFocused();
    await expectAccessibleLockScreen(page);
    await page.screenshot({ path: testInfo.outputPath("pin-paused.png") });

    await signIn.click();
    await expect(page.locator("#pin-new-tries")).toContainText("5 new tries");
    await expect(page.locator("#pin-lockout-banner")).toBeHidden();
    await page.screenshot({ path: testInfo.outputPath("pin-new-tries.png") });
    expect(JSON.stringify(await readSubmissionsOnDevice(page))).not.toContain(
      FREE_TEXT
    );

    await page.fill("#unlock-pin", PIN);
    await page.click("#btn-pin-unlock-confirm");
    await expect(page.locator("#portal-pin-unlock-modal")).toBeHidden();
    const opened = await page.evaluate(async () => {
      const { refreshSubmissionsState, state } =
        await import("/subject-portal/src/index.js");
      await refreshSubmissionsState();
      return JSON.parse(JSON.stringify(state.submissions));
    });
    expect(opened).toHaveLength(1);
    expect(opened[0]).toMatchObject({
      status: "QUEUED",
      answers: { vssbp: 120, symptom_note: FREE_TEXT },
    });
  });

  test("someone else's sign-in leaves the first participant's lock and answers alone", async ({
    page,
  }) => {
    await lockOutWithAnUnsentAnswer(page);
    const before = await readSubmissionsOnDevice(page);
    expect(before).toHaveLength(1);

    await page.evaluate(
      (other) => localStorage.setItem("idp_next_user", other),
      OTHER
    );
    await page.click("#btn-pin-sign-in-new-tries");

    // The other participant has their own, empty, database and chooses a PIN.
    await setUpPin(page);
    expect(await page.content()).not.toContain(FREE_TEXT);
    expect(await readSubmissionsOnDevice(page)).toEqual(before);

    // Back to the first participant, whose browser session is all there is.
    await page.evaluate((owner) => {
      const idp = JSON.parse(localStorage.getItem("idp"));
      localStorage.setItem(
        "idp",
        JSON.stringify({ sub: owner, authTime: idp.authTime - 3600 })
      );
    }, OWNER);
    await page.reload();
    await expect(page.locator("#pin-lockout-banner")).toBeVisible();
    await expect(page.locator("#unlock-pin")).toBeDisabled();
  });
});

// The diary screens exist only in the demo build today.
test.describe("Signing a diary offline and through a dropped connection", () => {
  test.use({
    baseURL: "http://127.0.0.1:5175/subject-portal/",
    serviceWorkers: "block",
  });

  test.beforeEach(async ({ page }) => {
    await page.route("**/api/**", (route) =>
      route.fulfill(json({ error: "Not available" }, 503))
    );
    await page.route("**/reconsent/pending/**", (route) =>
      route.fulfill(json([]))
    );
    await page.route("**/api/v1/**/assignments/subject/*", (route) =>
      route.fulfill(
        json([
          {
            id: "assign_01",
            subject_id: PARTICIPANT,
            instrument_id: "inst_daily_diary",
            instrument_name: "Daily Health & Vital Diary",
            due_at: new Date(Date.now() + 4 * 3600 * 1000).toISOString(),
            end_date: new Date(Date.now() + 24 * 3600 * 1000).toISOString(),
            status: "PENDING",
          },
        ])
      )
    );
    const diary = {
      id: "inst_daily_diary",
      version_index: 1,
      name: "Daily Health & Vital Diary",
      description: "Please record your blood pressure and how you feel.",
      items: {
        vssbp: {
          label: "Systolic Blood Pressure (mmHg)",
          type: "numeric",
          required: true,
          min: 50,
          max: 250,
        },
        symptom_note: { label: "How do you feel?", type: "text" },
      },
    };
    await page.route("**/api/v1/**/instruments**", (route) =>
      route.fulfill(json([diary]))
    );
    await page.route("**/api/v1/**/instruments/*", (route) =>
      route.fulfill(json(diary))
    );
    await page.route("**/api/v1/participant/studies/*/eligibility", (route) =>
      route.fulfill(json({ activeConsentRevision: "v2.0" }))
    );
    await page.addInitScript((userId) => {
      sessionStorage.setItem("mock_user_id", userId);
      sessionStorage.setItem("mock_token", "mock_jwt_token_xyz_123"); // pragma: allowlist secret
    }, PARTICIPANT);
  });

  async function openDiary(page) {
    await page.goto("");
    await setUpPin(page);
    await page.click("#task-card-assign_01 .btn-start-task");
    await page.fill("#vssbp", "121");
    await page.fill("#symptom_note", FREE_TEXT);
  }

  async function sign(page, secret) {
    await page.fill("#sig-password", secret);
    await page.click("#btn-confirm-sig");
  }

  test("five wrong PINs pause offline signing, and the right PIN then no longer signs", async ({
    page,
  }) => {
    await openDiary(page);
    // The service worker that serves the app's files offline is blocked in these
    // tests, so the browser only reports that it is offline.
    await page.evaluate(() => {
      Object.defineProperty(navigator, "onLine", {
        configurable: true,
        get: () => false,
      });
      window.dispatchEvent(new Event("offline"));
    });
    await page.click("#btn-submit-questionnaire");
    const modal = page.locator("#portal-sign-modal");
    await expect(modal).toBeVisible();

    for (let attempt = 1; attempt <= 4; attempt++) {
      await sign(page, "111111");
      await expect(modal).toContainText("Incorrect Security PIN");
      await expect(page.locator("#sig-password")).toHaveValue("");
    }
    await sign(page, "111111");
    await expect(modal).toContainText("5 of 5");

    await sign(page, PIN);
    await expect(page.locator("#sig-password")).toHaveValue("");
    await expect(modal).toContainText("5 of 5");
    await expect(modal).toBeVisible();
    expect(await readSubmissionsOnDevice(page)).toEqual([]);

    // The pause is stored on the device, so a reload doesn't lift it.
    await page.reload();
    await expect(page.locator("#pin-lockout-banner")).toBeVisible();
    await expect(page.locator("#unlock-pin")).toBeDisabled();
  });

  test("a dropped submission is queued encrypted and repeated under the same key and time", async ({
    page,
  }) => {
    await page.route(
      "**/api/v1/participant/auth/signature-verification",
      (route) => route.fulfill(json({ sig_token: "e2e_sig_token" }))
    );
    const attempts = [];
    await page.route(
      "**/api/v1/participant/studies/*/epro/submissions",
      (route) => {
        attempts.push(route.request().postDataJSON());
        return route.abort("connectionreset");
      }
    );
    const envelopes = [];
    await page.route(
      "**/api/v1/participant/studies/*/offline-submissions",
      (route) => {
        const envelope = route.request().postDataJSON();
        envelopes.push(envelope);
        const [marker] = envelope.submissions.map((s) =>
          JSON.parse(s.offlineSyncMarkersJson)
        );
        return route.fulfill(
          json({
            results: [
              {
                status: "MERGED",
                sequence_number: marker.sequence_number,
                client_id: marker.client_id,
                answers: { vssbp: 122, symptom_note: FREE_TEXT },
              },
            ],
          })
        );
      }
    );

    await openDiary(page);
    await page.click("#btn-submit-questionnaire");
    await expect(page.locator("#portal-sign-modal")).toBeVisible();
    await sign(page, "ParticipantSecret!42"); // pragma: allowlist secret
    await expect(page.locator("#portal-sign-modal")).toBeHidden();

    expect(attempts).toHaveLength(1);
    expect(attempts[0].consentRevision).toBe("v2.0");
    const [queued] = await readSubmissionsOnDevice(page);
    expect(queued).toMatchObject({
      status: "QUEUED",
      idempotency_key: attempts[0].idempotencyKey,
      device_timestamp: attempts[0].deviceTimestampUtc,
    });
    expect(JSON.stringify(queued)).not.toContain(FREE_TEXT);

    await page.evaluate(async () => {
      const { syncOfflineQueue } = await import("/subject-portal/src/index.js");
      await syncOfflineQueue(false);
    });
    expect(envelopes).toHaveLength(1);
    expect(envelopes[0].submissions).toHaveLength(1);
    expect(envelopes[0].submissions[0]).toMatchObject({
      idempotencyKey: attempts[0].idempotencyKey,
      deviceTimestampUtc: attempts[0].deviceTimestampUtc,
      answersJson: attempts[0].answersJson,
      consentRevision: "v2.0",
    });

    // The server's merged answers are now on the device too, and not in the clear.
    const [merged] = await readSubmissionsOnDevice(page);
    expect(merged.status).toBe("MERGED");
    expect(merged.resolved_answers).toBeTruthy();
    expect(JSON.stringify(merged)).not.toContain(FREE_TEXT);
  });
});
