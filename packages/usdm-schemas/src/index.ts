// Zero-dependency TypeScript validators for CDISC USDM v3 and v4 models.
import {
  type BaseSchema,
  type InferSchema,
  isPlainObject,
  v,
} from "./validator.js";

export type { SafeParseResult, ValidationIssue } from "./validator.js";
export { UsdmValidationError } from "./validator.js";

export const CodeSchema = v.object({
  code: v.string(),
  codeSystem: v.string(),
  codeSystemVersion: v.string().nullable().optional(),
  decode: v.string(),
});
export type Code = InferSchema<typeof CodeSchema>;

export const SyntaxTemplateSchema = v.object({
  id: v.string(),
  name: v.string().nullable().optional(),
  text: v.string(),
  notes: v.array(v.string()).default([]),
});
export type SyntaxTemplate = InferSchema<typeof SyntaxTemplateSchema>;

export const EligibilityCriterionSchema = v.object({
  id: v.string(),
  name: v.string().default(""),
  criterionType: v.string().default("Inclusion"),
  identifier: v.string().nullable().optional(),
  category: v.string().nullable().optional(),
  text: v.string().nullable().optional(),
  textExpression: v.string().nullable().optional(),
  logicalExpression: v.string().nullable().optional(),
  template: SyntaxTemplateSchema.nullable().optional(),
});
export type EligibilityCriterion = InferSchema<
  typeof EligibilityCriterionSchema
>;

export const BiomedicalConceptPropertySchema = v.object({
  id: v.string(),
  name: v.string(),
  label: v.string().nullable().optional(),
  cdashVariable: v.string().nullable().optional(),
  dataType: v.string().default("text"),
  mandatory: v.boolean().default(false),
  range: v.string().nullable().optional(),
  options: v.array(v.string()).default([]),
  config: v.recordStringAny(),
  gridSpan: v.number().int().default(12),
  unit: v.string().nullable().optional(),
});
export type BiomedicalConceptProperty = InferSchema<
  typeof BiomedicalConceptPropertySchema
>;

export const BiomedicalConceptSchema = v.object({
  id: v.string(),
  name: v.string(),
  label: v.string().nullable().optional(),
  conceptCode: v.string().nullable().optional(),
  displayName: v.string().nullable().optional(),
  definition: v.string().nullable().optional(),
  cdashDomain: v.string().nullable().optional(),
  cdashVariable: v.string().nullable().optional(),
  dataType: v.string().default("text"),
  allowableUnits: v.array(v.string()).default([]),
  codelist: v.array(v.string()).default([]),
  properties: v.array(BiomedicalConceptPropertySchema).default([]),
});
export type BiomedicalConcept = InferSchema<typeof BiomedicalConceptSchema>;

export const ActivitySchema = v.object({
  id: v.string(),
  name: v.string(),
  description: v.string().nullable().optional(),
  cdashDomain: v.string().nullable().optional(),
  biomedicalConceptCode: v.string().nullable().optional(),
  biomedicalConceptIds: v.array(v.string()).default([]),
  biomedicalConcepts: v.array(BiomedicalConceptSchema).default([]),
  assignedVisitNames: v.array(v.string()).default([]),
  assignedEncounterIds: v.array(v.string()).default([]),
  definedProcedures: v.array(v.recordStringAny()).default([]),
});
export type Activity = InferSchema<typeof ActivitySchema>;

export const EncounterSchema = v.object({
  id: v.string(),
  name: v.string(),
  encounterType: v.string().default("Visit"),
  targetDay: v.number().int().nullable().optional(),
  windowLower: v.number().int().nullable().optional(),
  windowUpper: v.number().int().nullable().optional(),
  windowLowerDays: v.number().int().nullable().optional(),
  windowUpperDays: v.number().int().nullable().optional(),
  isMandatory: v.boolean().default(true),
  epochId: v.string().nullable().optional(),
  epochName: v.string().nullable().optional(),
  startDate: v.string().nullable().optional(),
  endDate: v.string().nullable().optional(),
});
export type Encounter = InferSchema<typeof EncounterSchema>;

export const StudyArmSchema = v.object({
  id: v.string(),
  name: v.string(),
  armType: v.string().default("Treatment"),
  description: v.string().nullable().optional(),
  targetSampleSize: v.number().int().nullable().optional(),
});
export type StudyArm = InferSchema<typeof StudyArmSchema>;

export const StudyEpochSchema = v.object({
  id: v.string(),
  name: v.string(),
  epochType: v.string().default("Screening"),
  sequenceNumber: v.number().int().default(1),
  sequenceIndex: v.number().int().default(1),
});
export type StudyEpoch = InferSchema<typeof StudyEpochSchema>;

