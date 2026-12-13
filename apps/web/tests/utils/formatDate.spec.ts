import { describe, expect, it } from "vitest";
import { formatDate } from "../../src/utils/formatDate";

describe("formatDate (WORK-NFR-713)", () => {
  it("returns N/A for null, undefined, or blank input", () => {
    expect(formatDate(null)).toBe("N/A");
    expect(formatDate(undefined)).toBe("N/A");
    expect(formatDate("   ")).toBe("N/A");
  });

  it("preserves partial and date-only ISO-8601 strings without off-by-one-day drift", () => {
    expect(formatDate("2026")).toBe("2026");
    expect(formatDate("2026-03")).toBe("Mar 2026");
    expect(formatDate("2026-03-14")).toBe("Mar 14, 2026");
    expect(formatDate("2026-01-01")).toBe("Jan 1, 2026");
  });

  it("formats full UTC instants with an explicit IANA timezone label", () => {
    const rendered = formatDate("2026-03-14T13:30:00Z", {
      timeZone: "America/New_York",
    });
    expect(rendered).toContain("Mar 14, 2026");
    expect(rendered).toContain("America/New_York");

    const defaultZone = formatDate("2026-03-14T13:30:00Z");
    // Must always carry an explicit IANA timezone (never unlabeled browser-local)
    expect(defaultZone).toMatch(/(UTC|[A-Za-z]+\/[A-Za-z_]+)/);
  });
});
