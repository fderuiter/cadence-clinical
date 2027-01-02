import { http, HttpResponse } from "msw";
import { DEMO_TENANT_UUID } from "demo-fixtures";
import { demoNowIso } from "../../utils/demoMode.js";
import { evaluateAuditorWriteGuard, resolveDemoCaller } from "../demoPolicy.js";
import {
  createInitialDispositionDecisions,
  createInitialLegalHolds,
  DEMO_CHECKPOINT,
  MAX_VERIFY_ENTRIES,
} from "./kernelProvenanceFixtures.js";
import {
  evaluateCheckpointVerification,
  normalizePem,
  problemJson,
  validatePlaceRequest,
  validateReleaseHeaders,
} from "./kernelProvenanceValidators.js";
import {
  readIdempotencyKey,
  readJsonBody,
  readRequiredReasonHeader,
} from "./shared.js";

function guardAuditorWrite(request, fallbackMessage) {
  const caller = resolveDemoCaller(request);
  const auditorBlock = evaluateAuditorWriteGuard(caller, "POST");
  if (auditorBlock) {
    return {
      caller,
      error: problemJson(
        403,
        "K.Authorization.Denied",
        "Authorization denied",
        auditorBlock.detail || fallbackMessage
      ),
    };
  }
  return { caller, error: null };
}

function readReason(request, body) {
  return (
    readRequiredReasonHeader(request) || String(body?.reason || "")
  ).trim();
}

export function createKernelProvenanceHandlers() {
  const legalHolds = createInitialLegalHolds();
  const dispositionDecisions = createInitialDispositionDecisions();
  let holdSeq = legalHolds.length + 1;

  return [
    http.get("*/api/v1/kernel/evidence/audit/checkpoints/latest", () =>
      HttpResponse.json({ ...DEMO_CHECKPOINT })
    ),

    http.post(
      "*/api/v1/kernel/evidence/audit/checkpoints/verify",
      async ({ request }) => {
        const body = await readJsonBody(request);
        const checkpoint = body?.checkpoint;
        const entries = body?.entries;
        if (
          !checkpoint ||
          typeof checkpoint !== "object" ||
          !Array.isArray(entries)
        ) {
          return problemJson(
            400,
            "K.AuditCheckpoint.VerificationRequestInvalid",
            "Verification request invalid",
            "Both a signed checkpoint envelope and an entries array are required."
          );
        }
        if (entries.length > MAX_VERIFY_ENTRIES) {
          return problemJson(
            413,
            "K.AuditCheckpoint.VerificationPayloadTooLarge",
            "Verification payload too large",
            `At most ${MAX_VERIFY_ENTRIES} audit entries may be verified per request.`
          );
        }
        return HttpResponse.json(
          evaluateCheckpointVerification(
            checkpoint,
            entries,
            normalizePem(body?.public_key_pem)
          )
        );
      }
    ),

    http.get("*/api/v1/kernel/governance/legal-holds", ({ request }) => {
      const includeReleased =
        new URL(request.url).searchParams.get("include_released") === "true";
      const result = includeReleased
        ? [...legalHolds]
        : legalHolds.filter((h) => h.status === "Active");
      return HttpResponse.json(result);
    }),

    http.post("*/api/v1/kernel/governance/legal-holds", async ({ request }) => {
      const { caller, error: authError } = guardAuditorWrite(
        request,
        "Read-only auditors cannot place legal holds."
      );
      if (authError) return authError;

      const body = await readJsonBody(request);
      const scope = String(body?.scope || "").trim();
      const scopeKey = String(body?.scope_key || "").trim();
      const reason = readReason(request, body);
      const idempotencyKey = readIdempotencyKey(request).trim();

      const validationError = validatePlaceRequest({
        scope,
        scopeKey,
        reason,
        idempotencyKey,
      });
      if (validationError) return validationError;

      const created = {
        hold_id:
          body?.hold_id ||
          `0195a8f1-${String(1000 + holdSeq++).padStart(4, "0")}-7a10-8000-000000000099`,
        tenant_id: DEMO_TENANT_UUID,
        scope,
        scope_key: scopeKey,
        status: "Active",
        reason,
        placed_by: caller.username || "QA Custodian",
        placed_at_utc: demoNowIso(),
        released_by: null,
        released_at_utc: null,
        release_reason: null,
      };
      legalHolds.unshift(created);
      return HttpResponse.json(created, { status: 200 });
    }),

    http.post(
      "*/api/v1/kernel/governance/legal-holds/:holdId/release",
      async ({ params, request }) => {
        const { caller, error: authError } = guardAuditorWrite(
          request,
          "Read-only auditors cannot release legal holds."
        );
        if (authError) return authError;

        const holdId = decodeURIComponent(String(params.holdId || ""));
        const body = await readJsonBody(request);
        const reason = readReason(request, body);
        const headerError = validateReleaseHeaders(
          reason,
          readIdempotencyKey(request).trim()
        );
        if (headerError) return headerError;

        const target = legalHolds.find((h) => h.hold_id === holdId);
        if (!target) {
          return problemJson(
            404,
            "K.LegalHold.NotFound",
            "Legal hold not found",
            "The requested legal hold was not found in this tenant."
          );
        }
        if (target.status !== "Active") {
          return problemJson(
            409,
            "K.LegalHold.AlreadyReleased",
            "Legal hold already released",
            "The legal hold has already been released."
          );
        }

        target.status = "Released";
        target.released_by = caller.username || "QA Custodian";
        target.released_at_utc = demoNowIso();
        target.release_reason = reason;
        return HttpResponse.json({ ...target }, { status: 200 });
      }
    ),

    http.get("*/api/v1/kernel/governance/disposition-decisions", () =>
      HttpResponse.json([...dispositionDecisions])
    ),
  ];
}
