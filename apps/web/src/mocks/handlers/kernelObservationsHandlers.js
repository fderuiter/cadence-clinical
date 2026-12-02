import { http, HttpResponse } from "ui/testing";
import {
  decodeReasonHeader,
  readIdempotencyKey,
  readJsonBody,
  readRequiredReasonHeader,
} from "./shared.js";

function missingReasonResponse() {
  return HttpResponse.json(
    {
      title: "Reason for change required",
      status: 422,
      code: "K.Command.ReasonForChangeRequired",
      detail:
        "X-Change-Reason must contain at least 10 non-whitespace characters.",
    },
    {
      status: 422,
      headers: { "Content-Type": "application/problem+json" },
    }
  );
}

export function createKernelObservationsHandlers(store) {
  return [
    http.post("*/api/v1/kernel/observations", async ({ request }) => {
      const reason = readRequiredReasonHeader(request);
      if (!reason || reason.trim().length < 10) {
        return missingReasonResponse();
      }
      const idempotencyKey = readIdempotencyKey(request).trim();
      const body = await readJsonBody(request);
      const result = store.recordObservation(body, reason, idempotencyKey);
      if (result.conflict) {
        return HttpResponse.json(result.problem, {
          status: 409,
          headers: { "Content-Type": "application/problem+json" },
        });
      }
      if (result.invalid) {
        return HttpResponse.json(result.problem, {
          status: 422,
          headers: { "Content-Type": "application/problem+json" },
        });
      }
      return HttpResponse.json(result.data, {
        status: 201,
        headers: {
          Location: `/api/v1/kernel/observations/${result.data.ref}`,
        },
      });
    }),
    http.get(
      "*/api/v1/kernel/observations/:observationRef",
      ({ params, request }) => {
        const url = new URL(request.url);
        return HttpResponse.json(
          store.getObservation(
            decodeURIComponent(String(params.observationRef)),
            {
              studyCode:
                url.searchParams.get("studyId") ||
                url.searchParams.get("study_code") ||
                "",
              siteCode:
                url.searchParams.get("siteId") ||
                url.searchParams.get("site_code") ||
                "",
              subjectCode:
                url.searchParams.get("subjectId") ||
                url.searchParams.get("subject_code") ||
                "",
            }
          )
        );
      }
    ),
    http.post(
      "*/api/v1/kernel/observations/:observationRef/corrections",
      async ({ params, request }) => {
        const reason = decodeReasonHeader(request);
        if (!reason || reason.trim().length < 10) {
          return missingReasonResponse();
        }
        const body = await readJsonBody(request);
        const result = store.correctObservation(
          decodeURIComponent(String(params.observationRef)),
          body,
          reason
        );
        if (result.invalid) {
          return HttpResponse.json(result.problem, { status: 422 });
        }
        if (result.conflict) {
          return HttpResponse.json(result.problem, { status: 409 });
        }
        return HttpResponse.json(result.data);
      }
    ),
    http.post(
      "*/api/v1/kernel/observations/:observationRef/verifications",
      async ({ params, request }) => {
        const reason = decodeReasonHeader(request);
        if (!reason || reason.trim().length < 10) {
          return missingReasonResponse();
        }
        const body = await readJsonBody(request);
        const result = store.verifyObservation(
          decodeURIComponent(String(params.observationRef)),
          body,
          reason
        );
        if (result.conflict) {
          return HttpResponse.json(result.problem, { status: 409 });
        }
        return HttpResponse.json(result.data, { status: 201 });
      }
    ),
    http.post(
      "*/api/v1/kernel/observations/:observationRef/reviews",
      async ({ params, request }) => {
        const reason = decodeReasonHeader(request);
        if (!reason || reason.trim().length < 10) {
          return missingReasonResponse();
        }
        const body = await readJsonBody(request);
        const result = store.reviewObservation(
          decodeURIComponent(String(params.observationRef)),
          body,
          reason
        );
        if (result.conflict) {
          return HttpResponse.json(result.problem, { status: 409 });
        }
        return HttpResponse.json(result.data, { status: 201 });
      }
    ),
    http.post(
      "*/api/v1/kernel/assertions/:assertionRef/retraction",
      async ({ params, request }) => {
        const reason = decodeReasonHeader(request);
        if (!reason || reason.trim().length < 10) {
          return missingReasonResponse();
        }
        const body = await readJsonBody(request);
        const result = store.retractAssertion(
          decodeURIComponent(String(params.assertionRef)),
          body,
          reason
        );
        if (result.conflict) {
          return HttpResponse.json(result.problem, { status: 409 });
        }
        return HttpResponse.json(result.data);
      }
    ),
  ];
}
