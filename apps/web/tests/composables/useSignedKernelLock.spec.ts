import { effectScope, nextTick, ref } from "vue";
import { flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "../../src/api/client";
import {
  ASSERTION_ALREADY_LOCKED,
  kernelApi,
  LOCK_APPLY_ACTION,
  LOCK_APPLY_SEMANTIC_ACTION,
  LOCK_RELEASE_SEMANTIC_ACTION,
  type KernelDecision,
  type KernelLock,
  type KernelLockReadiness,
} from "../../src/api/kernelApi";
import {
  buildLockReadinessGates,
  formatLockBlockerDetail,
  formatLockBlockerKindLabel,
  normalizeLockBlockerKind,
  useSignedKernelLock,
} from "../../src/composables/useSignedKernelLock";
import { useAuthStore } from "../../src/stores/auth.js";

const mockCanI = vi.fn();
const mockGetStudyLockReadiness = vi.fn();
const mockApplyLock = vi.fn();
const mockReleaseLock = vi.fn();

vi.mock("../../src/api/kernelApi", async () => {
  const actual = await vi.importActual<
    typeof import("../../src/api/kernelApi")
  >("../../src/api/kernelApi");
  return {
    ...actual,
    kernelApi: {
      ...actual.kernelApi,
      canI: (...args: unknown[]) => mockCanI(...args),
      getStudyLockReadiness: (...args: unknown[]) =>
        mockGetStudyLockReadiness(...args),
      applyLock: (...args: unknown[]) => mockApplyLock(...args),
      releaseLock: (...args: unknown[]) => mockReleaseLock(...args),
    },
  };
});

const STUDY_A = "study:01960000-0000-7000-8000-000000000001";
const STUDY_B = "study:01960000-0000-7000-8000-000000000002";
const SCOPE_REF = "enrollment:01960000-0000-7000-8000-000000000010";
const LOCK_REF = "assertion:01960000-0000-7000-8000-000000000020@1";

function decision(permitted: boolean): KernelDecision {
  return {
    capability: "lock.apply",
    verb_class: "Kernel",
    resource: STUDY_A,
    permitted,
    reason: null,
    explanation: {
      subject: STUDY_A,
      claim: permitted ? "Permitted" : "Denied",
      producer: "test",
      steps: [],
      conditions: [],
      next_actions: [],
    },
  };
}

describe("useSignedKernelLock", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.clearAllMocks();
    mockCanI.mockResolvedValue(decision(true));
  });

  it("probes lock.apply and lock.release permissions and drops stale responses across rapid switches", async () => {
    let resolveFirstApply!: (value: KernelDecision) => void;
    mockCanI
      .mockImplementationOnce(
        () =>
          new Promise<KernelDecision>((resolve) => {
            resolveFirstApply = resolve;
          })
      )
      .mockResolvedValueOnce(decision(true))
      .mockResolvedValueOnce(decision(false))
      .mockResolvedValueOnce(decision(true));

    const studyRef = ref<string | null>(STUDY_A);
    const scope = effectScope();
    const lock = scope.run(() =>
      useSignedKernelLock({ studyRef: () => studyRef.value })
    )!;

    studyRef.value = STUDY_B;
    await nextTick();
    await flushPromises();

    expect(lock.canApply.value).toBe(false);
    expect(lock.canRelease.value).toBe(true);

    // Resolve earlier STUDY_A probe out of order; state must remain STUDY_B's.
    resolveFirstApply(decision(true));
    await flushPromises();

    expect(lock.canApply.value).toBe(false);
    expect(lock.canRelease.value).toBe(true);

    studyRef.value = null;
    await nextTick();
    await flushPromises();
    expect(lock.canApply.value).toBe(false);
    expect(lock.canRelease.value).toBe(false);

    scope.stop();
  });

  it("derives signer username and full name from authStore with safe defaults", () => {
    const auth = useAuthStore();
    const scope = effectScope();
    const lock = scope.run(() =>
      useSignedKernelLock({ studyRef: () => STUDY_A, watchPermissions: false })
    )!;

    expect(lock.signerUsername.value).toBe("data-manager");
    expect(lock.signerFullName.value).toBe("data-manager");

    auth.user = {
      email: "dm@cadence.test",
      full_name: "Dana Manager",
    } as never;

    expect(lock.signerUsername.value).toBe("dm@cadence.test");
    expect(lock.signerFullName.value).toBe("Dana Manager");

    auth.user = {
      username: "dm.lead",
      email: "dm.lead@cadence.clinical",
      firstName: "Dana",
      lastName: "Mercer",
    } as never;

    expect(lock.signerUsername.value).toBe("dm.lead");
    expect(lock.signerFullName.value).toBe("Dana Mercer");
    scope.stop();
  });

  it("generates fresh UUIDs per apply/release attempt, executes signed calls, and formats banners", async () => {
    const applied: KernelLock[] = [];
    const released: KernelLock[] = [];
    const scope = effectScope();
    const lock = scope.run(() =>
      useSignedKernelLock({
        studyRef: () => STUDY_A,
        onApplied: (item) => {
          applied.push(item);
        },
        onReleased: (item) => {
          released.push(item);
        },
      })
    )!;
    await flushPromises();

    // Rejects blank or <10 trimmed character inputs
    expect(
      lock.openApply({ scopeRef: SCOPE_REF, kind: "Frozen", reason: "   " })
    ).toBe(false);
    expect(
      lock.openApply({
        scopeRef: SCOPE_REF,
        kind: "Frozen",
        reason: "  short  ",
      })
    ).toBe(false);
    expect(
      lock.openRelease({
        lockRef: LOCK_REF,
        lockKind: "Frozen",
        reason: "  short  ",
      })
    ).toBe(false);
    expect(lock.modalOp.value).toBeNull();

    expect(
      lock.openApply({
        scopeRef: ` ${SCOPE_REF} `,
        kind: "Frozen",
        reason: " Interim cut ",
        targetLabel: "participant",
      })
    ).toBe(true);
    const firstOp = lock.modalOp.value!;
    expect(firstOp.mode).toBe("apply");
    expect(lock.signatureModalProps.value.actionUrl).toBe(LOCK_APPLY_ACTION);
    expect(lock.signatureModalProps.value.semanticAction).toBe(
      LOCK_APPLY_SEMANTIC_ACTION
    );
    expect(lock.signatureModalProps.value.meaning).toBe("Approved");
    expect(lock.signatureModalProps.value.meanings).toEqual([
      "Approved",
      "Responsibility",
    ]);
    expect(lock.signatureModalProps.value.initialChangeReason).toBe(
      "Interim cut"
    );
    expect(lock.LOCK_SIGNING_REASONS).toEqual([
      "Database lock readiness verified per data management plan",
      "CLINICAL_QC",
    ]);

    // Second attempt generates fresh keys
    lock.openApply({
      scopeRef: SCOPE_REF,
      kind: "Locked",
      reason: "Database lock",
      targetLabel: "Study CAD-101",
    });
    const secondOp = lock.modalOp.value!;
    expect(secondOp.idempotencyKey).not.toBe(firstOp.idempotencyKey);

    mockApplyLock.mockResolvedValueOnce({
      ref: "assertion:lock-1",
      kind: "Locked",
    });
    await expect(
      lock.executeSign("sig-token-1", "Responsibility")
    ).resolves.toEqual({ kind: "signed" });

    expect(mockApplyLock).toHaveBeenCalledWith({
      studyRef: STUDY_A,
      scopeRef: SCOPE_REF,
      kind: "Locked",
      meaning: "Responsibility",
      lockId: (secondOp as Extract<typeof secondOp, { mode: "apply" }>).lockId,
      attestationId: secondOp.attestationId,
      sigToken: "sig-token-1",
      reason: "Database lock",
      idempotencyKey: secondOp.idempotencyKey,
    });
    expect(lock.outcome.value).toEqual({
      kind: "ok",
      message: "Locked applied to Study CAD-101.",
    });
    expect(applied).toHaveLength(1);

    // Release with and without targetLabel
    expect(
      lock.openRelease({
        lockRef: LOCK_REF,
        lockKind: "Frozen",
        reason: "Reopen participant",
        targetLabel: "participant",
      })
    ).toBe(true);
    expect(lock.signatureModalProps.value.actionUrl).toBe(
      "/api/v1/kernel/locks/assertion:01960000-0000-7000-8000-000000000020/release"
    );
    expect(lock.signatureModalProps.value.semanticAction).toBe(
      LOCK_RELEASE_SEMANTIC_ACTION
    );

    mockReleaseLock.mockResolvedValueOnce({
      ref: "assertion:lock-1",
      kind: "Frozen",
      released: true,
    });
    await lock.executeSign("sig-token-2", "Approved");
    expect(lock.outcome.value).toEqual({
      kind: "ok",
      message: "Frozen released on participant.",
    });
    expect(released).toHaveLength(1);

    lock.openRelease({
      lockRef: LOCK_REF,
      lockKind: "Frozen",
      reason: "Study-level release",
    });
    mockReleaseLock.mockResolvedValueOnce({
      ref: "assertion:lock-1",
      kind: "Frozen",
      released: true,
    });
    await lock.executeSign("sig-token-3", "Approved");
    expect(lock.outcome.value).toEqual({
      kind: "ok",
      message: "Frozen released.",
    });

    lock.closeModal();
    expect(lock.modalOp.value).toBeNull();
    scope.stop();
  });

  it("formats lock API failures with describeLockError, updates outcome, and rethrows with cause", async () => {
    const scope = effectScope();
    const lock = scope.run(() =>
      useSignedKernelLock({ studyRef: () => STUDY_A, watchPermissions: false })
    )!;

    lock.openApply({
      scopeRef: SCOPE_REF,
      kind: "Locked",
      reason: "Lock attempt",
    });

    const conflict = new ApiError("Conflict", 409, null, {
      code: ASSERTION_ALREADY_LOCKED,
    });
    mockApplyLock.mockRejectedValueOnce(conflict);

    await expect(
      lock.executeSign("sig-token-err", "Approved")
    ).rejects.toThrowError(
      "That lock state already changed; reload and inspect the current locks."
    );
    expect(lock.outcome.value).toEqual({
      kind: "error",
      message:
        "That lock state already changed; reload and inspect the current locks.",
    });
    expect(lock.busy.value).toBe(false);

    // Fallback when canI rejects
    mockCanI.mockRejectedValueOnce(new Error("Gateway down"));
    await lock.probePermissions(STUDY_A);
    expect(lock.canApply.value).toBe(false);
    expect(lock.canRelease.value).toBe(false);
    expect(kernelApi.canI).toBeDefined();

    scope.stop();
  });

  it("evaluates scope lock readiness, blocks Locked while allowing Frozen on open blockers, and refreshes after signing", async () => {
    const blockedReadiness: KernelLockReadiness = {
      study_ref: STUDY_A,
      study_code: "CAD-101",
      scope_ref: SCOPE_REF,
      scope_kind: "enrollment",
      ready_for_lock: false,
      can_freeze: true,
      open_query_count: 1,
      missing_required_item_count: 0,
      unverified_value_count: 0,
      unsigned_form_count: 0,
      unopened_visit_count: 0,
      open_error_finding_count: 0,
      blocker_count: 1,
      blockers: [],
      explanation: {
        subject: SCOPE_REF,
        claim: "Blocked",
        producer: "test",
        steps: [],
        conditions: [],
        next_actions: [],
      },
    };
    const clearReadiness: KernelLockReadiness = {
      ...blockedReadiness,
      ready_for_lock: true,
      open_query_count: 0,
      blocker_count: 0,
    };
    mockGetStudyLockReadiness
      .mockResolvedValueOnce(blockedReadiness)
      .mockResolvedValueOnce(clearReadiness);

    const scope = effectScope();
    const lock = scope.run(() =>
      useSignedKernelLock({
        studyRef: () => STUDY_A,
        scopeRef: () => SCOPE_REF,
      })
    )!;
    await flushPromises();

    expect(mockGetStudyLockReadiness).toHaveBeenCalledWith(
      STUDY_A,
      SCOPE_REF,
      undefined,
      { limit: 0 }
    );
    expect(lock.readiness.value).toEqual(blockedReadiness);
    expect(lock.blockerCount.value).toBe(1);
    expect(lock.isLockBlockedByReadiness.value).toBe(true);

    // Locked is blocked while Frozen remains available
    expect(
      lock.openApply({
        scopeRef: SCOPE_REF,
        kind: "Locked",
        reason: "Attempt hard lock",
      })
    ).toBe(false);
    expect(
      lock.openApply({
        scopeRef: SCOPE_REF,
        kind: "Frozen",
        reason: "Freeze while query closes",
      })
    ).toBe(true);

    mockApplyLock.mockResolvedValueOnce({
      ref: "assertion:lock-freeze",
      kind: "Frozen",
    });
    await lock.executeSign("sig-tok-freeze", "Approved");

    expect(mockGetStudyLockReadiness).toHaveBeenCalledTimes(2);
    expect(lock.readiness.value).toEqual(clearReadiness);
    expect(lock.isLockBlockedByReadiness.value).toBe(false);
    expect(lock.canFreezeByReadiness.value).toBe(true);

    scope.stop();
  });

  it("maps all six lock readiness gate counts, category labels, and blocker detail descriptions", () => {
    const fullReadiness: KernelLockReadiness = {
      study_ref: STUDY_A,
      study_code: "CAD-101",
      scope_ref: SCOPE_REF,
      scope_kind: "study",
      ready_for_lock: false,
      can_freeze: true,
      open_query_count: 1,
      missing_required_item_count: 2,
      unverified_value_count: 3,
      unsigned_form_count: 4,
      unopened_visit_count: 5,
      open_error_finding_count: 6,
      blocker_count: 21,
      blockers: [],
      explanation: {
        subject: SCOPE_REF,
        claim: "Blocked",
        producer: "test",
        steps: [],
        conditions: [],
        next_actions: [],
      },
    };

    const gates = buildLockReadinessGates(fullReadiness);
    expect(gates.map((g) => [g.kind, g.count])).toEqual([
      ["OpenQuery", 1],
      ["MissingRequiredItem", 2],
      ["UnverifiedValue", 3],
      ["UnsignedForm", 4],
      ["UnopenedVisit", 5],
      ["ErrorFinding", 6],
    ]);

    expect(normalizeLockBlockerKind("unverified_value")).toBe(
      "UnverifiedValue"
    );
    expect(normalizeLockBlockerKind("unsigned_form")).toBe("UnsignedForm");
    expect(normalizeLockBlockerKind("unopened_visit")).toBe("UnopenedVisit");
    expect(normalizeLockBlockerKind("error_finding")).toBe("ErrorFinding");
    expect(formatLockBlockerKindLabel("UnverifiedValue")).toBe(
      "Unverified value"
    );
    expect(formatLockBlockerKindLabel("UnsignedForm", true)).toBe(
      "Signature superseded"
    );
    expect(formatLockBlockerKindLabel("ErrorFinding")).toBe("Error finding");

    expect(
      formatLockBlockerDetail({
        kind: "UnverifiedValue",
        masked: false,
        owner: "Clinical Research Associate",
        item_label: "Systolic BP",
        current_revision: 2,
      })
    ).toContain("Revision 2");
    expect(
      formatLockBlockerDetail({
        kind: "UnsignedForm",
        masked: false,
        owner: "Principal Investigator",
        collection_title: "Vital Signs",
        signature_superseded: true,
      })
    ).toContain("superseded");
    expect(
      formatLockBlockerDetail({
        kind: "UnopenedVisit",
        masked: false,
        owner: "Clinical Research Coordinator",
        planned_activity_name: "Week 4 Visit",
        planned_date: "2026-05-15",
      })
    ).toContain("Week 4 Visit");
    expect(
      formatLockBlockerDetail({
        kind: "ErrorFinding",
        masked: false,
        owner: "Data Manager",
        rule_id: "DM-AGE-001",
      })
    ).toContain("DM-AGE-001");
    expect(
      formatLockBlockerDetail({
        kind: "OpenQuery",
        masked: true,
        owner: "Restricted",
        detail: "Blinded blocker",
      })
    ).toContain("Blinded");
  });

  it("evaluates FinalDatabaseLock readiness gates, formats screening and SDR blockers, and binds verified OIDC signer roles", async () => {
    const auth = useAuthStore();
    auth.user = {
      username: "dm.alice",
      roles: ["TRIAL_DATA_MANAGER"],
    } as never;

    const milestone = ref<"InterimCut" | "FinalDatabaseLock">("InterimCut");
    mockGetStudyLockReadiness
      .mockResolvedValueOnce({
        study_ref: STUDY_A,
        study_code: "CAD-101",
        scope_ref: STUDY_A,
        scope_kind: "study",
        milestone: "InterimCut",
        ready_for_lock: true,
        can_freeze: true,
        open_query_count: 0,
        missing_required_item_count: 0,
        unverified_value_count: 0,
        unsigned_form_count: 0,
        unopened_visit_count: 0,
        open_error_finding_count: 0,
        blocker_count: 0,
        blockers: [],
      })
      .mockResolvedValueOnce({
        study_ref: STUDY_A,
        study_code: "CAD-101",
        scope_ref: STUDY_A,
        scope_kind: "study",
        milestone: "FinalDatabaseLock",
        ready_for_lock: false,
        can_freeze: true,
        open_query_count: 0,
        missing_required_item_count: 0,
        unverified_value_count: 0,
        unreviewed_value_count: 2,
        unsigned_form_count: 0,
        unopened_visit_count: 0,
        screening_enrollment_count: 1,
        pending_scheduled_visit_count: 0,
        open_error_finding_count: 0,
        blocker_count: 3,
        blockers: [],
      })
      .mockResolvedValueOnce({
        study_ref: STUDY_A,
        study_code: "CAD-101",
        scope_ref: STUDY_A,
        scope_kind: "study",
        milestone: "FinalDatabaseLock",
        ready_for_lock: true,
        can_freeze: true,
        open_query_count: 0,
        missing_required_item_count: 0,
        unverified_value_count: 0,
        unreviewed_value_count: 0,
        unsigned_form_count: 0,
        unopened_visit_count: 0,
        screening_enrollment_count: 0,
        pending_scheduled_visit_count: 0,
        open_error_finding_count: 0,
        blocker_count: 0,
        blockers: [],
      });

    const scope = effectScope();
    const lock = scope.run(() =>
      useSignedKernelLock({
        studyRef: () => STUDY_A,
        scopeRef: () => STUDY_A,
        milestone: () => milestone.value,
      })
    )!;
    await flushPromises();

    expect(lock.verifiedSignerRole.value).toBe("Trial Data Manager");
    expect(lock.hasVerifiedOidcRole.value).toBe(true);
    expect(lock.signatureModalProps.value.signerRole).toBe(
      "Trial Data Manager"
    );
    expect(lock.signatureModalProps.value.lockSignerRole).toBe(true);

    milestone.value = "FinalDatabaseLock";
    await nextTick();
    await flushPromises();

    expect(mockGetStudyLockReadiness).toHaveBeenLastCalledWith(
      STUDY_A,
      STUDY_A,
      "FinalDatabaseLock",
      { limit: 0 }
    );
    expect(
      lock.readinessGates.value.map((g) => [g.key, g.count])
    ).toContainEqual(["screening_enrollments", 1]);
    expect(
      lock.readinessGates.value.map((g) => [g.key, g.count])
    ).toContainEqual(["unreviewed_values", 2]);

    expect(normalizeLockBlockerKind("screening_enrollment")).toBe(
      "ScreeningEnrollment"
    );
    expect(normalizeLockBlockerKind("unreviewed_value")).toBe(
      "UnreviewedValue"
    );
    expect(formatLockBlockerKindLabel("ScreeningEnrollment")).toBe(
      "Screening disposition"
    );
    expect(formatLockBlockerKindLabel("UnreviewedValue")).toBe(
      "Unreviewed value (SDR)"
    );
    expect(
      formatLockBlockerDetail({
        kind: "ScreeningEnrollment",
        masked: false,
        subject_code: "SUBJ-1009",
      })
    ).toContain("SUBJ-1009 requires enrollment or screen-failure disposition");
    expect(
      formatLockBlockerDetail({
        kind: "UnreviewedValue",
        masked: false,
        item_label: "Diastolic BP",
        current_revision: 1,
      })
    ).toContain("Revision 1 awaiting source data review");

    // Refresh to clear FinalDatabaseLock readiness and apply with milestone
    await lock.reloadReadiness();
    expect(
      lock.openApply({
        scopeRef: STUDY_A,
        kind: "Locked",
        reason: "Final database lock closeout",
      })
    ).toBe(true);
    mockApplyLock.mockResolvedValueOnce({
      ref: "assertion:final-lock",
      kind: "Locked",
    });
    await lock.executeSign("sig-tok-final", "Approved");
    expect(mockApplyLock).toHaveBeenCalledWith(
      expect.objectContaining({
        studyRef: STUDY_A,
        scopeRef: STUDY_A,
        kind: "Locked",
        milestone: "FinalDatabaseLock",
      })
    );

    // Sponsor Admin claim derives Sponsor Admin role even alongside multi-role claims
    auth.currentPersona = "super_admin";
    auth.rawRoles = [
      "Sponsor Admin",
      "Data Manager",
      "Principal Investigator",
    ] as never;
    expect(lock.verifiedSignerRole.value).toBe("Sponsor Admin");
    expect(lock.signatureModalProps.value.signerRole).toBe("Sponsor Admin");

    // Switching currentPersona to data_manager binds Trial Data Manager
    auth.currentPersona = "data_manager";
    auth.rawRoles = ["Data Manager"] as never;
    expect(lock.verifiedSignerRole.value).toBe("Trial Data Manager");
    expect(lock.signatureModalProps.value.signerRole).toBe(
      "Trial Data Manager"
    );

    auth.currentPersona = null;
    auth.rawRoles = [] as never;
    auth.user = {
      username: "sponsor.admin",
      roles: ["SPONSOR_ADMIN"],
    } as never;
    expect(lock.verifiedSignerRole.value).toBe("Sponsor Admin");
    expect(lock.signatureModalProps.value.signerRole).toBe("Sponsor Admin");

    scope.stop();
  });

  it("loads zero blocker rows on mount and paginates drawer blockers on demand via ensureBlockersLoaded and loadMoreBlockers", async () => {
    const allBlockers = [
      {
        kind: "OpenQuery",
        owner: "Site Coordinator",
        target_ref: "observation:01960000-0000-7000-8000-000000000101",
        masked: false,
        mask: null,
        next_action: "Answer query 1",
      },
      {
        kind: "MissingRequiredItem",
        owner: "Site Coordinator",
        target_ref: "collection_instance:01960000-0000-7000-8000-000000000102",
        masked: false,
        mask: null,
        next_action: "Record missing item",
      },
      {
        kind: "UnsignedForm",
        owner: "Principal Investigator",
        target_ref: "collection_instance:01960000-0000-7000-8000-000000000103",
        masked: false,
        mask: null,
        next_action: "Sign form",
      },
    ];

    mockGetStudyLockReadiness.mockImplementation(
      async (
        _study: string,
        _scope?: string,
        _milestone?: string,
        query?: { limit?: number; offset?: number }
      ) => {
        const offset = query?.offset ?? 0;
        const limit = query?.limit ?? allBlockers.length;
        return {
          study_ref: STUDY_A,
          study_code: "CAD-101",
          scope_ref: SCOPE_REF,
          scope_kind: "enrollment",
          ready_for_lock: false,
          can_freeze: true,
          open_query_count: 1,
          missing_required_item_count: 1,
          unverified_value_count: 0,
          unsigned_form_count: 1,
          unopened_visit_count: 0,
          open_error_finding_count: 0,
          blocker_count: 3,
          blockers: allBlockers.slice(offset, offset + limit),
        };
      }
    );

    const scopeRef = ref(SCOPE_REF);
    const scope = effectScope();
    const lock = scope.run(() =>
      useSignedKernelLock({
        studyRef: () => STUDY_A,
        scopeRef: () => scopeRef.value,
        blockerPageSize: 2,
      })
    )!;
    await flushPromises();

    // Summary load requests limit=0, exposes blocker_count=3, and holds 0 itemized rows
    expect(mockGetStudyLockReadiness).toHaveBeenCalledTimes(1);
    expect(mockGetStudyLockReadiness).toHaveBeenLastCalledWith(
      STUDY_A,
      SCOPE_REF,
      undefined,
      { limit: 0 }
    );
    expect(lock.blockerCount.value).toBe(3);
    expect(lock.pagedBlockers.value).toHaveLength(0);
    expect(lock.hasMoreBlockers.value).toBe(false);

    // Opening drawer loads page 1 (limit=2, offset=0)
    await lock.ensureBlockersLoaded();
    expect(mockGetStudyLockReadiness).toHaveBeenCalledTimes(2);
    expect(mockGetStudyLockReadiness).toHaveBeenLastCalledWith(
      STUDY_A,
      SCOPE_REF,
      undefined,
      { limit: 2, offset: 0 }
    );
    expect(lock.pagedBlockers.value).toHaveLength(2);
    expect(lock.hasMoreBlockers.value).toBe(true);

    // Calling ensureBlockersLoaded again does not re-fetch
    await lock.ensureBlockersLoaded();
    expect(mockGetStudyLockReadiness).toHaveBeenCalledTimes(2);

    // Clicking Load more loads page 2 (limit=2, offset=2)
    await lock.loadMoreBlockers();
    expect(mockGetStudyLockReadiness).toHaveBeenCalledTimes(3);
    expect(mockGetStudyLockReadiness).toHaveBeenLastCalledWith(
      STUDY_A,
      SCOPE_REF,
      undefined,
      { limit: 2, offset: 2 }
    );
    expect(lock.pagedBlockers.value).toHaveLength(3);
    expect(lock.hasMoreBlockers.value).toBe(false);

    // Switching scope resets pagedBlockers and issues fresh limit=0 summary query
    scopeRef.value = STUDY_A;
    await nextTick();
    await flushPromises();
    expect(lock.pagedBlockers.value).toHaveLength(0);
    expect(mockGetStudyLockReadiness).toHaveBeenLastCalledWith(
      STUDY_A,
      STUDY_A,
      undefined,
      { limit: 0 }
    );

    scope.stop();
  });
});
