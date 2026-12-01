/**
 * Generated from docs/openapi/knowledge_openapi.json by scripts/generate-api-types.js.
 * Do not edit; run `pnpm --filter web generate:api` after regenerating the spec.
 */

export interface paths {
  "/healthz": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Knowledge base and study training health probe. */
    get: operations["KnowledgeHealthCheck"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/status": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    /** Returns Knowledge base operational status. */
    get: operations["KnowledgeStatus"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/contextual-help": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["ResolveContextualHelp"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/categories": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["ListKnowledgeCategories"];
    put?: never;
    post: operations["CreateKnowledgeCategory"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/articles": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["ListKnowledgeArticles"];
    put?: never;
    post: operations["CreateKnowledgeArticle"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/articles/{article_id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["GetKnowledgeArticle"];
    put: operations["UpdateKnowledgeArticle"];
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/articles/{article_id}/submit-review": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["SubmitKnowledgeArticleReview"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/articles/{article_id}/reject": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["RejectKnowledgeArticle"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/articles/{article_id}/approve": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["ApproveKnowledgeArticle"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/articles/{article_id}/publish": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["PublishKnowledgeArticle"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/articles/{article_id}/transition": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["TransitionKnowledgeArticle"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/articles/{article_id}/versions": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["ListKnowledgeArticleVersions"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/knowledge/articles/{article_id}/audit-log": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["GetKnowledgeArticleAuditLog"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/training/curricula": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["ListCurricula"];
    put?: never;
    post: operations["CreateCurriculum"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/training/curricula/{curriculum_id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["GetCurriculum"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/training/curricula/batch-assign": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["BatchAssignCurriculum"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/training/study-staff": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["ListStudyStaff"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/training/assignments": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["ListAssignments"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/training/assignments/{assignment_id}": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["GetAssignmentDetail"];
    put?: never;
    post?: never;
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/training/assignments/{assignment_id}/complete": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get?: never;
    put?: never;
    post: operations["CompleteTrainingAssignment"];
    delete?: never;
    options?: never;
    head?: never;
    patch?: never;
    trace?: never;
  };
  "/api/v1/training/archived-duty-endorsements": {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    get: operations["ListArchivedDutyEndorsements"];
    put?: never;
    post?: never;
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
    Knowledge_AnonymousTypeOfstringAndstring: {
      status: null | string;
      service: null | string;
    };
    Knowledge_ApproveKnowledgeArticleRequestDto: {
      signature_meaning?: null | string;
      /** Format: int32 */
      expected_version_index?: null | number | string;
    };
    Knowledge_ArchivedDutyEndorsementDto: {
      id: string;
      study_id: components["schemas"]["Knowledge_KernelStudyCode"];
      site_id: components["schemas"]["Knowledge_KernelSiteCode"];
      staff_user_id: string;
      staff_name: string;
      staff_role: string;
      task_code: string;
      duties: string;
      status: string;
      signed_off: boolean;
      pi_signature_hash: null | string;
      /** Format: date-time */
      pi_approved_at: null | string;
      batch_transaction_id: null | string;
      /** Format: date-time */
      created_at: null | string;
      created_by: string;
      reason_for_change: null | string;
      /** Format: date-time */
      valid_from: null | string;
      /** Format: date-time */
      valid_to: null | string;
      /** Format: date-time */
      recorded_from: null | string;
      /** Format: date-time */
      recorded_to: null | string;
    };
    Knowledge_BatchAssignCurriculumRequest: {
      curriculum_id: string;
      study_id: components["schemas"]["Knowledge_KernelStudyCode"];
      site_ids: null | unknown[];
      roles: null | string[];
      target_personnel_ids: null | string[];
      reason_for_change: null | string;
    };
    Knowledge_BatchAssignmentResponse: {
      batch_transaction_id: string;
      curriculum_id: string;
      study_id: components["schemas"]["Knowledge_KernelStudyCode"];
      /** Format: int32 */
      total_eligible: number | string;
      /** Format: int32 */
      total_assigned: number | string;
      /** Format: int32 */
      total_skipped: number | string;
      assignments: components["schemas"]["Knowledge_TrainingAssignmentDto"][];
      skipped_items: components["schemas"]["Knowledge_SkippedAssignmentItemDto"][];
      /** Format: date-time */
      executed_at: string;
    };
    Knowledge_CompleteTrainingAssignmentRequest: {
      quiz_answers: null | components["schemas"]["Knowledge_QuizAnswerDto"][];
      /** Format: int32 */
      time_spent_seconds: null | number | string;
      signature_payload: components["schemas"]["Knowledge_SignaturePayloadDto"];
    };
    Knowledge_CompleteTrainingAssignmentResponse: {
      assignment: components["schemas"]["Knowledge_TrainingAssignmentDto"];
      /** Format: double */
      quiz_score: number | string;
      /** Format: double */
      passing_score: number | string;
      sha256_seal: string;
      etmf_artifact_id: string;
      etmf_document_id: string;
      kernel_artifact_version_ref: string;
      kernel_qualification_ref: string;
      /** Format: date-time */
      executed_at: string;
    };
    Knowledge_ContextualHelpMappingDto: {
      id: string;
      route_pattern: string;
      persona: null | string;
      article_id: string;
      section_anchor: null | string;
      /** Format: int32 */
      priority: number | string;
      is_active: boolean;
    };
    Knowledge_ContextualHelpResponseDto: {
      matched_mapping:
        null | components["schemas"]["Knowledge_ContextualHelpMappingDto"];
      primary_article:
        null | components["schemas"]["Knowledge_KnowledgeArticleDto"];
      primary_version:
        null | components["schemas"]["Knowledge_KnowledgeArticleVersionDto"];
      section_anchor: null | string;
      related_articles: components["schemas"]["Knowledge_KnowledgeArticleDto"][];
    };
    Knowledge_CreateKnowledgeArticleRequestDto: {
      title: string;
      category_id: string;
      body_markdown: string;
      slug?: null | string;
      body_html?: null | string;
      version_label?: null | string;
      tags?: null | string[];
      study_scope?: null | string;
      site_scope?: null | string;
      curriculum_id?: null | string;
    };
    Knowledge_CreateKnowledgeCategoryRequestDto: {
      name: string;
      slug?: null | string;
      description?: null | string;
      parent_id?: null | string;
      persona_visibility?: null | string[];
    };
    Knowledge_CreateTrainingCurriculumRequest: {
      study_id: components["schemas"]["Knowledge_KernelStudyCode"];
      protocol_version: string;
      /** Format: int32 */
      protocol_version_number: null | number | string;
      title: string;
      description: null | string;
      qualification_code: null | string;
      /** Format: double */
      passing_score: null | number | string;
      modules: null | components["schemas"]["Knowledge_TrainingModuleDto"][];
      quiz_questions:
        null | components["schemas"]["Knowledge_TrainingQuizQuestionDto"][];
      reason_for_change: null | string;
    };
    Knowledge_KernelSiteCode: string;
    Knowledge_KernelStudyCode: string;
    Knowledge_KnowledgeArticleAuditEntryDto: {
      id: string;
      article_id: string;
      event_type: string;
      actor_user_id: string;
      target_status: null | string;
      version_label: null | string;
      /** Format: int64 */
      version_index: number | string;
      reason_for_change: string;
      sha256_hash: string;
      predecessor_hash: string;
      /** Format: date-time */
      created_at: string;
    };
    Knowledge_KnowledgeArticleDto: {
      id: string;
      slug: string;
      title: string;
      category_id: string;
      category_name: null | string;
      status: string;
      /** Format: int32 */
      version_index: number | string;
      version_label: string;
      current_published_version_id: null | string;
      tags: string[];
      author_user_id: string;
      last_edited_by: null | string;
      approved_by: null | string;
      body_markdown: null | string;
      body_html: null | string;
      /** Format: date-time */
      created_at: string;
      /** Format: date-time */
      updated_at: string;
      study_scope?: null | string;
      site_scope?: null | string;
      curriculum_id?: null | string;
      curriculum_title?: null | string;
      /** Format: int32 */
      assigned_training_count?: null | number | string;
    };
    Knowledge_KnowledgeArticleVersionDto: {
      id: string;
      article_id: string;
      /** Format: int32 */
      version_index: number | string;
      version_label: string;
      body_markdown: string;
      body_html: null | string;
      status_at_snapshot: string;
      is_locked: boolean;
      /** Format: date-time */
      created_at: string;
      created_by: string;
      reason_for_change: string;
    };
    Knowledge_KnowledgeCategoryDto: {
      id: string;
      name: string;
      slug: string;
      description: null | string;
      parent_id: null | string;
      persona_visibility: string[];
      is_deleted: boolean;
      /** Format: date-time */
      created_at: string;
      created_by: string;
    };
    Knowledge_ProblemDetails: {
      type?: null | string;
      title?: null | string;
      /** Format: int32 */
      status?: null | number | string;
      detail?: null | string;
      instance?: null | string;
    };
    Knowledge_PublishKnowledgeArticleRequestDto: {
      version_label?: null | string;
      signature_meaning?: null | string;
      curriculum_id?: null | string;
      /** Format: int32 */
      expected_version_index?: null | number | string;
    };
    Knowledge_QuizAnswerDto: {
      question_id: string;
      selected_option_id: string;
    };
    Knowledge_RejectKnowledgeArticleRequestDto: {
      /** Format: int32 */
      expected_version_index?: null | number | string;
    };
    Knowledge_SignaturePayloadDto: {
      meaning: string;
      reason_for_change: null | string;
    };
    Knowledge_SkippedAssignmentItemDto: {
      user_id: string;
      site_id: components["schemas"]["Knowledge_KernelSiteCode"];
      user_role: string;
      reason: string;
    };
    Knowledge_StudyStaffGrantDto: {
      user_id: string;
      user_name: string;
      site_id: components["schemas"]["Knowledge_KernelSiteCode"];
      role: string;
      /** Format: uuid */
      grant_id: string;
    };
    Knowledge_SubmitKnowledgeReviewRequestDto: {
      /** Format: int32 */
      expected_version_index?: null | number | string;
    };
    Knowledge_TrainingAssignmentDto: {
      id: string;
      curriculum_id: string;
      study_id: components["schemas"]["Knowledge_KernelStudyCode"];
      site_id: components["schemas"]["Knowledge_KernelSiteCode"];
      user_id: string;
      user_name: string;
      user_role: string;
      status: string;
      batch_transaction_id: null | string;
      /** Format: double */
      quiz_score: null | number | string;
      /** Format: int32 */
      time_spent_seconds: number | string;
      /** Format: date-time */
      completed_at: null | string;
      etmf_document_id: null | string;
      kernel_artifact_version_ref: null | string;
      kernel_qualification_ref: null | string;
      /** Format: date-time */
      created_at: string;
    };
    Knowledge_TrainingCurriculumDto: {
      id: string;
      study_id: components["schemas"]["Knowledge_KernelStudyCode"];
      protocol_version: string;
      /** Format: int32 */
      protocol_version_number: number | string;
      qualification_code: string;
      /** Format: double */
      passing_score: number | string;
      title: string;
      description: null | string;
      modules: components["schemas"]["Knowledge_TrainingModuleDto"][];
      quiz_questions: components["schemas"]["Knowledge_TrainingQuizQuestionDto"][];
      is_active: boolean;
      /** Format: date-time */
      created_at: string;
    };
    Knowledge_TrainingModuleDto: {
      id: string;
      title: string;
      section_ref: null | string;
      summary: string;
      key_changes: null | string[];
      /** Format: int32 */
      estimated_minutes: number | string;
    };
    Knowledge_TrainingQuizOptionDto: {
      id: string;
      label: string;
    };
    Knowledge_TrainingQuizQuestionDto: {
      id: string;
      prompt: string;
      options: components["schemas"]["Knowledge_TrainingQuizOptionDto"][];
      correct_option_id: string;
    };
    Knowledge_TransitionKnowledgeArticleRequestDto: {
      target_status: string;
      /** Format: int32 */
      expected_version_index?: null | number | string;
    };
    Knowledge_UpdateKnowledgeArticleRequestDto: {
      title?: null | string;
      category_id?: null | string;
      body_markdown?: null | string;
      body_html?: null | string;
      version_label?: null | string;
      tags?: null | string[];
      study_scope?: null | string;
      site_scope?: null | string;
      curriculum_id?: null | string;
      /** Format: int32 */
      expected_version_index?: null | number | string;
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
  KnowledgeHealthCheck: {
    parameters: {
      query?: never;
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
          "application/json": components["schemas"]["Knowledge_AnonymousTypeOfstringAndstring"];
        };
      };
    };
  };
  KnowledgeStatus: {
    parameters: {
      query?: never;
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
          "application/json": components["schemas"]["Knowledge_AnonymousTypeOfstringAndstring"];
        };
      };
    };
  };
  ResolveContextualHelp: {
    parameters: {
      query?: {
        route?: string;
        persona?: string;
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
          "application/json": components["schemas"]["Knowledge_ContextualHelpResponseDto"];
        };
      };
    };
  };
  ListKnowledgeCategories: {
    parameters: {
      query?: {
        persona?: string;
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
          "application/json": components["schemas"]["Knowledge_KnowledgeCategoryDto"][];
        };
      };
    };
  };
  CreateKnowledgeCategory: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Knowledge_CreateKnowledgeCategoryRequestDto"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_KnowledgeCategoryDto"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  ListKnowledgeArticles: {
    parameters: {
      query?: {
        status_filter?: string;
        category_id?: string;
        q?: string;
        persona?: string;
        study_id?: string;
        site_id?: string;
        study_scope?: string;
        site_scope?: string;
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
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleDto"][];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  CreateKnowledgeArticle: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Knowledge_CreateKnowledgeArticleRequestDto"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleDto"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  GetKnowledgeArticle: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        article_id: string;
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
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleDto"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  UpdateKnowledgeArticle: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        article_id: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Knowledge_UpdateKnowledgeArticleRequestDto"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleDto"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  SubmitKnowledgeArticleReview: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        article_id: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Knowledge_SubmitKnowledgeReviewRequestDto"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleDto"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  RejectKnowledgeArticle: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        article_id: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Knowledge_RejectKnowledgeArticleRequestDto"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleDto"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  ApproveKnowledgeArticle: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        article_id: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Knowledge_ApproveKnowledgeArticleRequestDto"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleDto"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  PublishKnowledgeArticle: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        article_id: string;
      };
      cookie?: never;
    };
    requestBody?: {
      content: {
        "application/json":
          | null
          | components["schemas"]["Knowledge_PublishKnowledgeArticleRequestDto"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleDto"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  TransitionKnowledgeArticle: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        article_id: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Knowledge_TransitionKnowledgeArticleRequestDto"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleDto"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  ListKnowledgeArticleVersions: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        article_id: string;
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
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleVersionDto"][];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  GetKnowledgeArticleAuditLog: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        article_id: string;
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
          "application/json": components["schemas"]["Knowledge_KnowledgeArticleAuditEntryDto"][];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  ListCurricula: {
    parameters: {
      query?: {
        study_id?: string;
        protocol_version?: string;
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
          "application/json": components["schemas"]["Knowledge_TrainingCurriculumDto"][];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  CreateCurriculum: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Knowledge_CreateTrainingCurriculumRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_TrainingCurriculumDto"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  GetCurriculum: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        curriculum_id: string;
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
          "application/json": components["schemas"]["Knowledge_TrainingCurriculumDto"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  BatchAssignCurriculum: {
    parameters: {
      query?: never;
      header?: never;
      path?: never;
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Knowledge_BatchAssignCurriculumRequest"];
      };
    };
    responses: {
      /** @description Created */
      201: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_BatchAssignmentResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  ListStudyStaff: {
    parameters: {
      query: {
        study_id: string;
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
          "application/json": components["schemas"]["Knowledge_StudyStaffGrantDto"][];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  ListAssignments: {
    parameters: {
      query?: {
        study_id?: string;
        site_id?: string;
        user_id?: string;
        status?: string;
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
          "application/json": components["schemas"]["Knowledge_TrainingAssignmentDto"][];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  GetAssignmentDetail: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        assignment_id: string;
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
          "application/json": components["schemas"]["Knowledge_TrainingAssignmentDto"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  CompleteTrainingAssignment: {
    parameters: {
      query?: never;
      header?: never;
      path: {
        assignment_id: string;
      };
      cookie?: never;
    };
    requestBody: {
      content: {
        "application/json": components["schemas"]["Knowledge_CompleteTrainingAssignmentRequest"];
      };
    };
    responses: {
      /** @description OK */
      200: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/json": components["schemas"]["Knowledge_CompleteTrainingAssignmentResponse"];
        };
      };
      /** @description Bad Request */
      400: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Unauthorized */
      401: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Not Found */
      404: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Conflict */
      409: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
      /** @description Unprocessable Entity */
      422: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
  ListArchivedDutyEndorsements: {
    parameters: {
      query?: {
        study_id?: string;
        site_id?: string;
        status?: string;
        valid_at?: string;
        known_at?: string;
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
          "application/json": components["schemas"]["Knowledge_ArchivedDutyEndorsementDto"][];
        };
      };
      /** @description Forbidden */
      403: {
        headers: {
          [name: string]: unknown;
        };
        content: {
          "application/problem+json": components["schemas"]["Knowledge_ProblemDetails"];
        };
      };
    };
  };
}
