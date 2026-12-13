/**
 * ISO-8601 reduced-precision date/time and IANA DST validation helpers.
 * Mirrors Kernel `DateTimeValue` / `TemporalValidator` rules without
 * third-party date/timezone dependencies.
 */

import {
  MAX_UTC_OFFSET_MINUTES,
  MIN_UTC_OFFSET_MINUTES,
  daysInMonth,
  formatUtcOffsetMinutes,
  isValidIanaTimeZone,
  type PartialIsoDatePrecision,
} from "./temporal.js";

export type IsoDateTimePrecision =
  PartialIsoDatePrecision | "Minute" | "Second";

export type TemporalValidationResult =
  | {
      valid: true;
      precision: IsoDateTimePrecision;
      normalizedTimeZone: string | null;
    }
  | { valid: false; message: string };

const ISO_STRICT_PATTERN =
  /^(?<year>\d{4})(?:-(?<month>\d{2})(?:-(?<day>\d{2})(?:T(?<hour>\d{2}):(?<minute>\d{2})(?::(?<second>\d{2}))?(?:(?<zulu>Z)|(?<offsetSign>[+-])(?<offsetHour>\d{2}):(?<offsetMinute>\d{2}))?)?)?)?$/;

interface WallClockParts {
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
  second: number;
}

const PROBE_DELTAS_MS = [
  -24 * 3600_000,
  -2 * 3600_000,
  0,
  2 * 3600_000,
  24 * 3600_000,
];

function readWallPartsInZone(utcMs: number, timeZone: string): WallClockParts {
  const parts = new Intl.DateTimeFormat("en-US", {
    timeZone,
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
    hourCycle: "h23",
  }).formatToParts(new Date(utcMs));

  const map: Record<string, number> = {};
  for (const part of parts) {
    if (part.type !== "literal") map[part.type] = Number(part.value);
  }
  return {
    year: map.year ?? 0,
    month: map.month ?? 0,
    day: map.day ?? 0,
    hour: (map.hour ?? 0) % 24,
    minute: map.minute ?? 0,
    second: map.second ?? 0,
  };
}

function toUtcMs(p: WallClockParts): number {
  return Date.UTC(p.year, p.month - 1, p.day, p.hour, p.minute, p.second);
}

function getZoneOffsetMinutesAtUtc(utcMs: number, timeZone: string): number {
  const wallAsUtcMs = toUtcMs(readWallPartsInZone(utcMs, timeZone));
  return Math.round((wallAsUtcMs - utcMs) / 60_000);
}

function sameWallParts(a: WallClockParts, b: WallClockParts): boolean {
  return (
    a.year === b.year &&
    a.month === b.month &&
    a.day === b.day &&
    a.hour === b.hour &&
    a.minute === b.minute &&
    a.second === b.second
  );
}

function resolveValidOffsetsForWallTime(
  wall: WallClockParts,
  timeZone: string
): number[] {
  const wallUtcMs = toUtcMs(wall);
  const candidateOffsets = new Set<number>();
  for (const delta of PROBE_DELTAS_MS) {
    candidateOffsets.add(
      getZoneOffsetMinutesAtUtc(wallUtcMs + delta, timeZone)
    );
  }

  const validOffsets: number[] = [];
  for (const offsetMinutes of candidateOffsets) {
    const candidateUtcMs = wallUtcMs - offsetMinutes * 60_000;
    if (sameWallParts(readWallPartsInZone(candidateUtcMs, timeZone), wall)) {
      validOffsets.push(offsetMinutes);
    }
  }
  return validOffsets.sort((a, b) => a - b);
}

function parseExplicitOffsetMinutes(
  groups: Record<string, string | undefined>,
  trimmed: string
): { ok: true; minutes: number | null } | { ok: false; message: string } {
  if (groups.zulu) return { ok: true, minutes: 0 };
  if (!groups.offsetSign) return { ok: true, minutes: null };

  const offsetHour = Number(groups.offsetHour);
  const offsetMinute = Number(groups.offsetMinute);
  if (offsetHour > 14 || offsetMinute > 59) {
    return {
      ok: false,
      message: `"${trimmed}" has an out-of-range UTC offset.`,
    };
  }
  const total = offsetHour * 60 + offsetMinute;
  const minutes = groups.offsetSign === "-" ? -total : total;
  if (minutes < MIN_UTC_OFFSET_MINUTES || minutes > MAX_UTC_OFFSET_MINUTES) {
    return {
      ok: false,
      message: `"${trimmed}" has a UTC offset outside [-14:00, +14:00].`,
    };
  }
  return { ok: true, minutes };
}

