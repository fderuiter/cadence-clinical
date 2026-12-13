/**
 * Zero-dependency clinical temporal formatting utilities built exclusively on
 * native `Intl.DateTimeFormat` (WORK-NFR-713 / ALCOA+ temporal integrity).
 */

export type PartialIsoDatePrecision = "Year" | "Month" | "Day";

export interface FormatPartialIsoDateOptions {
  locale?: string;
  fallback?: string;
}

export interface FormatClinicalInstantOptions {
  /** Preferred IANA timezone identifier (e.g. `America/New_York`, `UTC`). */
  timeZone?: string | null;
  /** Original UTC offset in minutes captured at write time (e.g. `-300` for `-05:00`). */
  sourceOffsetMinutes?: number | null;
  /** BCP-47 locale tag (defaults to `"en-US"`). */
  locale?: string;
  /** Include seconds in formatted instant (defaults to `false`). */
  includeSeconds?: boolean;
  /** Append explicit IANA timezone label (defaults to `true`). */
  includeTimeZone?: boolean;
  /** Append `(source UTC±HH:MM)` annotation when `sourceOffsetMinutes` is provided. */
  showSourceOffset?: boolean;
  /** Placeholder when input is null/empty (defaults to `"—"`). */
  fallback?: string;
}

export const MIN_UTC_OFFSET_MINUTES = -840;
export const MAX_UTC_OFFSET_MINUTES = 840;
export const MAX_IANA_TIMEZONE_LENGTH = 64;

const PARTIAL_ISO_DATE_PATTERN = /^(\d{4})(?:-(\d{2})(?:-(\d{2}))?)?$/;
const trim = (v: unknown): string => (typeof v === "string" ? v.trim() : "");
const dtf = (locale: string, opts: Intl.DateTimeFormatOptions) =>
  new Intl.DateTimeFormat(locale, opts);

export const daysInMonth = (year: number, month: number): number =>
  new Date(Date.UTC(year, month, 0)).getUTCDate();

export function isValidIanaTimeZone(
  timeZone: string | null | undefined
): boolean {
  const tz = trim(timeZone);
  if (
    !tz ||
    tz.length > MAX_IANA_TIMEZONE_LENGTH ||
    (tz !== "UTC" && !tz.includes("/"))
  ) {
    return false;
  }
  try {
    dtf("en-US", { timeZone: tz });
    return true;
  } catch {
    return false;
  }
}

export function resolveDisplayTimeZone(preferred?: string | null): string {
  if (isValidIanaTimeZone(preferred)) return trim(preferred);
  try {
    const tz = dtf("en-US", {}).resolvedOptions().timeZone;
    if (isValidIanaTimeZone(tz)) return tz;
  } catch {
    // Fall back to UTC when Intl resolution is unavailable.
  }
  return "UTC";
}

export function formatUtcOffsetMinutes(offsetMinutes: number): string {
  const abs = Math.abs(Math.trunc(offsetMinutes));
  return `${offsetMinutes < 0 ? "-" : "+"}${String(Math.floor(abs / 60)).padStart(2, "0")}:${String(abs % 60).padStart(2, "0")}`;
}

export const isPartialIsoDate = (value: string | null | undefined): boolean =>
  PARTIAL_ISO_DATE_PATTERN.test(trim(value));

function formatMatchedPartial(
  m: RegExpExecArray,
  raw: string,
  locale: string
): string {
  const year = +m[1];
  if (year < 1) return raw;
  if (!m[2]) return m[1];
  const month = +m[2];
  if (month < 1 || month > 12) return raw;
  const day = m[3] ? +m[3] : 15;
  if (m[3] && (day < 1 || day > daysInMonth(year, month))) return raw;
  return dtf(locale, {
    timeZone: "UTC",
    year: "numeric",
    month: "short",
    ...(m[3] ? { day: "numeric" } : {}),
  }).format(new Date(Date.UTC(year, month - 1, day, 12)));
}

/**
 * Formats a partial or date-only ISO-8601 string (`YYYY`, `YYYY-MM`, `YYYY-MM-DD`)
 * via lexical parsing without `new Date(iso)` UTC-midnight coercion.
 */
export function formatPartialIsoDate(
  iso: string | null | undefined,
  options?: FormatPartialIsoDateOptions
): string {
  const raw = trim(iso);
  if (!raw) return options?.fallback ?? "—";
  const m = PARTIAL_ISO_DATE_PATTERN.exec(raw);
  return m ? formatMatchedPartial(m, raw, options?.locale ?? "en-US") : raw;
}

function appendOffset(
  base: string,
  options?: FormatClinicalInstantOptions
): string {
  const off = options?.sourceOffsetMinutes;
  const valid =
    typeof off === "number" &&
    Number.isFinite(off) &&
    off >= MIN_UTC_OFFSET_MINUTES &&
    off <= MAX_UTC_OFFSET_MINUTES;
  if (!valid) return base;
  if (!options?.showSourceOffset && isValidIanaTimeZone(options?.timeZone)) {
    return base;
  }
  return `${base} (source UTC${formatUtcOffsetMinutes(off)})`;
}

function formatInstantDate(
  date: Date,
  options?: FormatClinicalInstantOptions
): string {
  const timeZone = resolveDisplayTimeZone(options?.timeZone);
  const formatted = dtf(options?.locale ?? "en-US", {
    timeZone,
    year: "numeric",
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
    ...(options?.includeSeconds ? { second: "2-digit" } : {}),
  }).format(date);
  const base =
    options?.includeTimeZone === false ? formatted : `${formatted} ${timeZone}`;
  return appendOffset(base, options);
}

/**
 * Formats an ISO-8601 clinical timestamp with an explicit IANA timezone label.
 * Date-only/partial strings (`YYYY`, `YYYY-MM`, `YYYY-MM-DD`) are routed to
 * `formatPartialIsoDate` so they never undergo UTC-midnight drift.
 */
export function formatClinicalInstant(
  iso: string | null | undefined,
  options?: FormatClinicalInstantOptions
): string {
  const fallback = options?.fallback ?? "—";
  const raw = trim(iso);
  if (!raw) return fallback;
  if (PARTIAL_ISO_DATE_PATTERN.test(raw)) {
    return formatPartialIsoDate(raw, { locale: options?.locale, fallback });
  }
  const date = new Date(raw);
  return Number.isNaN(date.getTime()) ? raw : formatInstantDate(date, options);
}
