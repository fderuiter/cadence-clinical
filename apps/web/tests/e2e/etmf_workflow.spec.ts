import {
  liveTest as test,
  expect,
  assertNoMswActive,
} from "./helpers/liveTest";
import AxeBuilder from "@axe-core/playwright";

const seededStudyCode = process.env.LIVE_E2E_STUDY_CODE || "";
const liveStudyKey = process.env.LIVE_E2E_STUDY_KEY || "";
const liveSiteKey = process.env.LIVE_E2E_SITE_KEY || "";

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

    const atlasAudit = await new AxeBuilder({ page }).include("#app").analyze();
    expect(atlasAudit.violations).toEqual([]);

    await page.goto(
      `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}?stage=closeout&section=exports`
    );
    await page.waitForLoadState("networkidle");
    await expect(page.locator("#study-canvas")).toBeVisible();
    await expect(page.locator("#zoom-study")).toContainText(seededStudyCode);
    expect(serverErrors).toEqual([]);
  });

  test("should upload, preview, sign off with 21 CFR Part 11 X-Sig-Token, and verify persisted eTMF signature evidence in PostgreSQL 18", async ({
    page,
  }) => {
    test.skip(
      !liveStudyKey || !liveSiteKey,
      "Run via LiveStackBrowserE2ETests with LIVE_E2E_STUDY_KEY and LIVE_E2E_SITE_KEY."
    );

    await page.goto(
      seededStudyCode
        ? `/cadence-clinical/studies/${encodeURIComponent(seededStudyCode)}`
        : "/cadence-clinical/studies"
    );
    await page.waitForLoadState("networkidle");

    // 1. Invalid DIA TMF taxonomy code is rejected (400 Bad Request)
    const invalidResp = await page.request.post("/api/v1/atlas/documents", {
      data: {
        study_key: liveStudyKey,
        site_key: liveSiteKey,
        tmf_zone_code: "99.99.99",
        title: "Invalid TMF Artifact",
        file_name: "invalid.pdf",
        content_type: "application/pdf",
        content_base64: Buffer.from("%PDF-1.7 invalid").toString("base64"),
        reason_for_change: "Negative DIA TMF taxonomy check",
      },
    });
    expect(invalidResp.status()).toBe(400);

    // 2. Upload DRAFT essential document (DIA TMF 05.02.02 Financial Disclosure)
    const draftPdfBase64 = Buffer.from(
      "%PDF-1.7\n% Cadence eTMF Live E2E Draft Financial Disclosure\n"
    ).toString("base64");
    const uploadDraftResp = await page.request.post("/api/v1/atlas/documents", {
      data: {
        study_key: liveStudyKey,
        site_key: liveSiteKey,
        tmf_zone_code: "05.02.02",
        title: "Financial Disclosure Draft",
        file_name: "financial-disclosure-draft.pdf",
        content_type: "application/pdf",
        content_base64: draftPdfBase64,
        reason_for_change: "Initial eTMF draft upload",
        status: "DRAFT",
      },
    });
    expect(uploadDraftResp.status()).toBe(201);
    const draftDoc = await uploadDraftResp.json();
    expect(draftDoc.document_id).toBeTruthy();
    expect(draftDoc.tmf_zone).toBe(5);
    expect(draftDoc.tmf_section).toBe("05.02");
    expect(draftDoc.artifact_name).toBe("Financial Disclosure");
    expect(draftDoc.sha256_digest).toMatch(/^[a-f0-9]{64}$/i);

    // 3. Retrieve/preview uploaded document descriptor and verify study binder listing
    const previewResp = await page.request.get(
      `/api/v1/atlas/documents/${encodeURIComponent(draftDoc.document_id)}`
    );
    expect(previewResp.status()).toBe(200);
    const previewDoc = await previewResp.json();
    expect(previewDoc.document_id).toBe(draftDoc.document_id);
    expect(previewDoc.file_name).toBe("financial-disclosure-draft.pdf");
    expect(previewDoc.sha256_digest).toBe(draftDoc.sha256_digest);

    // 4. Issue real 21 CFR Part 11 HS256 X-Sig-Token for regulatory sign-off via LiveStackSigningProxy
    const sigResp = await page.request.post(
      "/api/v1/auth/signature-verification",
      {
        data: {
          action: "/api/v1/atlas/documents",
          semantic_action: "kernel.artifact.approve",
        },
      }
    );
    expect(sigResp.status()).toBe(200);
    const sigBody = await sigResp.json();
    expect(typeof sigBody.sig_token).toBe("string");
    expect(sigBody.sig_token.split(".")).toHaveLength(3);
    expect(sigBody.expires_in).toBe(60);

    // 5. File signed APPROVED FDA Form 1572 (05.02.01) with Part 11 manifestation and verify persisted signed version
    const signedAtUtc = new Date().toISOString();
    const signedPdfBase64 = Buffer.from(
      "%PDF-1.7\n% Cadence eTMF Live E2E Signed FDA Form 1572\n"
    ).toString("base64");
    const uploadSignedResp = await page.request.post(
      "/api/v1/atlas/documents",
      {
        headers: {
          "X-Sig-Token": sigBody.sig_token,
        },
        data: {
          study_key: liveStudyKey,
          site_key: liveSiteKey,
          tmf_zone_code: "05.02.01",
          title: "Signed FDA Form 1572",
          file_name: "fda-1572-signed.pdf",
          content_type: "application/pdf",
          content_base64: signedPdfBase64,
          reason_for_change: "eTMF 21 CFR Part 11 regulatory sign-off",
          status: "APPROVED",
          signer: "Dr. Elena Vance, MD",
          signed_at_utc: signedAtUtc,
          signature_receipt_id: `sig-rcpt-${Date.now()}`,
          signature_manifestation:
            "Signed by Dr. Elena Vance, MD for Site Activation Approval",
        },
      }
    );
    expect(uploadSignedResp.status()).toBe(201);
    const signedDoc = await uploadSignedResp.json();
    expect(signedDoc.document_id).toBeTruthy();
    expect(signedDoc.status).toBe("APPROVED");
    expect(signedDoc.signer).toBe("Dr. Elena Vance, MD");

    // 6. Verify study binder contains both documents and DIA TMF completeness counts only APPROVED 05.02.01
    const binderResp = await page.request.get(
      `/api/v1/atlas/documents/studies/${encodeURIComponent(liveStudyKey)}?siteKey=${encodeURIComponent(liveSiteKey)}`
    );
    expect(binderResp.status()).toBe(200);
    const binderDocs = await binderResp.json();
    const binderIds = binderDocs.map(
      (d: { document_id: string }) => d.document_id
    );
    expect(binderIds).toContain(draftDoc.document_id);
    expect(binderIds).toContain(signedDoc.document_id);

    const completenessResp = await page.request.get(
      `/api/v1/atlas/documents/studies/${encodeURIComponent(liveStudyKey)}/completeness?siteKey=${encodeURIComponent(liveSiteKey)}&expectedArtifactCodes=05.02.01,05.02.02`
    );
    expect(completenessResp.status()).toBe(200);
    const completeness = await completenessResp.json();
    expect(completeness.expected_count).toBe(2);
    expect(completeness.present_count).toBe(1);
    expect(completeness.completeness_percentage).toBe(50);
    expect(completeness.present_artifacts).toContain("FDA Form 1572");
    expect(completeness.missing_artifacts).toContain("Financial Disclosure");

    // 7. Verify immutable persisted 21 CFR Part 11 signature evidence in PostgreSQL 18
    const evidenceResp = await page.request.get(
      `/api/v1/atlas/documents/${encodeURIComponent(signedDoc.document_id)}/signature-evidence`
    );
    expect(evidenceResp.status()).toBe(200);
    const evidence = await evidenceResp.json();
    expect(evidence.document_id).toBe(signedDoc.document_id);
    expect(evidence.tmf_zone_code).toBe("05.02.01");
    expect(evidence.is_signed).toBe(true);
    expect(evidence.signer).toBe("Dr. Elena Vance, MD");
    expect(evidence.signature_manifestation).toContain("Dr. Elena Vance, MD");
    expect(evidence.sha256_digest).toBe(signedDoc.sha256_digest);
  });
});