function validateZoneWallClock(
  wall: WallClockParts,
  wallLabel: string,
  timeZone: string,
  explicitOffsetMinutes: number | null
): string | null {
  const validOffsets = resolveValidOffsetsForWallTime(wall, timeZone);

  if (validOffsets.length === 0) {
    return `Local time '${wallLabel}' does not exist in IANA time zone '${timeZone}' because it falls inside a daylight-saving spring-forward gap.`;
  }
  if (validOffsets.length > 1) {
    const choices = validOffsets.map(formatUtcOffsetMinutes).join(" or ");
    if (explicitOffsetMinutes === null) {
      return `Local time '${wallLabel}' is ambiguous in IANA time zone '${timeZone}' (daylight-saving fall-back fold); specify an explicit UTC offset (${choices}).`;
    }
    if (!validOffsets.includes(explicitOffsetMinutes)) {
      return `UTC offset ${formatUtcOffsetMinutes(explicitOffsetMinutes)} is not valid for ambiguous local time '${wallLabel}' in IANA time zone '${timeZone}' (expected ${choices}).`;
    }
    return null;
  }
  if (
    explicitOffsetMinutes !== null &&
    explicitOffsetMinutes !== validOffsets[0]
  ) {
    return `UTC offset ${formatUtcOffsetMinutes(explicitOffsetMinutes)} does not match IANA time zone '${timeZone}' (expected ${formatUtcOffsetMinutes(validOffsets[0])}) for local time '${wallLabel}'.`;
  }
  return null;
}

function validateDatePortion(
  groups: Record<string, string | undefined>,
  trimmed: string
):
  | {
      ok: true;
      year: number;
      month?: number;
      day?: number;
      precision?: PartialIsoDatePrecision;
    }
  | { ok: false; message: string } {
  const year = Number(groups.year);
  if (year < 1)
    return { ok: false, message: `"${trimmed}" has an invalid year.` };
  if (!groups.month) return { ok: true, year, precision: "Year" };

  const month = Number(groups.month);
  if (month < 1 || month > 12) {
    return { ok: false, message: `"${trimmed}" has an invalid month.` };
  }
  if (!groups.day) return { ok: true, year, month, precision: "Month" };

  const day = Number(groups.day);
  if (day < 1 || day > daysInMonth(year, month)) {
    return { ok: false, message: `"${trimmed}" has an invalid calendar day.` };
  }
  if (!groups.hour) return { ok: true, year, month, day, precision: "Day" };
  return { ok: true, year, month, day };
}

function validateTimePortion(
  groups: Record<string, string | undefined>,
  trimmed: string,
  year: number,
  month: number,
  day: number,
  normalizedTimeZone: string | null
): TemporalValidationResult {
  const hour = Number(groups.hour);
  const minute = Number(groups.minute);
  const hasSecond = Boolean(groups.second);
  const second = hasSecond ? Number(groups.second) : 0;

  if (hour > 23 || minute > 59 || second > 59) {
    return {
      valid: false,
      message: `"${trimmed}" has an invalid time component.`,
    };
  }

  const parsedOffset = parseExplicitOffsetMinutes(groups, trimmed);
  if (!parsedOffset.ok) return { valid: false, message: parsedOffset.message };

  if (normalizedTimeZone) {
    const wallLabel = `${groups.year}-${groups.month}-${groups.day}T${groups.hour}:${groups.minute}:${String(second).padStart(2, "0")}`;
    const zoneError = validateZoneWallClock(
      { year, month, day, hour, minute, second },
      wallLabel,
      normalizedTimeZone,
      parsedOffset.minutes
    );
    if (zoneError) return { valid: false, message: zoneError };
  }

  return {
    valid: true,
    precision: hasSecond ? "Second" : "Minute",
    normalizedTimeZone,
  };
}

/**
 * Validates an ISO-8601 reduced-precision date or date-time string against
 * Kernel `DateTimeValue` / `TemporalValidator` rules, including calendar bounds,
 * IANA timezone validity, DST spring-forward gaps, fall-back folds, and historical
 * offset agreement.
 */
export function validatePartialIsoDateTime(
  input: string,
  timeZone?: string | null
): TemporalValidationResult {
  const trimmed = typeof input === "string" ? input.trim() : "";
  if (!trimmed) return { valid: false, message: "Temporal value is required." };

  const normalizedTimeZone =
    typeof timeZone === "string" && timeZone.trim().length > 0
      ? timeZone.trim()
      : null;

  if (normalizedTimeZone && !isValidIanaTimeZone(normalizedTimeZone)) {
    return {
      valid: false,
      message: `Time zone '${normalizedTimeZone}' is not a recognized IANA time zone identifier.`,
    };
  }

  const match = ISO_STRICT_PATTERN.exec(trimmed);
  if (!match?.groups) {
    return {
      valid: false,
      message: `"${trimmed}" is not an ISO 8601 date or time: use YYYY, YYYY-MM, YYYY-MM-DD, YYYY-MM-DDThh:mm or YYYY-MM-DDThh:mm:ss, optionally with Z or an offset.`,
    };
  }

  const datePart = validateDatePortion(match.groups, trimmed);
  if (!datePart.ok) return { valid: false, message: datePart.message };
  if (datePart.precision) {
    return { valid: true, precision: datePart.precision, normalizedTimeZone };
  }

  return validateTimePortion(
    match.groups,
    trimmed,
    datePart.year,
    datePart.month!,
    datePart.day!,
    normalizedTimeZone
  );
}
