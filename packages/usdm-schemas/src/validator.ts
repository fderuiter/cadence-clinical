export interface ValidationIssue {
  code: string;
  path: PropertyKey[];
  message: string;
}

export class UsdmValidationError extends Error {
  readonly issues: ValidationIssue[];

  constructor(issues: ValidationIssue[]) {
    super(
      issues
        .map((issue) => {
          const prefix =
            issue.path.length > 0
              ? `${issue.path.map(String).join(".")}: `
              : "";
          return `${prefix}${issue.message}`;
        })
        .join("; ") || "Validation failed"
    );
    this.name = "UsdmValidationError";
    this.issues = issues;
  }

  get errors(): ValidationIssue[] {
    return this.issues;
  }
}

export type SafeParseResult<T> =
  { success: true; data: T } | { success: false; error: UsdmValidationError };

type InternalParseResult<T> =
  { ok: true; value: T } | { ok: false; issues: ValidationIssue[] };

function cloneDefaultValue<T>(value: T): T {
  if (Array.isArray(value)) {
    return value.map((item) => cloneDefaultValue(item)) as unknown as T;
  }
  if (value !== null && typeof value === "object") {
    const copy: Record<string, unknown> = {};
    for (const [key, item] of Object.entries(
      value as Record<string, unknown>
    )) {
      copy[key] = cloneDefaultValue(item);
    }
    return copy as T;
  }
  return value;
}

function describeType(input: unknown): string {
  if (input === null) return "null";
  if (Array.isArray(input)) return "array";
  return typeof input;
}

export function isPlainObject(
  input: unknown
): input is Record<string, unknown> {
  return input !== null && typeof input === "object" && !Array.isArray(input);
}

export abstract class BaseSchema<TOutput> {
  declare readonly _output: TOutput;

  abstract _parse(
    input: unknown,
    path: PropertyKey[]
  ): InternalParseResult<TOutput>;

  safeParse(input: unknown): SafeParseResult<TOutput> {
    const result = this._parse(input, []);
    if (result.ok) {
      return { success: true, data: result.value };
    }
    return {
      success: false,
      error: new UsdmValidationError(result.issues),
    };
  }

  parse(input: unknown): TOutput {
    const result = this.safeParse(input);
    if (!result.success) {
      throw result.error;
    }
    return result.data;
  }

  nullable(): BaseSchema<TOutput | null> {
    return new NullableSchema(this);
  }

  optional(): BaseSchema<TOutput | undefined> {
    return new OptionalSchema(this);
  }

  default<TDefault extends Exclude<TOutput, undefined>>(
    defaultValue: TDefault
  ): BaseSchema<Exclude<TOutput, undefined>> {
    return new DefaultSchema(this, defaultValue);
  }

  refine(
    predicate: (value: TOutput) => boolean,
    options: string | { message: string }
  ): BaseSchema<TOutput> {
    const message = typeof options === "string" ? options : options.message;
    return new RefineSchema(this, predicate, message);
  }
}

export type InferSchema<TSchema extends BaseSchema<any>> = TSchema["_output"];

class NullableSchema<T> extends BaseSchema<T | null> {
  constructor(private readonly inner: BaseSchema<T>) {
    super();
  }

  _parse(input: unknown, path: PropertyKey[]): InternalParseResult<T | null> {
    if (input === null) {
      return { ok: true, value: null };
    }
    return this.inner._parse(input, path);
  }
}

class OptionalSchema<T> extends BaseSchema<T | undefined> {
  constructor(private readonly inner: BaseSchema<T>) {
    super();
  }

  _parse(
    input: unknown,
    path: PropertyKey[]
  ): InternalParseResult<T | undefined> {
    if (input === undefined) {
      return { ok: true, value: undefined };
    }
    return this.inner._parse(input, path);
  }
}

class DefaultSchema<T> extends BaseSchema<Exclude<T, undefined>> {
  constructor(
    private readonly inner: BaseSchema<T>,
    private readonly defaultValue: Exclude<T, undefined>
  ) {
    super();
  }

  _parse(
    input: unknown,
    path: PropertyKey[]
  ): InternalParseResult<Exclude<T, undefined>> {
    if (input === undefined) {
      return { ok: true, value: cloneDefaultValue(this.defaultValue) };
    }
    const parsed = this.inner._parse(input, path);
    if (!parsed.ok) {
      return parsed;
    }
    if (parsed.value === undefined) {
      return { ok: true, value: cloneDefaultValue(this.defaultValue) };
    }
    return { ok: true, value: parsed.value as Exclude<T, undefined> };
  }
}

class RefineSchema<T> extends BaseSchema<T> {
  constructor(
    private readonly inner: BaseSchema<T>,
    private readonly predicate: (value: T) => boolean,
    private readonly message: string
  ) {
    super();
  }

