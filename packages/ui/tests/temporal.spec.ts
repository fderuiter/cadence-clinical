// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { createApp } from "vue";
import { toBeAccessible } from "../accessibility-matcher.js";
import {
  ClinicalTimestamp,
  formatClinicalInstant,
  formatPartialIsoDate,
  formatUtcOffsetMinutes,
  isPartialIsoDate,
  isValidIanaTimeZone,
  resolveDisplayTimeZone,
  validatePartialIsoDateTime,
} from "../src/clinical/index";

describe("packages/ui temporal utilities (WORK-NFR-713)", () => {
  it("validates IANA timezone identifiers and rejects invalid or abbreviated strings", () => {
    expect(isValidIanaTimeZone("UTC")).toBe(true);
    expect(isValidIanaTimeZone("America/New_York")).toBe(true);
    expect(isValidIanaTimeZone("Europe/Berlin")).toBe(true);
    expect(isValidIanaTimeZone("Asia/Kathmandu")).toBe(true);
    expect(isValidIanaTimeZone("Pacific/Kiritimati")).toBe(true);
    expect(isValidIanaTimeZone("EST")).toBe(false);
    expect(isValidIanaTimeZone("Mars/Olympus")).toBe(false);
    expect(isValidIanaTimeZone("")).toBe(false);
    expect(isValidIanaTimeZone(null)).toBe(false);
  });

  it("formats UTC offset minutes including non-whole-hour zones", () => {
    expect(formatUtcOffsetMinutes(0)).toBe("+00:00");
    expect(formatUtcOffsetMinutes(-300)).toBe("-05:00");
    expect(formatUtcOffsetMinutes(330)).toBe("+05:30");
    expect(formatUtcOffsetMinutes(345)).toBe("+05:45");
    expect(formatUtcOffsetMinutes(840)).toBe("+14:00");
  });

  it("formats partial ISO-8601 dates lexically without UTC-midnight drift across any TZ", () => {
    expect(isPartialIsoDate("2026")).toBe(true);
    expect(isPartialIsoDate("2026-03")).toBe(true);
    expect(isPartialIsoDate("2026-03-14")).toBe(true);
    expect(isPartialIsoDate("2026-03-14T09:30:00Z")).toBe(false);

    expect(formatPartialIsoDate("2026")).toBe("2026");
    expect(formatPartialIsoDate("2026-03")).toBe("Mar 2026");
    expect(formatPartialIsoDate("2026-03-14")).toBe("Mar 14, 2026");
    expect(formatPartialIsoDate("2024-02-29")).toBe("Feb 29, 2024");
    expect(formatPartialIsoDate("2026-01-01")).toBe("Jan 1, 2026");
    expect(formatPartialIsoDate(null)).toBe("—");
  });

  it("formats clinical instants with explicit IANA timezone and optional source offset", () => {
    const ny = formatClinicalInstant("2026-03-14T13:30:00Z", {
      timeZone: "America/New_York",
      sourceOffsetMinutes: -240,
      showSourceOffset: true,
    });
    expect(ny).toContain("Mar 14, 2026");
    expect(ny).toContain("09:30");
    expect(ny).toContain("America/New_York");
    expect(ny).toContain("source UTC-04:00");

    const utc = formatClinicalInstant("2026-03-14T13:30:00Z", {
      timeZone: "UTC",
    });
    expect(utc).toContain("UTC");

    // Partial dates routed through formatClinicalInstant stay unshifted and unpadded
    expect(
      formatClinicalInstant("2026-03", { timeZone: "America/Los_Angeles" })
    ).toBe("Mar 2026");
    expect(
      formatClinicalInstant("2026-03-14", { timeZone: "America/Los_Angeles" })
    ).toBe("Mar 14, 2026");
  });

  it("resolves display timezone cleanly", () => {
    expect(resolveDisplayTimeZone("Europe/Berlin")).toBe("Europe/Berlin");
    expect(resolveDisplayTimeZone("Invalid/Zone")).toBeTruthy();
  });

  it("validates reduced-precision ISO-8601 dates and rejects invalid calendar dates", () => {
    expect(validatePartialIsoDateTime("2026")).toEqual({
      valid: true,
      precision: "Year",
      normalizedTimeZone: null,
    });
    expect(validatePartialIsoDateTime("2026-03")).toEqual({
      valid: true,
      precision: "Month",
      normalizedTimeZone: null,
    });
    expect(validatePartialIsoDateTime("2026-03-14")).toEqual({
      valid: true,
      precision: "Day",
      normalizedTimeZone: null,
    });
    expect(validatePartialIsoDateTime("2026-03-14T09:30")).toEqual({
      valid: true,
      precision: "Minute",
      normalizedTimeZone: null,
    });
    expect(validatePartialIsoDateTime("2026-03-14T09:30:15Z")).toEqual({
      valid: true,
      precision: "Second",
      normalizedTimeZone: null,
    });

    expect(validatePartialIsoDateTime("2026-02-29").valid).toBe(false);
    expect(validatePartialIsoDateTime("2026-13").valid).toBe(false);
    expect(validatePartialIsoDateTime("not-a-date").valid).toBe(false);
  });

  it("rejects DST spring-forward gaps, disambiguates fall-back folds, and validates historical offsets", () => {
    // Spring-forward gap in America/New_York: 2026-03-08 02:30 does not exist
    const springGap = validatePartialIsoDateTime(
      "2026-03-08T02:30",
      "America/New_York"
    );
    expect(springGap.valid).toBe(false);
    if (!springGap.valid) {
      expect(springGap.message).toMatch(/spring-forward gap/i);
    }

    // Autumn fall-back fold in America/New_York: 2026-11-01 01:30 occurs twice
    const unoffsetFold = validatePartialIsoDateTime(
      "2026-11-01T01:30",
      "America/New_York"
    );
    expect(unoffsetFold.valid).toBe(false);
    if (!unoffsetFold.valid) {
      expect(unoffsetFold.message).toMatch(/ambiguous/i);
    }

    // Explicit -04:00 (EDT) and -05:00 (EST) both succeed for the fold
    expect(
      validatePartialIsoDateTime("2026-11-01T01:30-04:00", "America/New_York")
        .valid
    ).toBe(true);
    expect(
      validatePartialIsoDateTime("2026-11-01T01:30-05:00", "America/New_York")
        .valid
    ).toBe(true);

    // Wrong offset for the fold is rejected
    expect(
      validatePartialIsoDateTime("2026-11-01T01:30+00:00", "America/New_York")
        .valid
    ).toBe(false);

    // Historical IANA offset change: Europe/Moscow was UTC+04:00 in 2013, UTC+03:00 in 2015
    expect(
      validatePartialIsoDateTime("2013-06-15T12:00+04:00", "Europe/Moscow")
        .valid
    ).toBe(true);
    expect(
      validatePartialIsoDateTime("2013-06-15T12:00+03:00", "Europe/Moscow")
        .valid
    ).toBe(false);
    expect(
      validatePartialIsoDateTime("2015-06-15T12:00+03:00", "Europe/Moscow")
        .valid
    ).toBe(true);

    // Non-whole-hour IANA zones: Asia/Kathmandu (+05:45), Asia/Kolkata (+05:30)
    expect(
      validatePartialIsoDateTime("2026-06-15T12:00+05:45", "Asia/Kathmandu")
        .valid
    ).toBe(true);
    expect(
      validatePartialIsoDateTime("2026-06-15T12:00+05:30", "Asia/Kolkata").valid
    ).toBe(true);
  });
});

