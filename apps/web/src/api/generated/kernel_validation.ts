/**
 * Generated from docs/openapi/kernel_validation_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/api/v1/kernel/studies/{studyRef}/rule-packs": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists rule-pack library items in the tenant and indicates which versions are pinned on the study. */
    get: operations["KernelListStudyRulePacks"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/rule-packs/{itemRef}/preview": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Evaluates a draft or approved rule pack in memory over the study's current collection records without mutating state. */
    post: operations["KernelPreviewStudyRulePack"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/library-items/{itemRef}/approve": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Approves a draft library item version with an Approved attestation (library_item.approve). */
    post: operations["KernelApproveLibraryItem"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/standards": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    /** Declares or updates the approved rule-pack library items pinned on a study (study.declare_standards). */
    put: operations["KernelDeclareStudyRulePacks"];
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/validation/findings": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Lists derived validation findings for a study, optionally filtered by stage, repeatable status, severity, rule pack or dataset. */
    get: operations["KernelListStudyValidationFindings"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/studies/{studyRef}/attention": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Lists a study's open proposals and active (Open or Investigating) validation findings in one attention read.
     * @description studyRef accepts a study NodeRef or study code. Returns the pinned study NodeRef, open proposals masked in place, and visible Open or Investigating findings up to limit (default 20).
     */
    get: operations["KernelGetStudyAttention"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/validation/findings/{findingRef}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns one derived validation finding and its structured provenance explanation. */
    get: operations["KernelGetValidationFinding"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/validation/findings/{findingRef}/investigate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Marks an open validation finding as under investigation (validation_finding.investigate). */
    post: operations["KernelInvestigateValidationFinding"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/validation/findings/{findingRef}/classify": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Classifies a detected validation finding (validation_finding.classify). */
    post: operations["KernelClassifyValidationFinding"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/validation/findings/{findingRef}/accept": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Accepts an open or investigating validation finding with a Responsibility electronic signature (validation_finding.accept). */
    post: operations["KernelAcceptValidationFinding"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/validation/findings/{findingRef}/explain": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Explains an open or investigating validation finding with an Approved electronic signature (validation_finding.explain). */
    post: operations["KernelExplainValidationFinding"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/validation/findings/{findingRef}/reopen": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Withdraws an investigation, acceptance or explanation on a validation finding (validation_finding.reopen). */
    post: operations["KernelReopenValidationFinding"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/validation/studies/validate": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /** Evaluates a candidate study/protocol definition against structural, reference-integrity, and schedule conformance rules without persisting any durable state (CORE-FEAT-712). */
    post: operations["KernelValidateStudy"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/rule-packs": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    /**
     * Drafts a versioned RulePack library item from a JSON pack with required SHA-256 verification (library_item.draft).
     * @description Validates the JSON rule pack with the rule-pack reader, verifies 'expected_sha256' against the UTF-8 content bytes before writing anything, records the SHA-256 digest, actor, and reason in the audit trail in one transaction, replays content identical to the newest version idempotently, and otherwise creates a new Draft version, also when the content matches an older version, without altering earlier versions.
     */
    post: operations["KernelDraftRulePack"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/kernel/work-queues": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /**
     * Reads the caller's capability-keyed work queues in the current tenant or within a scope.
     * @description within is an optional NodeRef or study code (for example study:<uuid>, study_site:<uuid>, or CADENCE-101); code repeats to filter queue codes; limit is 1 to 200 (default 50). Restricted or blinded items remain in place with masked set to NotPermitted or Blinded.
     */
    get: operations["KernelReadWorkQueues"];
    put?: never;
    /** Defines the next version of a capability-keyed work queue in the caller's tenant (work_queue.define). */
    post: operations["KernelDefineWorkQueue"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
}
export type webhooks = Record<string, never>;
export interface components {
  schemas: {
    /**
     * @description A condition a rule evaluated, whether it was met, and the evidence it was decided on (K-AUTH-6). Unmet conditions
     *     name what is missing; met conditions let the UI show a checklist rather than only the failure.
     */
    Kernel_EvaluatedCondition: {
      /** @description Stable machine code for the condition (for example `qualification.current`), for localisation and tests. */
      code: string;
      /** @description What the condition requires, in words a user can act on. */
      description: string;
      /** @description Whether the condition held. */
      met: boolean;
      /** @description The objects the decision rests on: the grant, the training record, the lock. Empty when the evidence is absent. */
      evidence: unknown[];
    };
    /**
     * @description Why something holds: why an action is permitted or denied, why an object is in its state, why a finding was raised
     *     or why a metric has its value (ADR-2482, spec §5.5, Canvas D3). The component that owns the rule produces it;
     *     applications and the UI render it and never compose one themselves (K-EXP-1).
     */
    Kernel_Explanation: {
      subject: null | components["schemas"]["Kernel_NodeRef"];
      /** @description The conclusion, as one sentence ("Signing eligibility for 017-004 is not permitted"). */
      claim: string;
      /** @description The component and rule version that produced it (for example `kernel.authorization`). */
      producer: string;
      /** @description The chain of reasoning, each claim with the evidence behind it. */
      steps: components["schemas"]["Kernel_ExplanationStep"][];
      /** @description Every condition the producer evaluated, met and unmet, each with its evidence. */
      conditions: components["schemas"]["Kernel_EvaluatedCondition"][];
      /** @description What would change the outcome, when the producer knows. */
      next_actions: components["schemas"]["Kernel_NextAction"][];
      /** @description The conditions that were not met; empty when the outcome is not blocked by any. */
      unmet_conditions?: components["schemas"]["Kernel_EvaluatedCondition"][];
    };
    /** @description One claim in an explanation's chain, with the objects that support it. */
    Kernel_ExplanationStep: {
      /** @description What this step establishes. */
      claim: string;
      /** @description Objects the reader can open to check the claim. */
      evidence: unknown[];
    };
    Kernel_KernelAcceptFindingRequest: {
      rationale: string;
      /** Format: uuid */
      attestation_id?: null | string;
    };
    Kernel_KernelApproveLibraryItemRequest: {
      meaning?: null | string;
      /** Format: uuid */
      attestation_id?: null | string;
    };
    Kernel_KernelClassifyFindingRequest: {
      classification: string;
    };
    Kernel_KernelConformanceContextResponse: {
      model_release: string;
      rule_release: string;
      vocabulary_release: string;
      implementation_guide_profile: string;
      digest: string;
    };
    Kernel_KernelConformanceFindingResponse: {
      rule_id: string;
      severity: string;
      message: string;
      path?: null | string;
    };
    Kernel_KernelDeclareStudyRulePacksRequest: {
      rule_pack_refs: string[];
    };
    Kernel_KernelDefineWorkQueueRequest: {
      code: null | string;
      title: null | string;
      capability: null | string;
      verb_class: null | string;
      source: null | string;
      /** Format: uuid */
      work_queue_definition_id?: null | string;
    };
    Kernel_KernelDraftRulePackRequest: {
      key: string;
      content: string;
      expected_sha256: string;
      title?: null | string;
      standard_version_refs?: null | string[];
    };
    Kernel_KernelDraftRulePackResponse: {
      ref: string;
      key: string;
      /** Format: int32 */
      version: number | string;
      title: string;
      description: null | string;
      status: string;
      content_hash: string;
      source_sha256: null | string;
      /** Format: int32 */
      rule_count: number | string;
      rules: components["schemas"]["Kernel_KernelRuleSummaryResponse"][];
      replayed: boolean;
    };
    Kernel_KernelExplainFindingRequest: {
      explanation: string;
      /** Format: uuid */
      attestation_id?: null | string;
    };
    Kernel_KernelFindingDecisionResponse: {
      status: string;
      decided_by: string;
      /** Format: date-time */
      decided_at: string;
      text: null | string;
      decided_on_run_ref: null | string;
      attestation_ref: null | string;
    };
    Kernel_KernelFindingObservedValueResponse: {
      variable: string;
      value: null | string;
    };
    Kernel_KernelProposalAffectedResponse: {
      ref: string;
      mask: null | string;
    };
    Kernel_KernelProposalPlanResponse: {
      ref: string;
      title: null | string;
      /** Format: int32 */
      number: null | number | string;
      media_type: null | string;
      content_hash: null | string;
      mask: null | string;
    };
    Kernel_KernelProposalResponse: {
      ref: null | string;
      study: null | string;
      intent: null | string;
      plan: null | components["schemas"]["Kernel_KernelProposalPlanResponse"];
      affected:
        null | components["schemas"]["Kernel_KernelProposalAffectedResponse"][];
      simulated_impact: null | string;
      requested_capabilities: null | string[];
      /** Format: date-time */
      proposed_at: null | string;
      /** Format: date-time */
      expires_at: null | string;
      proposed_by: null | string;
      proposed_by_kind: null | string;
      requested_by: null | string;
      model_id: null | string;
      /** Format: double */
      confidence_score: null | number | string;
      content_hash: null | string;
      status: null | string;
      /** Format: date-time */
      decided_at: null | string;
      decided_by: null | string;
      approval_attestation: null | string;
      decision_reason: null | string;
      is_escalated: null | boolean;
      escalated_to: null | string;
      escalation_reason: null | string;
      mask: null | string;
    };
    Kernel_KernelRulePackPreviewResponse: {
      item_ref: string;
      /** Format: int32 */
      forms_evaluated: number | string;
      /** Format: int32 */
      rules_evaluated: number | string;
      /** Format: int32 */
      violation_count: number | string;
      violations: components["schemas"]["Kernel_KernelRulePackPreviewViolationResponse"][];
    };
    Kernel_KernelRulePackPreviewViolationResponse: {
      /** Format: uuid */
      form_id: string;
      pack_key: string;
      rule_id: string;
      /** Format: int32 */
      rule_version: number | string;
      severity: string;
      dataset: string;
      item_id: null | string;
      message: string;
      remediation_guidance: null | string;
    };
    Kernel_KernelRulePackResponse: {
      ref: string;
      key: string;
      /** Format: int32 */
      version: number | string;
      title: string;
      description: null | string;
      status: string;
      pinned: boolean;
      content_hash: string;
      /** Format: int32 */
      rule_count: number | string;
      rules: components["schemas"]["Kernel_KernelRuleSummaryResponse"][];
    };
    Kernel_KernelRuleSummaryResponse: {
      id: string;
      /** Format: int32 */
      version: number | string;
      stage: string;
      dataset: null | string;
      severity: string;
      explanation: string;
      remediation_guidance: null | string;
      condition?: null | string;
    };
    Kernel_KernelStudyAttentionResponse: {
      study_ref: string;
      proposals: components["schemas"]["Kernel_KernelProposalResponse"][];
      findings: components["schemas"]["Kernel_KernelValidationFindingResponse"][];
      sdv_alerts?:
        null | components["schemas"]["Kernel_KernelStudySdvAlertResponse"][];
    };
    Kernel_KernelStudyRulePacksResponse: {
      study_ref: string;
      profile_ref: null | string;
      pinned_rule_pack_refs: string[];
      rule_packs: components["schemas"]["Kernel_KernelRulePackResponse"][];
    };
    Kernel_KernelStudySdvAlertResponse: {
      /**
       * Format: uuid
       * @description Unique identifier of the recorded alert episode.
       */
      alert_id: string;
      /**
       * Format: uuid
       * @description Kernel study UUID.
       */
      study_id: string;
      /**
       * Format: uuid
       * @description Optional kernel study-site UUID.
       */
      study_site_id: null | string;
      /**
       * Format: uuid
       * @description Kernel enrollment UUID.
       */
      enrollment_id: string;
      /**
       * Format: uuid
       * @description Optional kernel form (collection instance) UUID.
       */
      form_id: null | string;
      /**
       * Format: uuid
       * @description Kernel observation UUID.
       */
      observation_id: string;
      /** @description Resolved study code. */
      study_code: null | string;
      /** @description Resolved site code. */
      site_code: null | string;
      /** @description Resolved participant/subject code. */
      subject_code: null | string;
      /** @description Protocol collection specification identifier. */
      collection_spec_id: null | string;
      /** @description Protocol planned activity (visit) identifier. */
      planned_activity_id: null | string;
      /** @description Protocol form item identifier. */
      item_id: null | string;
      /**
       * Format: int32
       * @description Revision number that previously carried an active `Verified` assertion.
       */
      superseded_revision: number | string;
      /**
       * Format: int32
       * @description Latest observation revision number awaiting re-verification.
       */
      current_revision: number | string;
      /** @description Actor who verified int StudySdvAlertPayload.SupersededRevision. */
      verified_by: string;
      /**
       * Format: date-time
       * @description UTC timestamp when int StudySdvAlertPayload.SupersededRevision was verified.
       */
      verified_at: string;
      /** @description Actor who recorded int StudySdvAlertPayload.CurrentRevision. */
      modified_by: string;
      /**
       * Format: date-time
       * @description UTC timestamp when int StudySdvAlertPayload.CurrentRevision was recorded.
       */
      modified_at: string;
      /** @description Reason for change recorded on int StudySdvAlertPayload.CurrentRevision. */
      reason_for_change: string;
      /** @description Formatted monitor-facing alert summary. */
      message: string;
    };
    Kernel_KernelStudyValidationResponse: {
      status: string;
      accepted: boolean;
      candidate_digest: string;
      /** Format: date-time */
      evaluated_at: string;
      context: components["schemas"]["Kernel_KernelConformanceContextResponse"];
      findings: components["schemas"]["Kernel_KernelConformanceFindingResponse"][];
      diagnostic_summary?: null | string;
    };
    Kernel_KernelValidateStudyRequest: {
      content: string;
      study_ref?: null | string;
      model_release?: null | string;
      rule_release?: null | string;
      vocabulary_release?: null | string;
      implementation_guide_profile?: null | string;
    };
    Kernel_KernelValidationFindingDetailResponse: {
      finding: components["schemas"]["Kernel_KernelValidationFindingResponse"];
      explanation: components["schemas"]["Kernel_Explanation"];
    };
    Kernel_KernelValidationFindingPageResponse: {
      /** Format: int32 */
      total: number | string;
      findings: components["schemas"]["Kernel_KernelValidationFindingResponse"][];
    };
    Kernel_KernelValidationFindingResponse: {
      ref: string;
      study_ref: string;
      stage: string;
      pack_key: string;
      rule_pack_ref: string;
      rule_id: string;
      /** Format: int32 */
      rule_version: number | string;
      severity: string;
      status: string;
      blocks: boolean;
      target_kind: string;
      dataset: string;
      record_key: string;
      variable: null | string;
      message: string;
      expected: null | string;
      observed: components["schemas"]["Kernel_KernelFindingObservedValueResponse"][];
      first_detected_run_ref: string;
      last_detected_run_ref: string;
      resolved_by_run_ref: null | string;
      classification: null | string;
      decision?:
        null | components["schemas"]["Kernel_KernelFindingDecisionResponse"];
    };
    Kernel_KernelWorkItemResponse: {
      subject: null | string;
      subject_kind: string;
      title: null | string;
      /** Format: date-time */
      since: string;
      masked: null | string;
      target:
        null | components["schemas"]["Kernel_KernelWorkItemTargetResponse"];
    };
    Kernel_KernelWorkItemTargetResponse: {
      study_ref: null | string;
      /** Format: uuid */
      study_id: null | string;
      /** Format: uuid */
      enrollment_id: null | string;
      /** Format: uuid */
      form_id: null | string;
      observation_ref: null | string;
      finding_ref: null | string;
      protocol_version_ref: null | string;
      proposal_ref?: null | string;
      site_code?: null | string;
      subject_code?: null | string;
      form_title?: null | string;
      collection_spec_id?: null | string;
      item_id?: null | string;
    };
    Kernel_KernelWorkQueueDefinitionResponse: {
      definition: string;
      code: string;
      /** Format: int32 */
      version: number | string;
      title: string;
      capability: string;
      verb_class: string;
      source: string;
    };
    Kernel_KernelWorkQueueResponse: {
      definition: string;
      code: string;
      /** Format: int32 */
      version: number | string;
      title: string;
      capability: string;
      items: components["schemas"]["Kernel_KernelWorkItemResponse"][];
      truncated: boolean;
    };
    Kernel_KernelWorkQueuesResponse: {
      queues: components["schemas"]["Kernel_KernelWorkQueueResponse"][];
    };
    /** @description Something the reader can do to change the outcome. */
    Kernel_NextAction: {
      /** @description The action in words ("Complete protocol v3 training"). */
      description: string;
      /** @description The capability the action needs, when it is a kernel command. */
      capability?: null | string;
      /** @description The object the action applies to, when there is one. */
      target?: unknown;
    };
    /**
     * @description The public reference to any kernel object (ADR-2481, spec §3.4): `kind:id` or `kind:id@version`, for
     *                 example `study_site:0192f3c4-5e6a-7b8c-9d0e-1f2a3b4c5d6e@3`. The same string is used in URLs, the command
     *                 palette, trace links and event envelopes.
     *                 * kind is a registered NodeKinds value.
     *     * id is the object's UUID in lower-case hyphenated form (never empty).
     *     * version is the object's positive version index. Without it the reference means "the object as of
     *                 the read's (valid_at, known_at)".
     *                 Each reference has exactly one string form: parsing rejects upper case, braces, leading zeros and unregistered
     *                 kinds, so two different strings never name the same object version.
     */
    Kernel_NodeRef: unknown;
    Kernel_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
  };
  responses: never;
  parameters: never;
  requestBodies: never;
  headers: never;
  pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
  KernelListStudyRulePacks: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyRef: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelStudyRulePacksResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelPreviewStudyRulePack: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyRef: string;
        itemRef: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelRulePackPreviewResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Aggregate.NotFound`, `K.Standards.LibraryItemUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelApproveLibraryItem: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        itemRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelApproveLibraryItemRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelRulePackResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`, `K.Trust.AuthenticationStale`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Standards.AttestationRejected`, `K.Subscription.Expired`, `K.Trust.PersonRequired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Standards.LibraryItemUnknown`, `K.Trust.TargetUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Standards.InvalidTransition`, `K.Trust.TargetContentChanged`, `K.Trust.TargetNotSignable`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Trust.MethodRequired`, `K.Trust.TargetKindUnsupported`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelDeclareStudyRulePacks: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        studyRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Kernel_KernelDeclareStudyRulePacksRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelStudyRulePacksResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Standards.LibraryItemUnknown`, `K.Standards.StudyUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Standards.DeclarationInvalid`, `K.Standards.NotApproved`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelListStudyValidationFindings: {
    parameters: {
      query?: {
        stage?: string;
        status?: string[];
        severity?: string;
        dataset?: string;
        pack_key?: string;
        limit?: number | string;
      };
      header?: never;
      path: {
        studyRef: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelValidationFindingPageResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelGetStudyAttention: {
    parameters: {
      query?: {
        limit?: number | string;
      };
      header?: never;
      path: {
        studyRef: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelStudyAttentionResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelGetValidationFinding: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        findingRef: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelValidationFindingDetailResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelInvestigateValidationFinding: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        findingRef: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelValidationFindingResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Validation.FindingUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Validation.InvalidTransition`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelClassifyValidationFinding: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        findingRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelClassifyFindingRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelValidationFindingResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Validation.FindingUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Validation.InvalidTransition`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelAcceptValidationFinding: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        findingRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelAcceptFindingRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelValidationFindingResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`, `K.Trust.AuthenticationStale`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`, `K.Trust.PersonRequired`, `K.Validation.AttestationRejected`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Trust.TargetUnknown`, `K.Validation.FindingUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Trust.TargetContentChanged`, `K.Trust.TargetNotSignable`, `K.Validation.InvalidTransition`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Trust.MethodRequired`, `K.Trust.TargetKindUnsupported`, `K.Validation.DecisionTextInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelExplainValidationFinding: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        findingRef: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelExplainFindingRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelValidationFindingResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`, `K.Trust.AuthenticationStale`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`, `K.Trust.PersonRequired`, `K.Validation.AttestationRejected`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Trust.TargetUnknown`, `K.Validation.FindingUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Trust.TargetContentChanged`, `K.Trust.TargetNotSignable`, `K.Validation.InvalidTransition`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Trust.MethodRequired`, `K.Trust.TargetKindUnsupported`, `K.Validation.DecisionTextInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelReopenValidationFinding: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        findingRef: string;
      };
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelValidationFindingResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Validation.FindingUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`, `K.Validation.InvalidTransition`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelValidateStudy: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelValidateStudyRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelStudyValidationResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Protocol.ConformanceContextMismatch`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelStudyValidationResponse"];
        };
      };
      /** @description Service Unavailable. Kernel errors: `K.Protocol.ConformanceIndeterminate`. */
      503: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelDraftRulePack: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelDraftRulePackRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelDraftRulePackResponse"];
        };
      };
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelDraftRulePackResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found. Kernel errors: `K.Standards.StandardVersionUnknown`. */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Payload Too Large */
      413: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.Standards.ContentHashMismatch`, `K.Standards.LibraryItemInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelReadWorkQueues: {
    parameters: {
      query?: {
        within?: string;
        code?: string[];
        limit?: number | string;
      };
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: never;
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelWorkQueuesResponse"];
        };
      };
      /** @description Bad Request. Kernel errors: `K.WorkQueue.QueryInvalid`. */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
  KernelDefineWorkQueue: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          null | components["schemas"]["Kernel_KernelDefineWorkQueueRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Kernel_KernelWorkQueueDefinitionResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unauthorized. Kernel errors: `K.Actor.Unresolved`. */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Forbidden. Kernel errors: `K.Authorization.Denied`, `K.Subscription.Expired`. */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Conflict. Kernel errors: `K.Aggregate.AlreadyExists`, `K.Aggregate.ConcurrencyConflict`, `K.Command.IdempotencyConflict`, `K.Recovery.WriteAuthorityFenced`. */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity. Kernel errors: `K.Command.IdempotencyKeyRequired`, `K.Command.Invalid`, `K.Command.ReasonForChangeRequired`, `K.Command.TenantRequired`, `K.WorkQueue.CapabilityInvalid`, `K.WorkQueue.CodeInvalid`, `K.WorkQueue.SourceUnknown`, `K.WorkQueue.TitleInvalid`. */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Kernel_ProblemDetails"];
        };
      };
    };
  };
}