export const StudyDesignSchema = v.object({
  id: v.string(),
  name: v.string(),
  designType: v.string().nullable().optional(),
  arms: v.array(StudyArmSchema).default([]),
  epochs: v.array(StudyEpochSchema).default([]),
  encounters: v.array(EncounterSchema).default([]),
  activities: v.array(ActivitySchema).default([]),
  biomedicalConcepts: v.array(BiomedicalConceptSchema).default([]),
  eligibilityCriteria: v.array(EligibilityCriterionSchema).default([]),
});
export type StudyDesign = InferSchema<typeof StudyDesignSchema>;

export const StudyVersionSchema = v.object({
  id: v.string(),
  versionTag: v.string().default("1.0"),
  status: v.string().default("DRAFT"),
  versionIndex: v.number().int().default(1),
  studyDesigns: v.array(StudyDesignSchema).default([]),
});
export type StudyVersion = InferSchema<typeof StudyVersionSchema>;

export const UsdmV4VersionStringSchema = v
  .string()
  .refine((val) => val.trim().split(".")[0] === "4", {
    message: "usdmVersion is not supported; USDM v4 Wrapper requires 4.x.",
  });

export const UsdmV4CodeSchema = v
  .object({
    id: v.string().nullable().optional(),
    code: v.string().min(1),
    codeSystem: v.string().nullable().optional(),
    codeSystemVersion: v.string().nullable().optional(),
    decode: v.string().nullable().optional(),
    instanceType: v.string().nullable().optional(),
  })
  .passthrough();
export type UsdmV4Code = InferSchema<typeof UsdmV4CodeSchema>;

export const UsdmV4AliasCodeSchema = v
  .object({
    id: v.string().nullable().optional(),
    standardCode: UsdmV4CodeSchema.nullable().optional(),
    standardCodeAliases: v.array(UsdmV4CodeSchema).optional(),
    code: v.string().nullable().optional(),
    decode: v.string().nullable().optional(),
    instanceType: v.string().nullable().optional(),
  })
  .passthrough();
export type UsdmV4AliasCode = InferSchema<typeof UsdmV4AliasCodeSchema>;

export const UsdmV4ResponseCodeSchema = v
  .object({
    id: v.string().nullable().optional(),
    name: v.string().nullable().optional(),
    label: v.string().nullable().optional(),
    isEnabled: v.boolean().nullable().optional(),
    code: v
      .union([UsdmV4CodeSchema, UsdmV4AliasCodeSchema])
      .nullable()
      .optional(),
    instanceType: v.string().nullable().optional(),
  })
  .passthrough();
export type UsdmV4ResponseCode = InferSchema<typeof UsdmV4ResponseCodeSchema>;

export const UsdmV4BiomedicalConceptPropertySchema = v
  .object({
    id: v.string().min(1),
    name: v.string().nullable().optional(),
    label: v.string().nullable().optional(),
    isRequired: v.boolean().nullable().optional(),
    isEnabled: v.boolean().nullable().optional(),
    datatype: v.string().nullable().optional(),
    responseCodes: v.array(UsdmV4ResponseCodeSchema).optional(),
    code: v
      .union([UsdmV4AliasCodeSchema, UsdmV4CodeSchema])
      .nullable()
      .optional(),
    unit: v
      .union([v.string(), UsdmV4AliasCodeSchema, UsdmV4CodeSchema])
      .nullable()
      .optional(),
    instanceType: v.string().nullable().optional(),
  })
  .passthrough();
export type UsdmV4BiomedicalConceptProperty = InferSchema<
  typeof UsdmV4BiomedicalConceptPropertySchema
>;

export const UsdmV4BiomedicalConceptSchema = v
  .object({
    id: v.string().min(1),
    name: v.string().nullable().optional(),
    label: v.string().nullable().optional(),
    reference: v.string().nullable().optional(),
    code: v
      .union([UsdmV4AliasCodeSchema, UsdmV4CodeSchema])
      .nullable()
      .optional(),
    properties: v.array(UsdmV4BiomedicalConceptPropertySchema).optional(),
    instanceType: v.string().nullable().optional(),
  })
  .passthrough();
export type UsdmV4BiomedicalConcept = InferSchema<
  typeof UsdmV4BiomedicalConceptSchema
>;

export const UsdmV4StudyTitleSchema = v
  .object({
    id: v.string().nullable().optional(),
    text: v.string(),
    type: v
      .union([UsdmV4CodeSchema, UsdmV4AliasCodeSchema, v.string()])
      .nullable()
      .optional(),
    instanceType: v.string().nullable().optional(),
  })
  .passthrough();
export type UsdmV4StudyTitle = InferSchema<typeof UsdmV4StudyTitleSchema>;