  _parse(input: unknown, path: PropertyKey[]): InternalParseResult<T> {
    const base = this.inner._parse(input, path);
    if (!base.ok) {
      return base;
    }
    if (!this.predicate(base.value)) {
      return {
        ok: false,
        issues: [{ code: "custom", path, message: this.message }],
      };
    }
    return base;
  }
}

export class StringSchema extends BaseSchema<string> {
  constructor(
    private readonly invalidTypeMessage?: string,
    private readonly minCheck?: { length: number; message: string }
  ) {
    super();
  }

  min(length: number, message?: string): StringSchema {
    return new StringSchema(this.invalidTypeMessage, {
      length,
      message:
        message ?? `String must contain at least ${length} character(s).`,
    });
  }

  _parse(input: unknown, path: PropertyKey[]): InternalParseResult<string> {
    if (typeof input !== "string") {
      return {
        ok: false,
        issues: [
          {
            code: "invalid_type",
            path,
            message:
              this.invalidTypeMessage ??
              `Expected string, received ${describeType(input)}`,
          },
        ],
      };
    }
    if (this.minCheck && input.length < this.minCheck.length) {
      return {
        ok: false,
        issues: [
          {
            code: "too_small",
            path,
            message: this.minCheck.message,
          },
        ],
      };
    }
    return { ok: true, value: input };
  }
}

export class BooleanSchema extends BaseSchema<boolean> {
  _parse(input: unknown, path: PropertyKey[]): InternalParseResult<boolean> {
    if (typeof input !== "boolean") {
      return {
        ok: false,
        issues: [
          {
            code: "invalid_type",
            path,
            message: `Expected boolean, received ${describeType(input)}`,
          },
        ],
      };
    }
    return { ok: true, value: input };
  }
}

export class NumberSchema extends BaseSchema<number> {
  constructor(
    private readonly invalidTypeMessage?: string,
    private readonly intMessage?: string
  ) {
    super();
  }

  int(message = "Expected integer, received float"): NumberSchema {
    return new NumberSchema(this.invalidTypeMessage, message);
  }

  _parse(input: unknown, path: PropertyKey[]): InternalParseResult<number> {
    if (
      typeof input !== "number" ||
      Number.isNaN(input) ||
      !Number.isFinite(input)
    ) {
      return {
        ok: false,
        issues: [
          {
            code: "invalid_type",
            path,
            message:
              this.invalidTypeMessage ??
              `Expected number, received ${describeType(input)}`,
          },
        ],
      };
    }
    if (this.intMessage !== undefined && !Number.isInteger(input)) {
      return {
        ok: false,
        issues: [
          {
            code: "invalid_type",
            path,
            message: this.intMessage,
          },
        ],
      };
    }
    return { ok: true, value: input };
  }
}

export class AnySchema extends BaseSchema<any> {
  _parse(input: unknown): InternalParseResult<any> {
    return { ok: true, value: input };
  }
}

export class ArraySchema<TItem> extends BaseSchema<TItem[]> {
  constructor(
    private readonly itemSchema: BaseSchema<TItem>,
    private readonly minCheck?: { length: number; message: string }
  ) {
    super();
  }

  min(length: number, message?: string): ArraySchema<TItem> {
    return new ArraySchema(this.itemSchema, {
      length,
      message: message ?? `Array must contain at least ${length} element(s).`,
    });
  }

  _parse(input: unknown, path: PropertyKey[]): InternalParseResult<TItem[]> {
    if (!Array.isArray(input)) {
      return {
        ok: false,
        issues: [
          {
            code: "invalid_type",
            path,
            message: `Expected array, received ${describeType(input)}`,
          },
        ],
      };
    }

    const issues: ValidationIssue[] = [];
    if (this.minCheck && input.length < this.minCheck.length) {
      issues.push({
        code: "too_small",
        path,
        message: this.minCheck.message,
      });
    }

    const parsedItems: TItem[] = [];
    for (let index = 0; index < input.length; index++) {
      const itemResult = this.itemSchema._parse(input[index], [...path, index]);
      if (itemResult.ok) {
        parsedItems.push(itemResult.value);
      } else {
        issues.push(...itemResult.issues);
      }
    }

    if (issues.length > 0) {
      return { ok: false, issues };
    }
    return { ok: true, value: parsedItems };
  }
}

export class RecordStringAnySchema extends BaseSchema<Record<string, any>> {
  constructor(private readonly invalidTypeMessage?: string) {
    super();
  }

  _parse(
    input: unknown,
    path: PropertyKey[]
  ): InternalParseResult<Record<string, any>> {
    if (!isPlainObject(input)) {
      return {
        ok: false,
        issues: [
          {
            code: "invalid_type",
            path,
            message:
              this.invalidTypeMessage ??
              `Expected object, received ${describeType(input)}`,
          },
        ],
      };
    }
    return { ok: true, value: { ...input } };
  }
}

