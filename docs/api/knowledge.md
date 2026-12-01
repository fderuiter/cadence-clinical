# knowledge API

Generated from `docs/openapi/knowledge_openapi.json` by `pnpm cadence generate-api-docs`. Don't edit this file by hand.

| Method | Path | Operation | Summary |
| ------ | ---- | --------- | ------- |
| `GET` | `/api/v1/knowledge/articles` | ListKnowledgeArticles |  |
| `POST` | `/api/v1/knowledge/articles` | CreateKnowledgeArticle |  |
| `GET` | `/api/v1/knowledge/articles/{article_id}` | GetKnowledgeArticle |  |
| `PUT` | `/api/v1/knowledge/articles/{article_id}` | UpdateKnowledgeArticle |  |
| `POST` | `/api/v1/knowledge/articles/{article_id}/approve` | ApproveKnowledgeArticle |  |
| `GET` | `/api/v1/knowledge/articles/{article_id}/audit-log` | GetKnowledgeArticleAuditLog |  |
| `POST` | `/api/v1/knowledge/articles/{article_id}/publish` | PublishKnowledgeArticle |  |
| `POST` | `/api/v1/knowledge/articles/{article_id}/reject` | RejectKnowledgeArticle |  |
| `POST` | `/api/v1/knowledge/articles/{article_id}/submit-review` | SubmitKnowledgeArticleReview |  |
| `POST` | `/api/v1/knowledge/articles/{article_id}/transition` | TransitionKnowledgeArticle |  |
| `GET` | `/api/v1/knowledge/articles/{article_id}/versions` | ListKnowledgeArticleVersions |  |
| `GET` | `/api/v1/knowledge/categories` | ListKnowledgeCategories |  |
| `POST` | `/api/v1/knowledge/categories` | CreateKnowledgeCategory |  |
| `GET` | `/api/v1/knowledge/contextual-help` | ResolveContextualHelp |  |
| `GET` | `/api/v1/knowledge/status` | KnowledgeStatus | Returns Knowledge base operational status. |
| `GET` | `/api/v1/training/archived-duty-endorsements` | ListArchivedDutyEndorsements |  |
| `GET` | `/api/v1/training/assignments` | ListAssignments |  |
| `GET` | `/api/v1/training/assignments/{assignment_id}` | GetAssignmentDetail |  |
| `POST` | `/api/v1/training/assignments/{assignment_id}/complete` | CompleteTrainingAssignment |  |
| `GET` | `/api/v1/training/curricula` | ListCurricula |  |
| `POST` | `/api/v1/training/curricula` | CreateCurriculum |  |
| `POST` | `/api/v1/training/curricula/batch-assign` | BatchAssignCurriculum |  |
| `GET` | `/api/v1/training/curricula/{curriculum_id}` | GetCurriculum |  |
| `GET` | `/api/v1/training/study-staff` | ListStudyStaff |  |
| `GET` | `/healthz` | KnowledgeHealthCheck | Knowledge base and study training health probe. |