describe("ClinicalTimestamp primitive", () => {
  it("renders semantic <time> with explicit IANA timezone and passes WCAG 2.2 AA accessibility", async () => {
    const host = document.createElement("div");
    document.body.appendChild(host);
    const app = createApp(ClinicalTimestamp, {
      value: "2026-03-14T13:30:00Z",
      timeZone: "Europe/Berlin",
    });
    app.mount(host);

    const timeEl = host.querySelector("time");
    expect(timeEl).not.toBeNull();
    expect(timeEl?.getAttribute("datetime")).toBe("2026-03-14T13:30:00Z");
    expect(timeEl?.textContent).toContain("Europe/Berlin");

    const a11y = await toBeAccessible(host);
    expect(a11y.pass).toBe(true);

    app.unmount();
    host.remove();
  });

  it("renders distinct Occurred and Recorded timestamps in dual Event/Receipt mode and passes WCAG 2.2 AA accessibility", async () => {
    const host = document.createElement("div");
    document.body.appendChild(host);
    const app = createApp(ClinicalTimestamp, {
      occurredAt: "2026-03-14T08:00:00Z",
      occurredTimeZone: "America/New_York",
      occurredLabel: "Occurred",
      recordedAt: "2026-03-14T14:15:00Z",
      recordedTimeZone: "UTC",
      recordedLabel: "Recorded",
    });
    app.mount(host);

    expect(host.textContent).toContain("Occurred:");
    expect(host.textContent).toContain("America/New_York");
    expect(host.textContent).toContain("Recorded:");
    expect(host.textContent).toContain("UTC");

    const occurredEl = host.querySelector(
      '[data-testid="clinical-timestamp-occurred"]'
    );
    const recordedEl = host.querySelector(
      '[data-testid="clinical-timestamp-recorded"]'
    );
    expect(occurredEl?.getAttribute("datetime")).toBe("2026-03-14T08:00:00Z");
    expect(recordedEl?.getAttribute("datetime")).toBe("2026-03-14T14:15:00Z");

    const a11y = await toBeAccessible(host);
    expect(a11y.pass).toBe(true);

    app.unmount();
    host.remove();
  });
});
