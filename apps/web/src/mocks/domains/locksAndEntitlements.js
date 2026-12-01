import { DEMO_SITES, getDemoPersonaForWorkspace } from "demo-fixtures";
import {
  findCommercialTier,
  PRE_RELEASE_ENVIRONMENT_NOTICE,
} from "../../catalog/productCatalog.js";
import { demoNowIso, demoNowMs } from "../../utils/demoMode.js";
import {
  DEMO_SUBSCRIPTION_UUID,
  DEMO_TENANT_UUID,
  ENROLLMENT_1001_UUID,
  SITE_101_UUID,
  STUDY_REF,
  cloneJson,
  resolveCollectionTitle,
  resolveEnrollmentByIdOrCode,
  resolveSiteUuid,
  subjectEnrollmentRef,
  subjectEnrollmentUuid,
} from "./shared.js";

function isNotAskedObservationValue(value) {
  if (!value || value.type !== "missing") return false;
  const normalized = String(value.reason || "").toLowerCase();
  return normalized === "notasked" || normalized === "not_asked";
}

export function createLocksAndEntitlementsDomain(ctx) {
  const { state } = ctx;

  state.locks = [];
  state.demoLocks = [];
  state.entitlements = null;

  function seed() {
    state.locks = [
      {
        id: "lock-demo-01",
        study_id: "DEMO-01",
        site_id: "SITE-101",
        subject_id: "SUBJ-1001",
        scope: "VISIT",
        status: "UNLOCKED",
        updated_at: "2026-08-01T12:00:00Z",
      },
    ];

    const seededAt = demoNowIso();
    state.demoLocks = [
      {
        ref: "assertion:01960000-0000-7000-8000-000000000201", // deid-ignore
        study_ref: STUDY_REF,
        scope_ref: `study_site:${SITE_101_UUID}`,
        scope_kind: "study_site",
        study_site_ref: `study_site:${SITE_101_UUID}`,
        enrollment_ref: null,
        subject_code: null,
        kind: "Frozen",
        milestone: "InterimCut",
        certificate: {
          certificate_id: "dblcert-cadence101-interim-001",
          study_ref: STUDY_REF,
          study_code: "CADENCE-101",
          lock_ref: "assertion:01960000-0000-7000-8000-000000000201", // deid-ignore
          milestone: "InterimCut",
          attestation_ref: "attestation:01960000-0000-7000-8000-000000000099", // deid-ignore
          signed_by: "dm.alice",
          issued_at: seededAt,
          key_id: "cadence-kernel-ecdsa-p256-v1",
          algorithm: "ECDSA-P256-SHA256",
          payload_sha256: "8f434346".repeat(8),
          fingerprint_sha256: "e3b0c442".repeat(8),
          signature_base64: globalThis.btoa(
            "demo-ecdsa-p256-cadence101-interim-001"
          ),
          revoked: false,
          revoked_at: null,
          revoked_by: null,
          tenant_code: "demo",
        },
        attestation_ref: "attestation:01960000-0000-7000-8000-000000000099", // deid-ignore
        attestation_meaning: "Approved",
        locked_at: seededAt,
        locked_by: "dm.alice",
        reason_for_change: "Interim analysis cut on SITE-01",
        released: false,
        release_ref: null,
        released_at: null,
        released_by: null,
        release_reason: null,
        masked: false,
        mask: null,
      },
      {
        ref: "assertion:01960000-0000-7000-8000-000000000202", // deid-ignore
        study_ref: STUDY_REF,
        scope_ref: `enrollment:${ENROLLMENT_1001_UUID}`,
        scope_kind: "enrollment",
        study_site_ref: `study_site:${SITE_101_UUID}`,
        enrollment_ref: `enrollment:${ENROLLMENT_1001_UUID}`,
        subject_code: "SUBJ-1001",
        kind: "Frozen",
        milestone: "InterimCut",
        certificate: null,
        attestation_ref: "attestation:01960000-0000-7000-8000-000000000098", // deid-ignore
        attestation_meaning: "Approved",
        locked_at: seededAt,
        locked_by: "dm.alice",
        reason_for_change: "Participant intake freeze",
        released: false,
        release_ref: null,
        released_at: null,
        released_by: null,
        release_reason: null,
        masked: false,
        mask: null,
      },
    ];

    state.entitlements = {
      tenant_ref: `tenant:${DEMO_TENANT_UUID}`,
      tenant_id: DEMO_TENANT_UUID,
      subscription_ref: `subscription:${DEMO_SUBSCRIPTION_UUID}`,
      tier: "Complete",
      status: "Active",
      started_at: demoNowIso(),
      trial_ends_at: null,
      is_read_only: false,
      product_families: [...findCommercialTier("Complete").families],
      baseline_capabilities: [
        "audit_trail",
        "electronic_signatures",
        "authorization",
        "record_export",
      ],
      environment_notice: PRE_RELEASE_ENVIRONMENT_NOTICE,
    };
  }

  function getLockReadiness(
    studyRef,
    rawScopeRef,
    rawMilestone,
    pagination = {}
  ) {
    const milestone =
      rawMilestone === "FinalDatabaseLock" ? "FinalDatabaseLock" : "InterimCut";
    const study = ctx.getStudyByRefOrCode(studyRef);
    const cleanStudyRef = String(study?.ref || studyRef || STUDY_REF).split(
      "@"
    )[0];
    const cleanScopeRef = String(rawScopeRef || cleanStudyRef).split("@")[0];
    const [scopeKind = "study", scopeUuid = ""] = cleanScopeRef.split(":");

    const matchesScope = (item) => {
      if (scopeKind === "study") return true;
      if (scopeKind === "study_site") {
        return String(item.study_site_id || "") === scopeUuid;
      }
      if (scopeKind === "enrollment") {
        return String(item.enrollment_id || "") === scopeUuid;
      }
      if (scopeKind === "collection_instance") {
        return String(item.form_id || "") === scopeUuid;
      }
      if (scopeKind === "observation") {
        return String(item.observation_id || "") === scopeUuid;
      }
      return true;
    };

    const blockers = [];
    let openQueryCount = 0;
    let missingRequiredItemCount = 0;
    let unverifiedValueCount = 0;
    let unreviewedValueCount = 0;
    let unsignedFormCount = 0;
    let screeningEnrollmentCount = 0;

    if (
      milestone === "FinalDatabaseLock" &&
      (scopeKind === "study" ||
        scopeKind === "study_site" ||
        scopeKind === "enrollment")
    ) {
      for (const subj of state.subjects.values()) {
        const subjSiteUuid =
          subj.study_site_id ||
          (subj.site_id ? resolveSiteUuid(subj.site_id) : "");
        if (scopeKind === "study_site" && String(subjSiteUuid) !== scopeUuid) {
          continue;
        }
        const subjEnrollmentUuid = subjectEnrollmentUuid(subj);
        if (
          scopeKind === "enrollment" &&
          String(subj.enrollment_id || "") !== scopeUuid &&
          String(subjEnrollmentUuid || "") !== scopeUuid &&
          String(subj.id || "") !== scopeUuid
        ) {
          continue;
        }
        const statusNorm = String(subj.status || "").toLowerCase();
        if (statusNorm === "screening") {
          screeningEnrollmentCount += 1;
          const enrollRef = subj.enrollment_id
            ? `enrollment:${subj.enrollment_id}`
            : subjectEnrollmentRef(subj);
          blockers.push({
            kind: "ScreeningEnrollment",
            owner: "Site Coordinator",
            target_ref: enrollRef,
            target_kind: "enrollment",
            subject_code: subj.subject_id || null,
            collection_spec_id: null,
            collection_title: null,
            item_id: null,
            item_label: subj.subject_id || enrollRef,
            query_ref: null,
            query_text: null,
            answered: false,
            signature_superseded: false,
            detail: `${subj.subject_id || enrollRef} requires enrollment or screen-failure disposition`,
            next_action: `Site Coordinator: complete enrollment or screen-failure disposition for ${subj.subject_id || enrollRef} before Final Database Lock.`,
            next_capability: "enrollment.transition",
            masked: false,
            mask: null,
          });
        }
      }
    }

    for (const q of state.queries.values()) {
      const status = String(q.status || "").toLowerCase();
      if (status === "closed" || status === "cancelled") continue;
      if (!matchesScope(q)) continue;
      openQueryCount += 1;
      const answered = status === "answered";
      const owner = answered ? "Monitor / Data Management" : "Site Coordinator";
      const targetRef = q.observation_id
        ? `observation:${q.observation_id}`
        : `collection_instance:${q.form_id}`;
      const nextAction = answered
        ? `${owner}: review answered query on ${targetRef} (${q.subject_code || "participant"}) and close or reopen before locking.`
        : `${owner}: answer and close open query on ${targetRef} (${q.subject_code || "participant"}: "${q.text}") before locking.`;
      blockers.push({
        kind: "OpenQuery",
        owner,
        target_ref: targetRef,
        target_kind: q.observation_id ? "observation" : "collection_instance",
        form_ref: q.form_id ? `collection_instance:${q.form_id}` : null,
        enrollment_ref: q.enrollment_id
          ? `enrollment:${q.enrollment_id}`
          : null,
        site_code: q.site_code || null,
        subject_code: q.subject_code || null,
        collection_spec_id: q.collection_spec_id || null,
        collection_title:
          resolveCollectionTitle(q.collection_spec_id) ||
          q.collection_spec_id ||
          null,
        item_id: q.item_id || null,
        item_label: q.item_id || null,
        query_ref: `assertion:${q.query_id}`,
        query_text: q.text || null,
        answered,
        next_action: nextAction,
        next_capability: answered ? "query.close" : "query.answer",
        masked: false,
        mask: null,
      });
    }

    if (scopeKind !== "observation") {
      for (const f of state.forms.values()) {
        if (!matchesScope(f)) continue;
        const subj = resolveEnrollmentByIdOrCode(
          state.subjects,
          f.enrollment_id
        );
        const missingIds = Array.isArray(f.missing_required)
          ? f.missing_required
          : [];
        for (const missingId of missingIds) {
          missingRequiredItemCount += 1;
          const targetRef = `collection_instance:${f.form_id}`;
          const itemObj = (f.items || []).find(
            (it) => it.item_id === missingId
          );
          const label = itemObj?.concept || missingId;
          blockers.push({
            kind: "MissingRequiredItem",
            owner: "Site Coordinator",
            target_ref: targetRef,
            target_kind: "collection_instance",
            form_ref: targetRef,
            enrollment_ref: f.enrollment_id
              ? `enrollment:${f.enrollment_id}`
              : null,
            site_code: subj?.site_id || null,
            subject_code: subj?.subject_id || null,
            collection_spec_id: f.collection_spec_id || null,
            collection_title:
              f.collection_title ||
              resolveCollectionTitle(f.collection_spec_id) ||
              null,
            item_id: missingId,
            item_label: label,
            query_ref: null,
            query_text: null,
            answered: false,
            next_action: `Site Coordinator: record required item '${label}' on ${targetRef} (${subj?.subject_id || "participant"}) before locking.`,
            next_capability: "observation.record",
            masked: false,
            mask: null,
          });
        }
      }
    }

    const checkedObservationRefs = new Set();
    const allFormObservationRefs = new Set();
    let hasMedicalReviewItemsInScope = false;
    for (const f of state.forms.values()) {
      for (const it of f.items || []) {
        if (it?.observation_id) {
          allFormObservationRefs.add(`observation:${it.observation_id}`);
        }
      }
    }
    for (const f of state.forms.values()) {
      if (scopeKind !== "observation" && !matchesScope(f)) continue;
      const subj = resolveEnrollmentByIdOrCode(state.subjects, f.enrollment_id);
      const formRef = `collection_instance:${f.form_id}`;
      const enrollmentRef = f.enrollment_id
        ? `enrollment:${f.enrollment_id}`
        : null;
      const collectionTitle =
        f.collection_title ||
        resolveCollectionTitle(f.collection_spec_id) ||
        null;
      const formAssertions = Array.isArray(f.assertions) ? f.assertions : [];
      const activeFormVerified = formAssertions.some(
        (a) =>
          !a.retracted_at &&
          String(a.kind).toLowerCase() === "verified" &&
          !String(a.target || "").startsWith("observation:")
      );
      const itemsList = Array.isArray(f.items) ? f.items : [];
      let recordedItemCount = 0;

      for (const it of itemsList) {
        if (
          !it.observation_id ||
          it.value === null ||
          it.value === undefined ||
          isNotAskedObservationValue(it.value)
        ) {
          continue;
        }
        if (
          scopeKind === "observation" &&
          String(it.observation_id) !== scopeUuid
        ) {
          continue;
        }
        recordedItemCount += 1;
        const obsRef = `observation:${it.observation_id}`;
        checkedObservationRefs.add(obsRef);

        const obs = state.observations.get(obsRef);
        const obsAssertions = Array.isArray(obs?.assertions)
          ? obs.assertions
          : [];
        const currentRevision = Number(it.revision ?? obs?.version ?? 1);
        const itemLabel = it.concept || it.item_id || obsRef;
        const sdvRequired =
          it.sdv_required !== false && obs?.sdv_required !== false;
        const medReviewRequired = Boolean(
          it.medical_review_required || obs?.medical_review_required
        );
        if (medReviewRequired) {
          hasMedicalReviewItemsInScope = true;
        }

        const isObsVerified =
          activeFormVerified ||
          obsAssertions.some(
            (a) =>
              !a.retracted_at &&
              String(a.kind).toLowerCase() === "verified" &&
              (a.revision === undefined ||
                Number(a.revision) === currentRevision)
          ) ||
          formAssertions.some(
            (a) =>
              !a.retracted_at &&
              String(a.kind).toLowerCase() === "verified" &&
              a.target === obsRef &&
              (a.revision === undefined ||
                Number(a.revision) === currentRevision)
          );

        if (sdvRequired && !isObsVerified) {
          unverifiedValueCount += 1;
          blockers.push({
            kind: "UnverifiedValue",
            owner: "Monitor / Data Management",
            target_ref: obsRef,
            target_kind: "observation",
            form_ref: formRef,
            enrollment_ref: enrollmentRef,
            site_code: subj?.site_id || null,
            subject_code: subj?.subject_id || null,
            collection_spec_id: f.collection_spec_id || null,
            collection_title: collectionTitle,
            item_id: it.item_id || null,
            item_label: itemLabel,
            query_ref: null,
            query_text: null,
            answered: false,
            current_revision: currentRevision,
            detail: `Revision ${currentRevision} awaiting source verification`,
            next_action: `Monitor / Data Management: verify revision ${currentRevision} of '${itemLabel}' (${obsRef}) against source records.`,
            next_capability: "observation.verify",
            masked: false,
            mask: null,
          });
        }
        const isObsReviewed =
          obsAssertions.some(
            (a) =>
              !a.retracted_at &&
              String(a.kind).toLowerCase() === "reviewed" &&
              (a.revision === undefined ||
                Number(a.revision) === currentRevision)
          ) ||
          formAssertions.some(
            (a) =>
              !a.retracted_at &&
              String(a.kind).toLowerCase() === "reviewed" &&
              a.target === obsRef &&
              (a.revision === undefined ||
                Number(a.revision) === currentRevision)
          );

        if (
          !isObsReviewed &&
          (medReviewRequired || milestone === "FinalDatabaseLock")
        ) {
          unreviewedValueCount += 1;
          blockers.push({
            kind: "UnreviewedValue",
            owner: medReviewRequired ? "Medical Monitor" : "Trial Data Manager",
            target_ref: obsRef,
            target_kind: "observation",
            form_ref: formRef,
            enrollment_ref: enrollmentRef,
            site_code: subj?.site_id || null,
            subject_code: subj?.subject_id || null,
            collection_spec_id: f.collection_spec_id || null,
            collection_title: collectionTitle,
            item_id: it.item_id || null,
            item_label: itemLabel,
            query_ref: null,
            query_text: null,
            answered: false,
            signature_superseded: false,
            current_revision: currentRevision,
            detail: medReviewRequired
              ? `Revision ${currentRevision} awaiting medical review`
              : `Revision ${currentRevision} awaiting source data review`,
            next_action: medReviewRequired
              ? `Medical Monitor: review revision ${currentRevision} of '${itemLabel}' (${obsRef}) for clinical causality and protocol compliance.`
              : `Trial Data Manager: record source data review on revision ${currentRevision} of '${itemLabel}' (${obsRef}).`,
            next_capability: "observation.review",
            masked: false,
            mask: null,
          });
        }
      }

      if (scopeKind !== "observation" && recordedItemCount > 0) {
        const sigs = Array.isArray(f.signatures) ? f.signatures : [];
        const signed =
          sigs.length > 0 &&
          sigs.some((s) => !s.superseded && s.content_hash === f.content_hash);
        if (!signed) {
          unsignedFormCount += 1;
          const titleLabel = collectionTitle || f.collection_spec_id || formRef;
          const signatureSuperseded = sigs.length > 0;
          blockers.push({
            kind: "UnsignedForm",
            owner: "Principal Investigator",
            target_ref: formRef,
            target_kind: "collection_instance",
            form_ref: formRef,
            enrollment_ref: enrollmentRef,
            site_code: subj?.site_id || null,
            subject_code: subj?.subject_id || null,
            collection_spec_id: f.collection_spec_id || null,
            collection_title: collectionTitle,
            item_id: null,
            item_label: titleLabel,
            query_ref: null,
            query_text: null,
            answered: false,
            signature_superseded: signatureSuperseded,
            next_action: `Principal Investigator: sign form '${titleLabel}' (${formRef}) at its current content revision.`,
            next_capability: "collection.sign",
            masked: false,
            mask: null,
          });
        }
      }
    }

    if (scopeKind !== "collection_instance") {
      const standaloneEntries =
        scopeKind === "observation"
          ? (() => {
              const singleObsRef = `observation:${scopeUuid}`;
              return !checkedObservationRefs.has(singleObsRef) &&
                !allFormObservationRefs.has(singleObsRef) &&
                state.observations.has(singleObsRef)
                ? [[singleObsRef, state.observations.get(singleObsRef)]]
                : [];
            })()
          : [...state.observations.entries()].filter(
              ([obsRef]) =>
                !checkedObservationRefs.has(obsRef) &&
                !allFormObservationRefs.has(obsRef)
            );

      for (const [singleObsRef, obs] of standaloneEntries) {
        if (
          !obs ||
          obs.value === null ||
          obs.value === undefined ||
          isNotAskedObservationValue(obs.value)
        ) {
          continue;
        }
        const cleanObsEnrollmentRef = obs?.enrollment_ref
          ? String(obs.enrollment_ref).split("@")[0]
          : null;
        const obsEnrollmentUuid = String(cleanObsEnrollmentRef || "").replace(
          /^enrollment:/,
          ""
        );
        const subj = obsEnrollmentUuid
          ? resolveEnrollmentByIdOrCode(state.subjects, obsEnrollmentUuid)
          : null;
        if (
          scopeKind === "enrollment" &&
          obsEnrollmentUuid !== scopeUuid &&
          (!subj ||
            (subjectEnrollmentUuid(subj) !== scopeUuid &&
              String(subj.id || "") !== scopeUuid))
        ) {
          continue;
        }
        const subjSiteUuid =
          subj?.study_site_id ||
          (subj?.site_id ? resolveSiteUuid(subj.site_id) : "");
        if (scopeKind === "study_site" && String(subjSiteUuid) !== scopeUuid) {
          continue;
        }
        if (
          scopeKind === "study" &&
          obs?.study_ref &&
          String(obs.study_ref).split("@")[0] !== cleanStudyRef
        ) {
          continue;
        }

        const obsAssertions = Array.isArray(obs?.assertions)
          ? obs.assertions
          : [];
        const currentRevision = Number(
          obs?.revisions?.[obs.revisions.length - 1]?.number ??
            obs?.version ??
            1
        );
        const itemLabel = obs?.concept || singleObsRef;
        const medReviewRequired = Boolean(obs?.medical_review_required);
        if (medReviewRequired) {
          hasMedicalReviewItemsInScope = true;
        }
        if (obs?.sdv_required !== false) {
          const isObsVerified = obsAssertions.some(
            (a) =>
              !a.retracted_at &&
              String(a.kind).toLowerCase() === "verified" &&
              (a.revision === undefined ||
                Number(a.revision) === currentRevision)
          );
          if (!isObsVerified) {
            unverifiedValueCount += 1;
            blockers.push({
              kind: "UnverifiedValue",
              owner: "Monitor / Data Management",
              target_ref: singleObsRef,
              target_kind: "observation",
              form_ref: null,
              enrollment_ref: cleanObsEnrollmentRef,
              site_code: subj?.site_id || null,
              subject_code: subj?.subject_id || null,
              collection_spec_id: null,
              collection_title: null,
              item_id: null,
              item_label: itemLabel,
              query_ref: null,
              query_text: null,
              answered: false,
              current_revision: currentRevision,
              detail: `Revision ${currentRevision} awaiting source verification`,
              next_action: `Monitor / Data Management: verify revision ${currentRevision} of '${itemLabel}' (${singleObsRef}) against source records.`,
              next_capability: "observation.verify",
              masked: false,
              mask: null,
            });
          }
        }
        const isObsReviewed = obsAssertions.some(
          (a) =>
            !a.retracted_at &&
            String(a.kind).toLowerCase() === "reviewed" &&
            (a.revision === undefined || Number(a.revision) === currentRevision)
        );
        if (
          !isObsReviewed &&
          (medReviewRequired || milestone === "FinalDatabaseLock")
        ) {
          unreviewedValueCount += 1;
          blockers.push({
            kind: "UnreviewedValue",
            owner: medReviewRequired ? "Medical Monitor" : "Trial Data Manager",
            target_ref: singleObsRef,
            target_kind: "observation",
            form_ref: null,
            enrollment_ref: cleanObsEnrollmentRef,
            site_code: subj?.site_id || null,
            subject_code: subj?.subject_id || null,
            collection_spec_id: null,
            collection_title: null,
            item_id: null,
            item_label: itemLabel,
            query_ref: null,
            query_text: null,
            answered: false,
            signature_superseded: false,
            current_revision: currentRevision,
            detail: medReviewRequired
              ? `Revision ${currentRevision} awaiting medical review`
              : `Revision ${currentRevision} awaiting source data review`,
            next_action: medReviewRequired
              ? `Medical Monitor: review revision ${currentRevision} of '${itemLabel}' (${singleObsRef}) for clinical causality and protocol compliance.`
              : `Trial Data Manager: record source data review on revision ${currentRevision} of '${itemLabel}' (${singleObsRef}).`,
            next_capability: "observation.review",
            masked: false,
            mask: null,
          });
        }
      }
    }

    const totalBlockers = blockers.length;
    const readyForLock = totalBlockers === 0;
    const hasOffset = pagination?.offset !== undefined;
    const hasLimit = pagination?.limit !== undefined;
    const safeOffset = hasOffset
      ? Math.max(0, Math.trunc(Number(pagination.offset) || 0))
      : 0;
    const pagedBlockers = hasLimit
      ? blockers.slice(
          safeOffset,
          safeOffset + Math.max(0, Math.trunc(Number(pagination.limit) || 0))
        )
      : hasOffset
        ? blockers.slice(safeOffset)
        : blockers;
    const claim = readyForLock
      ? `Scope ${cleanScopeRef} satisfies all lock readiness gates and is ready for Locked.`
      : `Scope ${cleanScopeRef} cannot be committed as Locked because ${openQueryCount} open ${openQueryCount === 1 ? "query" : "queries"}, ${missingRequiredItemCount} missing required ${missingRequiredItemCount === 1 ? "item" : "items"}, ${unverifiedValueCount} unverified ${unverifiedValueCount === 1 ? "value" : "values"}, ${unreviewedValueCount} unreviewed ${unreviewedValueCount === 1 ? "value" : "values"}, and ${unsignedFormCount} unsigned ${unsignedFormCount === 1 ? "form" : "forms"} remain unresolved (Frozen remains available).`;

    return {
      study_ref: cleanStudyRef,
      study_code: study?.code || "DEMO-01",
      scope_ref: cleanScopeRef,
      scope_kind: scopeKind,
      milestone,
      ready_for_lock: readyForLock,
      can_freeze: true,
      open_query_count: openQueryCount,
      missing_required_item_count: missingRequiredItemCount,
      unverified_value_count: unverifiedValueCount,
      unreviewed_value_count: unreviewedValueCount,
      unsigned_form_count: unsignedFormCount,
      unopened_visit_count: 0,
      screening_enrollment_count: screeningEnrollmentCount,
      pending_scheduled_visit_count: 0,
      open_error_finding_count: 0,
      blocker_count: totalBlockers,
      blockers: pagedBlockers,
      explanation: {
        subject: cleanScopeRef,
        claim,
        producer: "kernel/locks/readiness",
        steps: blockers.map((b) => ({
          claim: b.next_action,
          evidence: [b.query_ref, b.target_ref].filter(Boolean),
        })),
        conditions: [
          {
            code: "lock.queries_closed",
            description: "Zero open queries remain in target scope.",
            met: openQueryCount === 0,
            evidence: blockers
              .filter((b) => b.kind === "OpenQuery" && b.target_ref)
              .map((b) => b.target_ref),
          },
          {
            code: "lock.required_items_complete",
            description:
              "All required collection items are recorded in target scope.",
            met: missingRequiredItemCount === 0,
            evidence: blockers
              .filter((b) => b.kind === "MissingRequiredItem" && b.target_ref)
              .map((b) => b.target_ref),
          },
          {
            code: "lock.observations_verified",
            description:
              "All recorded observation revisions in target scope are source-verified.",
            met: unverifiedValueCount === 0,
            evidence: blockers
              .filter((b) => b.kind === "UnverifiedValue" && b.target_ref)
              .map((b) => b.target_ref),
          },
          ...(milestone !== "FinalDatabaseLock" &&
          (hasMedicalReviewItemsInScope || unreviewedValueCount > 0)
            ? [
                {
                  code: "lock.observations_reviewed",
                  description:
                    "All medical-review-required observation revisions in target scope are medically reviewed.",
                  met: unreviewedValueCount === 0,
                  evidence: blockers
                    .filter((b) => b.kind === "UnreviewedValue" && b.target_ref)
                    .map((b) => b.target_ref),
                },
              ]
            : []),
          {
            code: "lock.forms_signed",
            description:
              "All populated forms in target scope carry a current investigator signature.",
            met: unsignedFormCount === 0,
            evidence: blockers
              .filter((b) => b.kind === "UnsignedForm" && b.target_ref)
              .map((b) => b.target_ref),
          },
          ...(milestone === "FinalDatabaseLock"
            ? [
                {
                  code: "lock.screening_enrollments_resolved",
                  description:
                    "All enrollments in target scope have resolved screening disposition.",
                  met: screeningEnrollmentCount === 0,
                  evidence: blockers
                    .filter(
                      (b) => b.kind === "ScreeningEnrollment" && b.target_ref
                    )
                    .map((b) => b.target_ref),
                },
                {
                  code: "lock.observations_reviewed",
                  description:
                    "All recorded observation revisions in target scope are source-reviewed.",
                  met: unreviewedValueCount === 0,
                  evidence: blockers
                    .filter((b) => b.kind === "UnreviewedValue" && b.target_ref)
                    .map((b) => b.target_ref),
                },
              ]
            : []),
        ],
        next_actions: blockers.map((b) => ({
          description: b.next_action,
          capability: b.next_capability,
          target: b.target_ref,
        })),
      },
    };
  }

  const methods = {
    getEntitlements() {
      return cloneJson(state.entitlements);
    },

    getLockReadiness,

    listKernelLocks(activeOnly = false) {
      return activeOnly
        ? state.demoLocks.filter((item) => !item.released)
        : state.demoLocks;
    },

    commitKernelLock(body = {}, reasonHeader = "") {
      const now = demoNowIso();
      const studyRef = body?.study_ref || STUDY_REF;
      const scopeRef = body?.scope_ref || studyRef;
      const kind = body?.kind || "Frozen";
      const milestone =
        body?.milestone === "FinalDatabaseLock"
          ? "FinalDatabaseLock"
          : "InterimCut";
      if (String(kind).toLowerCase() === "locked") {
        const readiness = getLockReadiness(studyRef, scopeRef, milestone);
        if (!readiness.ready_for_lock) {
          return {
            conflict: true,
            problem: {
              title: "K.Assertion.ScopeNotReady",
              status: 409,
              code: "K.Assertion.ScopeNotReady",
              detail: readiness.explanation.claim,
              explanation: readiness.explanation,
            },
          };
        }
      }
      const scopeKind =
        body?.scope_kind || String(scopeRef).split(":")[0] || "study";
      const suffix = String(demoNowMs()).slice(-12).padStart(12, "0");
      const lockRef = body?.lock_id
        ? `assertion:${body.lock_id}`
        : `assertion:01960000-0000-7000-8000-${suffix}`; // deid-ignore
      const attestationRef = body?.attestation_id
        ? `attestation:${body.attestation_id}`
        : "attestation:01960000-0000-7000-8000-000000000099"; // deid-ignore
      const study = ctx.getStudyByRefOrCode(studyRef);
      const studyCode = study?.code || "DEMO-01";
      const certificate =
        scopeKind === "study" && String(kind).toLowerCase() === "locked"
          ? {
              certificate_id: `cert-${suffix}`,
              study_ref: String(studyRef).split("@")[0],
              study_code: studyCode,
              lock_ref: lockRef,
              milestone,
              attestation_ref: attestationRef,
              signed_by: "dm.alice",
              issued_at: now,
              key_id: "cadence-kernel-ecdsa-p256-v1",
              algorithm: "ECDSA-P256-SHA256",
              payload_sha256: "8f434346".repeat(8),
              fingerprint_sha256: "e3b0c442".repeat(8),
              signature_base64: globalThis.btoa(
                `demo-ecdsa-p256-cert-${suffix}`
              ),
              revoked: false,
              revoked_at: null,
              revoked_by: null,
              tenant_code: "demo",
            }
          : null;
      const record = {
        ref: lockRef,
        study_ref: body?.study_ref || STUDY_REF,
        scope_ref: scopeRef,
        scope_kind: scopeKind,
        study_site_ref: body?.study_site_ref || null,
        enrollment_ref: body?.enrollment_ref || null,
        subject_code: null,
        kind: body?.kind || "Frozen",
        milestone,
        certificate,
        attestation_ref: attestationRef,
        attestation_meaning: body?.meaning || "Approved",
        locked_at: now,
        locked_by: "dm.alice",
        reason_for_change:
          reasonHeader || body?.reason_for_change || "Demo lock",
        released: false,
        release_ref: null,
        released_at: null,
        released_by: null,
        release_reason: null,
        masked: false,
        mask: null,
      };
      state.demoLocks = [...state.demoLocks, record];
      return { conflict: false, data: record };
    },

    releaseKernelLock(lockRef, body = {}, reason = "Released in demo") {
      const now = demoNowIso();
      const suffix = String(demoNowMs()).slice(-12).padStart(12, "0");
      state.demoLocks = state.demoLocks.map((item) =>
        item.ref === lockRef
          ? {
              ...item,
              released: true,
              release_ref: body?.assertion_id
                ? `assertion:${body.assertion_id}`
                : `assertion:01960000-0000-7000-8001-${suffix}`, // deid-ignore
              released_at: now,
              released_by: "sponsor.admin",
              release_reason: reason,
              certificate: item.certificate
                ? {
                    ...item.certificate,
                    revoked: true,
                    revoked_at: now,
                    revoked_by: "sponsor.admin",
                  }
                : null,
            }
          : item
      );
      return (
        state.demoLocks.find((item) => item.ref === lockRef) || {
          ref: lockRef,
          study_ref: body?.study_ref || STUDY_REF,
          scope_ref: body?.study_ref || STUDY_REF,
          scope_kind: "study",
          subject_code: null,
          kind: "Frozen",
          attestation_ref: "attestation:01960000-0000-7000-8000-000000000099", // deid-ignore
          attestation_meaning: body?.meaning || "Responsibility",
          locked_at: now,
          locked_by: "usr-demo-operator",
          reason_for_change: "Demo lock",
          released: true,
          release_ref: `assertion:01960000-0000-7000-8001-${suffix}`, // deid-ignore
          released_at: now,
          released_by: "usr-demo-operator",
          release_reason: reason,
          masked: false,
          mask: null,
        }
      );
    },

    upgradeSubscriptionTier(rawTier) {
      const normalized = ["Individual", "Select", "Complete"].find(
        (candidate) =>
          candidate.toLowerCase() ===
          String(rawTier || "")
            .trim()
            .toLowerCase()
      );
      if (!normalized) {
        return { error: "invalid_tier" };
      }
      if (
        state.entitlements?.is_read_only ||
        state.entitlements?.status === "Expired"
      ) {
        return { error: "expired" };
      }
      const preserveTrial = state.entitlements?.status === "Trialing";
      state.entitlements = {
        ...state.entitlements,
        tier: normalized,
        status: preserveTrial ? "Trialing" : "Active",
        is_read_only: false,
        product_families: [...findCommercialTier(normalized).families],
      };
      ctx.recordActivity(
        preserveTrial
          ? "subscription.trial_tier_switched"
          : "subscription.tier_upgraded",
        "Execution",
        "subscription",
        state.entitlements.subscription_ref,
        getDemoPersonaForWorkspace("super_admin")?.username || "designer.lead"
      );
      return { data: cloneJson(state.entitlements) };
    },

    activateSubscription(payload = {}) {
      const normalizedTier = ["Individual", "Select", "Complete"].find(
        (candidate) =>
          candidate.toLowerCase() ===
          String(payload?.tier || "")
            .trim()
            .toLowerCase()
      );
      if (!normalizedTier) {
        return { error: "invalid_tier" };
      }
      const errors = {};
      const validPhases = new Set([
        "Phase I",
        "Phase I/II",
        "Phase II",
        "Phase II/III",
        "Phase III",
        "Phase IV",
        "Observational",
      ]);
      const studyPhase = String(payload?.study_phase || "").trim();
      if (!studyPhase) {
        errors.study_phase = ["Study phase is required."];
      } else if (!validPhases.has(studyPhase)) {
        errors.study_phase = [
          "Study phase must be one of: Phase I, Phase I/II, Phase II, Phase II/III, Phase III, Phase IV, Observational.",
        ];
      }
      const duration = Number(payload?.study_duration_months);
      if (!Number.isInteger(duration) || duration < 1 || duration > 240) {
        errors.study_duration_months = [
          "Study duration in months is required and must be between 1 and 240.",
        ];
      }
      const countries = Array.isArray(payload?.countries)
        ? payload.countries.map((c) => String(c || "").trim()).filter(Boolean)
        : [];
      if (countries.length === 0) {
        errors.countries = ["At least one participating country is required."];
      }
      const siteCount = Number(payload?.site_count);
      if (!Number.isInteger(siteCount) || siteCount < 1 || siteCount > 10000) {
        errors.site_count = [
          "Planned site count is required and must be between 1 and 10,000.",
        ];
      }
      const participantCount = Number(payload?.participant_count);
      if (
        !Number.isInteger(participantCount) ||
        participantCount < 1 ||
        participantCount > 1e6
      ) {
        errors.participant_count = [
          "Planned participant count is required and must be between 1 and 1,000,000.",
        ];
      }
      const activeStudyCount = Number(payload?.active_study_count);
      if (
        !Number.isInteger(activeStudyCount) ||
        activeStudyCount < 1 ||
        activeStudyCount > 1000
      ) {
        errors.active_study_count = [
          "Active study count is required and must be between 1 and 1,000.",
        ];
      }
      const billingConfirmation = String(
        payload?.billing_confirmation || ""
      ).trim();
      if (billingConfirmation.length < 3 || billingConfirmation.length > 512) {
        errors.billing_confirmation = [
          "A signed commercial quote token is required to confirm subscription activation.",
        ];
      }
      if (Object.keys(errors).length > 0) {
        return { error: "scoping_invalid", errors };
      }
      if (!billingConfirmation.startsWith("qtk1.")) {
        return { error: "quote_invalid" };
      }

      state.entitlements = {
        ...state.entitlements,
        tier: normalizedTier,
        status: "Active",
        is_read_only: false,
        product_families: [...findCommercialTier(normalizedTier).families],
        scoping: {
          study_phase: studyPhase,
          study_duration_months: duration,
          countries,
          site_count: siteCount,
          participant_count: participantCount,
          active_study_count: activeStudyCount,
          billing_confirmation: billingConfirmation,
        },
      };
      ctx.recordActivity(
        "subscription.activated",
        "Execution",
        "subscription",
        state.entitlements.subscription_ref,
        getDemoPersonaForWorkspace("super_admin")?.username || "designer.lead"
      );
      return { data: cloneJson(state.entitlements) };
    },

    bootstrapTrial(payload = {}) {
      const requestedTier =
        ["Individual", "Select", "Complete"].find(
          (candidate) =>
            candidate.toLowerCase() ===
            String(payload?.tier || "Individual")
              .trim()
              .toLowerCase()
        ) || "Individual";
      const now = new Date(demoNowMs());
      const trialEnd = new Date(now.getTime() + 30 * 24 * 60 * 60 * 1000);
      state.entitlements = {
        ...state.entitlements,
        tier: requestedTier,
        status: "Trialing",
        is_read_only: false,
        product_families: [...findCommercialTier(requestedTier).families],
        started_at: now.toISOString(),
        trial_ends_at: trialEnd.toISOString(),
        scoping: null,
      };
      const defaultSite = DEMO_SITES[0];
      return {
        newly_provisioned: true,
        tenant_code: "demo-trial",
        tenant_ref: state.entitlements.tenant_ref,
        organization_ref: `organization:${DEMO_TENANT_UUID}`,
        sandbox_institution_ref: defaultSite
          ? `organization:${defaultSite.institutionUuid}`
          : `organization:${DEMO_TENANT_UUID}`,
        sandbox_institution_code:
          defaultSite?.institutionCode || "INST-SANDBOX-01",
        sandbox_site_ref: defaultSite
          ? `site:${defaultSite.siteUuid}`
          : `site:${DEMO_TENANT_UUID}`,
        sandbox_site_code: defaultSite?.code || "SITE-101",
        sandbox_site_name: defaultSite?.name || "Sandbox Clinical Site",
        sandbox_site_country: defaultSite?.country || "US",
        person_ref: `person:${DEMO_TENANT_UUID}`,
        membership_ref: `tenant_membership:${DEMO_TENANT_UUID}`,
        admin_role_ref: `role:${DEMO_TENANT_UUID}`,
        admin_grant_ref: `grant:${DEMO_TENANT_UUID}`,
        site_investigator_role_ref: `role:${DEMO_TENANT_UUID}`,
        site_investigator_grant_ref: `grant:${DEMO_TENANT_UUID}`,
        assigned_roles: [
          "Sponsor Admin",
          "Sponsor Designer",
          "Site Investigator",
        ],
        assigned_site_ids: [defaultSite?.code || "SITE-101"],
        token_refresh_required: false,
        entitlements: cloneJson(state.entitlements),
      };
    },
  };

  return { seed, methods };
}
