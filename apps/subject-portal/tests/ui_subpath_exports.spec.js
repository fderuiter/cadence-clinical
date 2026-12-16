import { describe, expect, it } from "vitest";
import { ClinicalModal } from "ui/components";
import { useTheme } from "ui/composables";
import { CLINICAL_ICONS } from "ui/icons";
import { canonicalSerialize } from "ui/signing";
import { sanitizeReturnUrl } from "ui/session";
import { isCanonicalGuid } from "ui/scope";
import { buildAuditHeaders } from "ui/transport";
import { normalizeApprovedConsent } from "ui/econsent";
import { debounce } from "ui/builders";
import * as rootUi from "ui";

describe("apps/subject-portal ui/<subpath> workspace resolution", () => {
  it("resolves every domain subpath to identical runtime references as root ui", () => {
    expect(ClinicalModal).toBe(rootUi.ClinicalModal);
    expect(useTheme).toBe(rootUi.useTheme);
    expect(CLINICAL_ICONS).toBe(rootUi.CLINICAL_ICONS);
    expect(canonicalSerialize).toBe(rootUi.canonicalSerialize);
    expect(sanitizeReturnUrl).toBe(rootUi.sanitizeReturnUrl);
    expect(isCanonicalGuid).toBe(rootUi.isCanonicalGuid);
    expect(buildAuditHeaders).toBe(rootUi.buildAuditHeaders);
    expect(normalizeApprovedConsent).toBe(rootUi.normalizeApprovedConsent);
    expect(debounce).toBe(rootUi.debounce);
  });
});
