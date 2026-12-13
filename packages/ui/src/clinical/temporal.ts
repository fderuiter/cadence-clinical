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

const PARTIAL_ISO_DATE_PATTERN =
  /^(?<year>\d{4})(?:-(?<month>\d{2})(?:-(?<day>\d{2}))?)?$/;

export function daysInMonth(year: number, month: number): number {
  return new Date(Date.UTC(year, month, 0)).getUTCDate();
}

export function isValidIanaTimeZone(
  timeZone: string | null | undefined
): boolean {
  if (typeof timeZone !== "string") return false;
  const trimmed = timeZone.trim();
  if (trimmed.length === 0 || trimmed.length > MAX_IANA_TIMEZONE_LENGTH) {
    return false;
  }
  if (trimmed !== "UTC" && !trimmed.includes("/")) return false;
  try {
    new Intl.DateTimeFormat("en-US", { timeZone: trimmed });
    return true;
  } catch {
    return false;
  }
}

export function resolveDisplayTimeZone(preferred?: string | null): string {
  if (isValidIanaTimeZone(preferred)) return preferred!.trim();
  try {
    const resolved = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (isValidIanaTimeZone(resolved)) return resolved;
  } catch {
    // Fall through to UTC when Intl resolution is unavailable.
  }
  return "UTC";
}

export function formatUtcOffsetMinutes(offsetMinutes: number): string {
  const sign = offsetMinutes < 0 ? "-" : "+";
  const abs = Math.abs(Math.trunc(offsetMinutes));
  const hours = String(Math.floor(abs / 60)).padStart(2, "0");
  const minutes = String(abs % 60).padStart(2, "0");
  return `${sign}${hours}:${minutes}`;
}

export function isPartialIsoDate(value: string | null | undefined): boolean {
  return (
    typeof value === "string" && PARTIAL_ISO_DATE_PATTERN.test(value.trim())
  );
}

function formatUtcAnchor(
  year: number,
  month: number,
  day: number,
  locale: string,
  includeDay: boolean
): string {
  const anchor = new Date(Date.UTC(year, month - 1, day, 12, 0, 0));
  const opts: Intl.DateTimeFormatOptions = includeDay
    ? { timeZone: "UTC", year: "numeric", month: "short", day: "numeric" }
    : { timeZone: "UTC", year: "numeric", month: "short" };
  return new Intl.DateTimeFormat(locale, opts).format(anchor);
}

function formatMatchedPartialDate(
  groups: Record<string, string | undefined>,
  raw: string,
  locale: string
): string {
  const year = Number(groups.year);
  if (year < 1) return raw;
  if (!groups.month) return groups.year!;

  const month = Number(groups.month);
  if (month < 1 || month > 12) return raw;
  if (!groups.day) return formatUtcAnchor(year, month, 15, locale, false);

  const day = Number(groups.day);
  if (day < 1 || day > daysInMonth(year, month)) return raw;
  return formatUtcAnchor(year, month, day, locale, true);
}

/**
 * Formats a partial or date-only ISO-8601 string (`YYYY`, `YYYY-MM`, `YYYY-MM-DD`)
 * via lexical parsing without `new Date(iso)` UTC-midnight coercion.
 */
export function formatPartialIsoDate(
  iso: string | null | undefined,
  options?: FormatPartialIsoDateOptions
): string {
  const trimmed = typeof iso === "string" ? iso.trim() : "";
  if (!trimmed) return options?.fallback ?? "—";

  const groups = PARTIAL_ISO_DATE_PATTERN.exec(trimmed)?.groups;
  if (!groups) return trimmed;
  return formatMatchedPartialDate(groups, trimmed, options?.locale ?? "en-US");
}

function isValidOffsetMinutes(
  offsetMinutes: number | null | undefined
): offsetMinutes is number {
  return (
    typeof offsetMinutes === "number" &&
    Number.isFinite(offsetMinutes) &&
    offsetMinutes >= MIN_UTC_OFFSET_MINUTES &&
    offsetMinutes <= MAX_UTC_OFFSET_MINUTES
  );
}

function appendSourceOffsetIfNeeded(
  baseText: string,
  options?: FormatClinicalInstantOptions
): string {
  const offset = options?.sourceOffsetMinutes;
  if (!isValidOffsetMinutes(offset)) return baseText;
  if (!options?.showSourceOffset && isValidIanaTimeZone(options?.timeZone)) {
    return baseText;
  }
  return `${baseText} (source UTC${formatUtcOffsetMinutes(offset)})`;
}

function buildInstantFormatOptions(
  timeZone: string,
  includeSeconds: boolean
): Intl.DateTimeFormatOptions {
  return {
    timeZone,
    year: "numeric",
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
    ...(includeSeconds ? { second: "2-digit" } : {}),
  };
}

function formatValidInstant(
  date: Date,
  options?: FormatClinicalInstantOptions
): string {
  const timeZone = resolveDisplayTimeZone(options?.timeZone);
  const formatted = new Intl.DateTimeFormat(
    options?.locale ?? "en-US",
    buildInstantFormatOptions(timeZone, Boolean(options?.includeSeconds))
  ).format(date);

  const base =
    options?.includeTimeZone === false ? formatted : `${formatted} ${timeZone}`;
  return appendSourceOffsetIfNeeded(base, options);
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
  const trimmed = typeof iso === "string" ? iso.trim() : "";
  if (!trimmed) return fallback;

  if (isPartialIsoDate(trimmed)) {
    return formatPartialIsoDate(trimmed, { locale: options?.locale, fallback });
  }

  const date = new Date(trimmed);
  return Number.isNaN(date.getTime())
    ? trimmed
    : formatValidInstant(date, options);
}
