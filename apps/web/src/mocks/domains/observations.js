import { DEMO_PARTICIPANTS } from "demo-fixtures";
import {
  ENROLLMENT_1001_UUID,
  OBS_1_UUID,
  OBS_2_UUID,
  OBS_3_UUID,
  OBS_4_UUID,
  cloneJson,
  computeContentHash,
  makeUuidFromIndex,
  subjectEnrollmentRef,
} from "./shared.js";

function createInitialObservations() {
  const obs1Ref = `observation:${OBS_1_UUID}`;
  const obs2Ref = `observation:${OBS_2_UUID}`;
  const obs3Ref = `observation:${OBS_3_UUID}`;
  const canonicalEnrollmentUuid =
    DEMO_PARTICIPANTS[0]?.enrollmentUuid || ENROLLMENT_1001_UUID;
  const enrollmentRef = `enrollment:${canonicalEnrollmentUuid}`;

  const makeObs = (
    ref,
    concept,
    value,
    recordedAt,
    { sdvRequired = true, medicalReviewRequired = false } = {}
  ) => ({
    ref,
    enrollment_ref: enrollmentRef,
    concept,
    value,
    observed_at: recordedAt,
    version: 1,
    sdv_required: sdvRequired,
    medical_review_required: medicalReviewRequired,
    locks: [],
    revisions: [
      {
        number: 1,
        value: cloneJson(value),
        reason_for_change: "Initial baseline assessment entry",
        recorded_by: "usr-crc-01",
        recorded_at: recordedAt,
        recorded_until: null,
      },
    ],
    assertions: [],
    audit: [
      {
        sequence: 1,
        recorded_at: recordedAt,
        actor_id: "usr-crc-01",
        action: "observation.record",
        subject: ref,
        version: 1,
        reason_for_change: "Initial baseline assessment entry",
      },
    ],
  });

  return new Map([
    [
      obs1Ref,
      makeObs(
        obs1Ref,
        "SYSBP",
        { type: "quantity", value: "128", unit: "mm[Hg]", comparator: null },
        "2026-08-01T09:15:00Z"
      ),
    ],
    [
      obs2Ref,
      makeObs(
        obs2Ref,
        "DIABP",
        { type: "quantity", value: "82", unit: "mm[Hg]", comparator: null },
        "2026-08-01T09:16:00Z"
      ),
    ],
    [
      obs3Ref,
      makeObs(
        obs3Ref,
        "PULSE",
        { type: "quantity", value: "72", unit: "/min", comparator: null },
        "2026-08-01T09:17:00Z",
        { sdvRequired: true, medicalReviewRequired: true }
      ),
    ],
  ]);
}

