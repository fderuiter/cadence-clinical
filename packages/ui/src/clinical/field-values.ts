export type ClinicalDateValue =
  | { readonly kind: "empty" }
  | { readonly kind: "invalid"; readonly text: string }
  | {
      readonly kind: "date";
      readonly text: string;
      readonly precision: "year" | "month" | "day";
    };

/** Parse a protocol date without timezone conversion or inventing unknown date parts. */
export function parseClinicalDate(text: string): ClinicalDateValue {
  if (!text) return { kind: "empty" };
  const match = /^(\d{4})(?:-(\d{2})(?:-(\d{2}))?)?$/.exec(text);
  if (!match || Number(match[1]) < 1) return { kind: "invalid", text };
  if (!match[2]) return { kind: "date", text, precision: "year" };
  const month = Number(match[2]);
  if (month < 1 || month > 12) return { kind: "invalid", text };
  if (!match[3]) return { kind: "date", text, precision: "month" };
  if (!isCalendarDay(Number(match[1]), month, Number(match[3]))) {
    return { kind: "invalid", text };
  }
  return { kind: "date", text, precision: "day" };
}

function isCalendarDay(year: number, month: number, day: number): boolean {
  const leapYear = year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0);
  const monthLengths = [
    31,
    leapYear ? 29 : 28,
    31,
    30,
    31,
    30,
    31,
    31,
    30,
    31,
    30,
    31,
  ];
  return day >= 1 && day <= (monthLengths[month - 1] ?? 0);
}

export const numericMissingLabels = {
  missing: "Missing",
  "not-done": "Not done",
} as const;

export type NumericAbsence = keyof typeof numericMissingLabels;

export type ClinicalNumericValue =
  | { readonly kind: "empty" | NumericAbsence }
  | { readonly kind: "invalid" | "measurement"; readonly text: string };

/** Keep the entered decimal exact, including trailing zeroes. */
export function parseClinicalNumeric(
  text: string,
  decimalPlaces: number
): ClinicalNumericValue {
  if (!text) return { kind: "empty" };
  const match = /^[+-]?(?:\d+(?:\.(\d+))?|\.(\d+))$/.exec(text);
  if (!match || (match[1] ?? match[2] ?? "").length > decimalPlaces) {
    return { kind: "invalid", text };
  }
  return { kind: "measurement", text };
}
