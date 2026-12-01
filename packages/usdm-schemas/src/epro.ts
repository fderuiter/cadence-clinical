import {
  collectEproAnswerIssues,
  type EPROAnswers,
  type EPROSubmissionPayload,
  validateEproPayload,
  validateEproSubmission,
} from "./epro-validator.js";
import { type BaseSchema, isPlainObject, v } from "./validator.js";

export const EPROAnswersSchema: BaseSchema<EPROAnswers> = v.custom(
  (answers, path) => {
    if (!isPlainObject(answers)) {
      return {
        ok: false,
        issues: [
          {
            code: "invalid_type",
            path,
            message: "Answers payload must be an object",
          },
        ],
      };
    }

    const answerIssues = collectEproAnswerIssues(answers);
    if (answerIssues.length > 0) {
      return {
        ok: false,
        issues: answerIssues.map((issue) => ({
          code: "custom",
          path: issue.path ? [...path, ...issue.path] : [...path],
          message: issue.message,
        })),
      };
    }

    return { ok: true, value: { ...answers } };
  }
);

export const EPROSubmissionSchema: BaseSchema<EPROSubmissionPayload> = v.object(
  {
    subject_id: v
      .string("subject_id is required")
      .min(1, "subject_id is required"),
    diary_id: v.string("diary_id is required").min(1, "diary_id is required"),
    assignment_id: v
      .string("assignment_id must be a string or null")
      .nullable()
      .optional(),
    version_index: v
      .number("version_index must be an integer")
      .int("version_index must be an integer")
      .optional()
      .default(1),
    device_timestamp: v.string("device_timestamp must be a string").optional(),
    answers: EPROAnswersSchema,
  }
);

export type { EPROAnswers, EPROSubmissionPayload };
export { validateEproPayload, validateEproSubmission };
