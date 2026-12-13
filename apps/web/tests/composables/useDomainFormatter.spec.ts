import { describe, it, expect } from "vitest";
import { useDomainFormatter } from "@/composables/useDomainFormatter";

describe("useDomainFormatter composable", () => {
  const {
    formatLabel,
    formatDatabaseKey,
    formatSubjectId,
    formatFacilityCode,
  } = useDomainFormatter();

  it("translates raw database column keys into clinical terminology", () => {
    expect(formatLabel("subject_id")).toBe("Subject Identifier");
    expect(formatLabel("collection_site_id")).toBe("Collection Site");
    expect(formatLabel("manufacturing_facility_id")).toBe(
      "Manufacturing Facility"
    );
    expect(formatLabel("study_id")).toBe("Study Protocol");
    expect(formatLabel("site_id")).toBe("Site Identifier");
    expect(formatLabel("batch_id")).toBe("Manufacturing Batch");
    expect(formatLabel("Subject ID / UUID")).toBe("Subject Identifier");
    expect(formatLabel("Subject UUID")).toBe("Subject Identifier");
  });

  it("converts unmapped snake_case keys to Title Case", () => {
    expect(formatLabel("cryo_storage_temperature")).toBe(
      "Cryo Storage Temperature"
    );
    expect(formatDatabaseKey("lowest_temp_celsius")).toBe(
      "Lowest Temp Celsius"
    );
  });

  it("handles empty or null values gracefully", () => {
    expect(formatLabel("")).toBe("");
    expect(formatSubjectId(null)).toBe("N/A");
    expect(formatFacilityCode(undefined)).toBe("N/A");
  });

  it("exposes shared temporal formatting and ISO-8601 validation helpers (WORK-NFR-713)", () => {
    const {
      formatClinicalInstant,
      formatPartialIsoDate,
      validatePartialIsoDateTime,
    } = useDomainFormatter();
    expect(formatPartialIsoDate("2026-03")).toBe("Mar 2026");
    expect(formatPartialIsoDate("2026-03-14")).toBe("Mar 14, 2026");
    expect(
      formatClinicalInstant("2026-03-14T13:30:00Z", {
        timeZone: "America/New_York",
      })
    ).toContain("America/New_York");
    expect(
      validatePartialIsoDateTime("2026-03-08T02:30", "America/New_York").valid
    ).toBe(false);
    expect(
      validatePartialIsoDateTime("2026-11-01T01:30-04:00", "America/New_York")
        .valid
    ).toBe(true);
  });
});