export const UsdmV4StudyDesignSchema = v
  .object({
    id: v.string().min(1),
    name: v.string().nullable().optional(),
    label: v.string().nullable().optional(),
    description: v.string().nullable().optional(),
    arms: v.array(v.recordStringAny()).optional(),
    epochs: v.array(v.recordStringAny()).optional(),
    encounters: v.array(v.recordStringAny()).optional(),
    activities: v.array(v.recordStringAny()).optional(),
    scheduleTimelines: v.array(v.recordStringAny()).optional(),
    objectives: v.array(v.recordStringAny()).optional(),
    estimands: v.array(v.recordStringAny()).optional(),
    eligibilityCriteria: v.array(v.recordStringAny()).optional(),
    analysisPopulations: v.array(v.recordStringAny()).optional(),
    studyCells: v.array(v.recordStringAny()).optional(),
    elements: v.array(v.recordStringAny()).optional(),
    studyInterventionIds: v.array(v.string()).optional(),
    instanceType: v.string().nullable().optional(),
  })
  .passthrough();
export type UsdmV4StudyDesign = InferSchema<typeof UsdmV4StudyDesignSchema>;

export const UsdmV4StudyVersionSchema = v
  .object({
    id: v.string().min(1),
    versionIdentifier: v.string().nullable().optional(),
    rationale: v.string().nullable().optional(),
    titles: v.array(UsdmV4StudyTitleSchema).optional(),
    biomedicalConcepts: v.array(UsdmV4BiomedicalConceptSchema).optional(),
    eligibilityCriterionItems: v.array(v.recordStringAny()).optional(),
    studyInterventions: v.array(v.recordStringAny()).optional(),
    studyDesigns: v
      .array(UsdmV4StudyDesignSchema)
      .min(1, "The study version must contain at least one study design."),
    instanceType: v.string().nullable().optional(),
  })
  .passthrough();
export type UsdmV4StudyVersion = InferSchema<typeof UsdmV4StudyVersionSchema>;

export const UsdmV4StudySchema = v
  .object({
    id: v.string().nullable().optional(),
    name: v.string().nullable().optional(),
    description: v.string().nullable().optional(),
    label: v.string().nullable().optional(),
    versions: v
      .array(UsdmV4StudyVersionSchema)
      .min(1, "The study must contain at least one study version."),
    documentedBy: v.array(v.recordStringAny()).optional(),
    instanceType: v.string().nullable().optional(),
  })
  .passthrough();
export type UsdmV4Study = InferSchema<typeof UsdmV4StudySchema>;

export const WrapperSchema = v
  .object({
    study: UsdmV4StudySchema,
    usdmVersion: UsdmV4VersionStringSchema,
    systemName: v.string().nullable().optional(),
    systemVersion: v.string().nullable().optional(),
  })
  .passthrough();
export type Wrapper = InferSchema<typeof WrapperSchema>;

export const USDMV3StudySchema = v.object({
  id: v.string(),
  name: v.string().default(""),
  protocolTitle: v.string().default(""),
  protocolId: v.string().nullable().optional(),
  phase: v.string().nullable().optional(),
  therapeuticArea: v.string().nullable().optional(),
  usdmVersion: v
    .string()
    .default("3.0")
    .refine((val) => val.trim().split(".")[0] === "3", {
      message:
        "USDM v3 root study payload requires usdmVersion 3.x; USDM 4.x payloads must use a Wrapper with 'study'.",
    }),
  studyVersions: v.array(StudyVersionSchema).default([]),
  studyDesigns: v.array(StudyDesignSchema).default([]),
  biomedicalConcepts: v.array(BiomedicalConceptSchema).default([]),
});
export type USDMV3Study = InferSchema<typeof USDMV3StudySchema>;

function isUsdmV4Candidate(input: unknown): boolean {
  if (!isPlainObject(input)) {
    return false;
  }
  if ("study" in input) {
    return true;
  }
  if (typeof input.usdmVersion === "string") {
    const major = input.usdmVersion.trim().split(".")[0];
    if (major !== "3") {
      return true;
    }
  }
  return false;
}

export const USDMStudySchema: BaseSchema<Wrapper | USDMV3Study> = v.custom<
  Wrapper | USDMV3Study
>((val, path) => {
  if (!isPlainObject(val)) {
    return {
      ok: false,
      issues: [
        {
          code: "custom",
          path,
          message: "The document is not a USDM Study or Wrapper object.",
        },
      ],
    };
  }
  return isUsdmV4Candidate(val)
    ? WrapperSchema._parse(val, path)
    : USDMV3StudySchema._parse(val, path);
});
export type USDMStudy = InferSchema<typeof USDMStudySchema>;

export * from "./graph-validator.js";
export * from "./epro.js";