type OptionalShapeKeys<S extends Record<string, BaseSchema<any>>> = {
  [K in keyof S]: undefined extends InferSchema<S[K]> ? K : never;
}[keyof S];

type RequiredShapeKeys<S extends Record<string, BaseSchema<any>>> = Exclude<
  keyof S,
  OptionalShapeKeys<S>
>;

type Simplify<T> = { [K in keyof T]: T[K] } & {};

export type InferObjectShape<S extends Record<string, BaseSchema<any>>> =
  Simplify<
    { [K in RequiredShapeKeys<S>]: InferSchema<S[K]> } & {
      [K in OptionalShapeKeys<S>]?: InferSchema<S[K]>;
    }
  >;

const UNSAFE_OBJECT_KEYS = new Set(["__proto__", "constructor", "prototype"]);

export class ObjectSchema<
  TShape extends Record<string, BaseSchema<any>>,
  TOutput = InferObjectShape<TShape>,
> extends BaseSchema<TOutput> {
  constructor(
    private readonly shape: TShape,
    private readonly passthroughUnknownKeys = false
  ) {
    super();
  }

  passthrough(): ObjectSchema<
    TShape,
    Simplify<InferObjectShape<TShape> & Record<string, unknown>>
  > {
    return new ObjectSchema(this.shape, true);
  }

  _parse(input: unknown, path: PropertyKey[]): InternalParseResult<TOutput> {
    if (!isPlainObject(input)) {
      return {
        ok: false,
        issues: [
          {
            code: "invalid_type",
            path,
            message: `Expected object, received ${describeType(input)}`,
          },
        ],
      };
    }

    const output: Record<string, unknown> = {};
    const issues: ValidationIssue[] = [];

    for (const key of Object.keys(this.shape)) {
      const propSchema = this.shape[key];
      const hasOwn = Object.prototype.hasOwnProperty.call(input, key);
      const rawVal = hasOwn ? input[key] : undefined;
      const propResult = propSchema._parse(rawVal, [...path, key]);
      if (propResult.ok) {
        if (propResult.value !== undefined || hasOwn) {
          output[key] = propResult.value;
        }
      } else {
        issues.push(...propResult.issues);
      }
    }

    if (issues.length > 0) {
      return { ok: false, issues };
    }

    if (this.passthroughUnknownKeys) {
      for (const key of Object.keys(input)) {
        if (
          !Object.prototype.hasOwnProperty.call(this.shape, key) &&
          !UNSAFE_OBJECT_KEYS.has(key)
        ) {
          output[key] = input[key];
        }
      }
    }

    return { ok: true, value: output as TOutput };
  }
}

class UnionSchema<
  TOptions extends readonly BaseSchema<any>[],
> extends BaseSchema<InferSchema<TOptions[number]>> {
  constructor(private readonly options: TOptions) {
    super();
  }

  _parse(
    input: unknown,
    path: PropertyKey[]
  ): InternalParseResult<InferSchema<TOptions[number]>> {
    for (const option of this.options) {
      const parsed = option._parse(input, path);
      if (parsed.ok) {
        return parsed;
      }
    }
    return {
      ok: false,
      issues: [
        {
          code: "invalid_union",
          path,
          message: "Invalid input",
        },
      ],
    };
  }
}

class CustomSchema<TOutput> extends BaseSchema<TOutput> {
  constructor(
    private readonly parser: (
      input: unknown,
      path: PropertyKey[]
    ) => InternalParseResult<TOutput>
  ) {
    super();
  }

  _parse(input: unknown, path: PropertyKey[]): InternalParseResult<TOutput> {
    return this.parser(input, path);
  }
}

export const v = {
  string: (invalidTypeMessage?: string) => new StringSchema(invalidTypeMessage),
  boolean: () => new BooleanSchema(),
  number: (invalidTypeMessage?: string) => new NumberSchema(invalidTypeMessage),
  any: () => new AnySchema(),
  array: <TItem>(itemSchema: BaseSchema<TItem>) => new ArraySchema(itemSchema),
  recordStringAny: (invalidTypeMessage?: string) =>
    new RecordStringAnySchema(invalidTypeMessage),
  object: <TShape extends Record<string, BaseSchema<any>>>(shape: TShape) =>
    new ObjectSchema(shape),
  union: <TOptions extends readonly [BaseSchema<any>, ...BaseSchema<any>[]]>(
    options: TOptions
  ) => new UnionSchema(options),
  custom: <TOutput>(
    parser: (
      input: unknown,
      path: PropertyKey[]
    ) => InternalParseResult<TOutput>
  ): BaseSchema<TOutput> => new CustomSchema(parser),
};