export function createObservationsDomain(ctx) {
  const { state, nextCounter } = ctx;

  state.observations = createInitialObservations();
  state.idempotentObservationRecords = new Map();

  function seed() {
    state.observations = createInitialObservations();
    state.idempotentObservationRecords = new Map();
    state.observations.set(`observation:${OBS_4_UUID}`, {
      ref: `observation:${OBS_4_UUID}`,
      enrollment_ref: `enrollment:${ENROLLMENT_1001_UUID}`,
      concept: "VSCOMM",
      value: { type: "text", value: "Seated rest 5 minutes prior to cuff." },
      observed_at: "2026-08-01T09:18:00Z",
      version: 1,
      sdv_required: false,
      medical_review_required: false,
      locks: [],
      revisions: [
        {
          number: 1,
          value: {
            type: "text",
            value: "Seated rest 5 minutes prior to cuff.",
          },
          reason_for_change: "Initial baseline vital signs note",
          recorded_by: "usr-crc-01",
          recorded_at: "2026-08-01T09:18:00Z",
          recorded_until: null,
        },
      ],
      assertions: [],
      audit: [
        {
          sequence: 1,
          recorded_at: "2026-08-01T09:18:00Z",
          actor_id: "usr-crc-01",
          action: "observation.record",
          subject: `observation:${OBS_4_UUID}`,
          version: 1,
          reason_for_change: "Initial baseline vital signs note",
        },
      ],
    });
  }

  function normalizeObservationRef(rawRef) {
    const trimmed = String(rawRef || "")
      .trim()
      .split("@")[0];
    const bare = trimmed.replace(/^observation:/i, "");
    const canonicalBare =
      /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(
        bare
      )
        ? bare.toLowerCase()
        : bare;
    return `observation:${canonicalBare}`;
  }

  function getObservation(observationRef, scopeHint = {}) {
    const normalized = normalizeObservationRef(observationRef);
    const canonicalEnrollmentUuid =
      DEMO_PARTICIPANTS[0]?.enrollmentUuid || ENROLLMENT_1001_UUID;
    let obs = state.observations.get(normalized);
    if (!obs) {
      obs = {
        ref: normalized,
        enrollment_ref: `enrollment:${canonicalEnrollmentUuid}`,
        concept: "SYSBP",
        value: {
          type: "quantity",
          value: "124",
          unit: "mm[Hg]",
          comparator: null,
        },
        observed_at: "2026-08-01T09:15:00Z",
        version: 1,
        sdv_required: true,
        medical_review_required: false,
        locks: [],
        revisions: [
          {
            number: 1,
            value: {
              type: "quantity",
              value: "124",
              unit: "mm[Hg]",
              comparator: null,
            },
            reason_for_change: "Initial observation capture",
            recorded_by: "usr-crc-01",
            recorded_at: "2026-08-01T09:15:00Z",
            recorded_until: null,
          },
        ],
        assertions: [],
        audit: [
          {
            sequence: 1,
            recorded_at: "2026-08-01T09:15:00Z",
            actor_id: "usr-crc-01",
            action: "observation.record",
            subject: normalized,
            version: 1,
            reason_for_change: "Initial observation capture",
          },
        ],
      };
      state.observations.set(normalized, obs);
    }
    const result = cloneJson(obs);
    const hintStudy = String(scopeHint?.studyCode || "").trim();
    const hintSite = String(scopeHint?.siteCode || "").trim();
    const hintSubject = String(scopeHint?.subjectCode || "").trim();
    if (hintStudy || hintSite || hintSubject) {
      const matchedSubject = state.subjects.find((subj) => {
        if (
          hintStudy &&
          String(subj.study_id || "").toUpperCase() !== hintStudy.toUpperCase()
        ) {
          return false;
        }
        if (
          hintSite &&
          String(subj.site_id || "").toUpperCase() !== hintSite.toUpperCase()
        ) {
          return false;
        }
        if (hintSubject && subj.subject_id !== hintSubject) {
          return false;
        }
        return true;
      });
      if (matchedSubject) {
        result.enrollment_ref = subjectEnrollmentRef(matchedSubject);
      }
    }
    return result;
  }

  function reservedCallerNullFlavorFailure(value) {
    const valueReason =
      value?.type === "missing" ? String(value.reason || "").toLowerCase() : "";
    if (
      valueReason === "masked" ||
      valueReason === "notasked" ||
      valueReason === "not_asked"
    ) {
      return {
        invalid: true,
        problem: {
          title: "Invalid observation value",
          status: 422,
          code: "K.Observation.ValueInvalid",
          detail: `Null flavor '${value.reason}' is system-reserved and cannot be recorded by callers.`,
        },
      };
    }
    return null;
  }

  function canonicalJson(value) {
    if (value === null || typeof value !== "object") {
      return JSON.stringify(value);
    }
    if (Array.isArray(value)) {
      return `[${value.map((item) => canonicalJson(item)).join(",")}]`;
    }
    const keys = Object.keys(value)
      .filter((key) => value[key] !== undefined)
      .sort();
    return `{${keys
      .map((key) => `${JSON.stringify(key)}:${canonicalJson(value[key])}`)
      .join(",")}}`;
  }

  function hasExistingObservation(normalizedRef) {
    if (state.observations.has(normalizedRef)) {
      return true;
    }
    if (state.forms instanceof Map) {
      for (const form of state.forms.values()) {
        const items = Array.isArray(form?.items) ? form.items : [];
        if (
          items.some(
            (it) =>
              it?.observation_id &&
              normalizeObservationRef(it.observation_id) === normalizedRef
          )
        ) {
          return true;
        }
      }
    }
    return false;
  }

  ctx.getObservation = getObservation;

  function recordRevisionJudgment({
    observationRef,
    body,
    reason,
    kind,
    uuidPrefix,
    actorId,
    duplicateCode,
    duplicateTitle,
    duplicateNoun,
    auditAction,
    activityVerb,
  }) {
    const normalized = normalizeObservationRef(observationRef);
    if (!state.observations.has(normalized)) {
      getObservation(normalized);
    }
    const target = state.observations.get(normalized);
    const currentRev =
      target.revisions[target.revisions.length - 1]?.number ?? 1;
    const requestedRev = Number(body?.revision ?? currentRev);
    if (requestedRev !== Number(currentRev)) {
      return {
        conflict: true,
        problem: {
          title: "Stale observation revision",
          status: 409,
          code: "K.Assertion.RevisionStale",
          detail: `Observation is at revision ${currentRev}, requested ${requestedRev}.`,
        },
      };
    }
    const rawObsUuid = normalized.replace(/^observation:/, "");
    const hasOpenQuery = (target.assertions || []).some(
      (a) => String(a.kind).toLowerCase() === "queried" && !a.retracted_at
    );
    if (hasOpenQuery) {
      return {
        conflict: true,
        problem: {
          title: "Observation has an open query",
          status: 409,
          code: "K.Assertion.QueryOpen",
          detail: `Observation ${normalized} has an open query that must be closed before ${duplicateNoun}.`,
        },
      };
    }
    const lowerKind = kind.toLowerCase();
    const alreadyExists = (target.assertions || []).some(
      (a) =>
        String(a.kind).toLowerCase() === lowerKind &&
        !a.retracted_at &&
        Number(a.revision) === Number(requestedRev)
    );
    if (alreadyExists) {
      return {
        conflict: true,
        problem: {
          title: duplicateTitle,
          status: 409,
          code: duplicateCode,
          detail: `Observation ${normalized} revision ${requestedRev} already has an active ${duplicateNoun}.`,
        },
      };
    }
    const idx = nextCounter();
    const assertionUuid =
      body?.assertion_id || makeUuidFromIndex(uuidPrefix, idx);
    const assertionRef = `assertion:${assertionUuid}`;
    const now = new Date().toISOString();
    const assertionEntry = {
      assertion_id: assertionUuid,
      ref: assertionRef,
      kind,
      target: normalized,
      revision: requestedRev,
      text: null,
      asserted_by: actorId,
      asserted_at: now,
      reason,
      reason_for_change: reason,
      retracted_at: null,
    };
    target.assertions.push(cloneJson(assertionEntry));
    target.audit.push({
      sequence: nextCounter(),
      recorded_at: now,
      actor_id: actorId,
      action: auditAction,
      subject: assertionRef,
      version: 1,
      reason_for_change: reason,
    });
    for (const form of state.forms.values()) {
      if (form.items.some((it) => it.observation_id === rawObsUuid)) {
        form.assertions.push(cloneJson(assertionEntry));
      }
    }
    ctx.recordActivity(
      activityVerb,
      "quality",
      "assertion",
      assertionRef,
      actorId
    );
    return {
      conflict: false,
      data: {
        ref: assertionRef,
        kind,
        target: normalized,
        revision: requestedRev,
        retracts: null,
        asserted_at: now,
        asserted_by: actorId,
      },
    };
  }

  const methods = {
    getObservation,

    recordObservation(body, reasonForChange, idempotencyKey = "") {
      const suppliedId = String(body?.observation_id ?? "").trim();
      const suppliedNormalized = suppliedId
        ? normalizeObservationRef(suppliedId)
        : null;
      const canonicalEnrollmentUuid =
        DEMO_PARTICIPANTS[0]?.enrollmentUuid || ENROLLMENT_1001_UUID;
      const enrollmentRef =
        body?.enrollment_ref || `enrollment:${canonicalEnrollmentUuid}`;
      const concept = body?.concept || "SYSBP";
      const trimmedReason =
        String(reasonForChange || "").trim() ||
        "Initial clinical observation entry";
      const trimmedIdempotencyKey = String(idempotencyKey || "").trim();
      const fingerprint = canonicalJson({
        observation_id: suppliedNormalized,
        enrollment_ref: enrollmentRef,
        concept,
        value: body?.value ?? null,
        observed_at: body?.observed_at ?? null,
        reason_for_change: trimmedReason,
      });

      if (
        trimmedIdempotencyKey &&
        state.idempotentObservationRecords.has(trimmedIdempotencyKey)
      ) {
        const prior = state.idempotentObservationRecords.get(
          trimmedIdempotencyKey
        );
        if (prior.fingerprint !== fingerprint) {
          return {
            conflict: true,
            problem: {
              title: "K.Command.IdempotencyConflict",
              status: 409,
              code: "K.Command.IdempotencyConflict",
              detail:
                "The idempotency key was already used with a different payload.",
            },
          };
        }
        return {
          replayed: true,
          invalid: false,
          conflict: false,
          data: cloneJson(prior.response),
        };
      }

      if (suppliedNormalized && hasExistingObservation(suppliedNormalized)) {
        return {
          conflict: true,
          problem: {
            title: "K.Aggregate.AlreadyExists",
            status: 409,
            code: "K.Aggregate.AlreadyExists",
            detail: "An aggregate with the same identity already exists.",
          },
        };
      }
      const reservedFailure = reservedCallerNullFlavorFailure(body?.value);
      if (reservedFailure) return reservedFailure;
      if (!body?.value) {
        return {
          invalid: true,
          problem: {
            title: "Invalid observation value",
            status: 422,
            code: "K.Observation.ValueInvalid",
            detail:
              "A value is required: a quantity, coded, text, boolean, dateTime or missing value.",
          },
        };
      }
      const normalized =
        suppliedNormalized ||
        normalizeObservationRef(makeUuidFromIndex("00006400", nextCounter()));
      const now = new Date().toISOString();
      const observedAt = body?.observed_at || now;
      const nextValue = cloneJson(body.value);
      const record = {
        ref: normalized,
        enrollment_ref: enrollmentRef,
        concept,
        value: nextValue,
        observed_at: observedAt,
        version: 1,
        sdv_required: body?.sdv_required !== false,
        medical_review_required: Boolean(body?.medical_review_required),
        locks: [],
        revisions: [
          {
            number: 1,
            value: cloneJson(nextValue),
            reason_for_change: trimmedReason,
            recorded_by: "usr-crc-01",
            recorded_at: now,
            recorded_until: null,
          },
        ],
        assertions: [],
        audit: [
          {
            sequence: 1,
            recorded_at: now,
            actor_id: "usr-crc-01",
            action: "observation.record",
            subject: normalized,
            version: 1,
            reason_for_change: trimmedReason,
          },
        ],
      };
      state.observations.set(normalized, record);
      ctx.recordActivity(
        "observation.recorded",
        "collection",
        "observation",
        normalized,
        "usr-crc-01"
      );
      const response = {
        ref: normalized,
        enrollment_ref: enrollmentRef,
        value: cloneJson(nextValue),
        version: 1,
        revision: 1,
      };
      if (trimmedIdempotencyKey) {
        state.idempotentObservationRecords.set(trimmedIdempotencyKey, {
          fingerprint,
          response: cloneJson(response),
        });
      }
      return {
        invalid: false,
        conflict: false,
        data: response,
      };
    },

    correctObservation(observationRef, body, reasonForChange) {
      const reservedFailure = reservedCallerNullFlavorFailure(body?.value);
      if (reservedFailure) return reservedFailure;
      const normalized = normalizeObservationRef(observationRef);
      const existing = state.observations.get(normalized);
      if (!existing) {
        getObservation(normalized);
      }
      const target = state.observations.get(normalized);
      const expectedVersion = Number(body?.expected_version ?? target.version);
      if (expectedVersion !== Number(target.version)) {
        return {
          conflict: true,
          problem: {
            title: "Observation version conflict",
            status: 409,
            code: "K.Collection.RevisionStale",
            detail: `Expected version ${expectedVersion} but observation is at version ${target.version}.`,
          },
        };
      }

      const now = new Date().toISOString();
      const nextRevision = target.revisions.length + 1;
      const nextVersion = Number(target.version) + 1;
      const prevRev = target.revisions[target.revisions.length - 1];
      if (prevRev && !prevRev.recorded_until) {
        prevRev.recorded_until = now;
      }

      const nextValue = cloneJson(body.value);
      target.value = nextValue;
      target.version = nextVersion;
      target.revisions.push({
        number: nextRevision,
        value: cloneJson(nextValue),
        reason_for_change: reasonForChange || "Clinical observation correction",
        recorded_by: "usr-crc-01",
        recorded_at: now,
        recorded_until: null,
      });
      target.audit.push({
        sequence: target.audit.length + 1,
        recorded_at: now,
        actor_id: "usr-crc-01",
        action: "observation.correct",
        subject: normalized,
        version: nextVersion,
        reason_for_change: reasonForChange || "Clinical observation correction",
      });

      const rawObsUuid = normalized.replace(/^observation:/, "");
      for (const form of state.forms.values()) {
        let touched = false;
        for (const item of form.items) {
          if (item.observation_id === rawObsUuid) {
            item.value = cloneJson(nextValue);
            item.revision = nextRevision;
            item.recorded_at = now;
            item.recorded_by = "usr-crc-01";
            touched = true;
          }
        }
        if (touched) {
          form.version = Number(form.version) + 1;
          form.content_hash = computeContentHash(form.items);
          for (const sig of form.signatures) {
            sig.superseded = true;
          }
        }
      }

      for (const query of state.queries.values()) {
        if (query.observation_id === rawObsUuid) {
          query.current_revision = nextRevision;
          query.value_changed = nextRevision > Number(query.revision);
        }
      }

      ctx.recordActivity(
        "observation.corrected",
        "collection",
        "observation",
        normalized,
        "usr-crc-01"
      );

      return {
        conflict: false,
        data: {
          ref: normalized,
          enrollment_ref: body?.enrollment_ref || target.enrollment_ref,
          value: cloneJson(nextValue),
          version: nextVersion,
          revision: nextRevision,
        },
      };
    },

    verifyObservation(
      observationRef,
      body,
      reason = "Source data verified in demo session"
    ) {
      return recordRevisionJudgment({
        observationRef,
        body,
        reason,
        kind: "Verified",
        uuidPrefix: "00008000",
        actorId: "usr-cra-01",
        duplicateCode: "K.Assertion.AlreadyVerified",
        duplicateTitle: "Observation revision is already verified",
        duplicateNoun: "verification",
        auditAction: "assertion.verified",
        activityVerb: "observation.verified",
      });
    },

    reviewObservation(
      observationRef,
      body,
      reason = "Medically reviewed in demo session"
    ) {
      return recordRevisionJudgment({
        observationRef,
        body,
        reason,
        kind: "Reviewed",
        uuidPrefix: "00008200",
        actorId: "usr-mm-01",
        duplicateCode: "K.Assertion.AlreadyReviewed",
        duplicateTitle: "Observation revision is already reviewed",
        duplicateNoun: "medical review",
        auditAction: "assertion.reviewed",
        activityVerb: "observation.reviewed",
      });
    },

    retractAssertion(
      assertionRef,
      body,
      reason = "Verification withdrawn in demo session"
    ) {
      const rawAssertionRef = String(assertionRef).split("@")[0];
      const normalized = rawAssertionRef.startsWith("assertion:")
        ? rawAssertionRef
        : `assertion:${rawAssertionRef}`;
      const rawUuid = normalized.replace(/^assertion:/, "");
      const now = new Date().toISOString();
      let targetObsRef = `observation:${OBS_1_UUID}`;
      let retractedKind = "Verified";

      for (const obs of state.observations.values()) {
        for (const a of obs.assertions) {
          if (a.ref === normalized || a.assertion_id === rawUuid) {
            if (a.retracted_at) {
              return {
                conflict: true,
                problem: {
                  title: "Assertion already retracted",
                  status: 409,
                  code: "K.Assertion.AlreadyRetracted",
                  detail: `Assertion ${normalized} was already retracted.`,
                },
              };
            }
            a.retracted_at = now;
            targetObsRef = a.target || obs.ref;
            retractedKind = a.kind || retractedKind;
          }
        }
      }

      for (const form of state.forms.values()) {
        for (const a of form.assertions) {
          if (a.assertion_id === rawUuid) {
            a.retracted_at = now;
            targetObsRef = a.target || targetObsRef;
            retractedKind = a.kind || retractedKind;
          }
        }
      }

      const idx = nextCounter();
      const retractionId =
        body?.assertion_id || makeUuidFromIndex("00008100", idx);
      const retractionRef = `assertion:${retractionId}`;
      const actorId =
        String(retractedKind).toLowerCase() === "reviewed"
          ? "usr-mm-01"
          : "usr-cra-01";
      ctx.recordActivity(
        "assertion.retracted",
        "quality",
        "assertion",
        retractionRef,
        actorId,
        reason
      );
      return {
        conflict: false,
        data: {
          ref: retractionRef,
          kind: retractedKind,
          target: targetObsRef,
          revision: null,
          retracts: normalized,
          asserted_at: now,
          asserted_by: actorId,
        },
      };
    },
  };

  return { seed, methods };
}
