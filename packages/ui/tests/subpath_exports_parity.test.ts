import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import * as rootUi from "../index.js";
import * as componentsSubpath from "../components.js";
import * as composablesSubpath from "../composables.js";
import * as iconsSubpath from "../icons.js";
import * as signingSubpath from "../signing.js";
import * as sessionSubpath from "../session.js";
import * as scopeSubpath from "../callerScope.js";
import * as transportSubpath from "../transport.js";
import * as econsentSubpath from "../econsent.js";
import * as buildersSubpath from "../builders.js";

const EXPECTED_ROOT_EXPORTS: readonly string[] = [
  "CANONICAL_SIGNER_ROLES",
  "CHANGE_REASON_HEADER",
  "CLINICAL_ICONS",
  "CLINICAL_ICON_NAMES",
  "CLINICAL_ICON_STROKE_WIDTH",
  "CLINICAL_ROUTE_ICONS",
  "CLINICAL_ROUTE_ICON_NAMES",
  "CLINICAL_SHELL_ICONS",
  "CLINICAL_SHELL_ICON_NAMES",
  "ClinicalAnchorLink",
  "ClinicalBreadcrumbs",
  "ClinicalContextBar",
  "ClinicalDataTable",
  "ClinicalDrawer",
  "ClinicalDropzone",
  "ClinicalExplanation",
  "ClinicalFieldLayout",
  "ClinicalFormField",
  "ClinicalGatedAction",
  "ClinicalGovernanceBanner",
  "ClinicalIcon",
  "ClinicalIconButton",
  "ClinicalInput",
  "ClinicalLookupInput",
  "ClinicalModal",
  "ClinicalPopover",
  "ClinicalQueryFlag",
  "ClinicalQueryPanel",
  "ClinicalRadioGroup",
  "ClinicalRecordCard",
  "ClinicalSignatureModal",
  "ClinicalTabs",
  "ClinicalThemeToggle",
  "ClinicalTimestamp",
  "ClinicalToastHost",
  "DEFAULT_AUTH_RETURN_URL_KEY",
  "DEFAULT_PART11_SIGNING_MEANINGS",
  "EmptyState",
  "EntityLink",
  "IDEMPOTENCY_KEY_HEADER",
  "MINIMUM_CHANGE_REASON_LENGTH",
  "MediaPlayer",
  "ModalErrorAlert",
  "PREFERS_DARK_MEDIA_QUERY",
  "SEMANTIC_ACTIONS",
  "SEMANTIC_ACTION_PATTERN",
  "SIGNATURE_OTHER_REASON",
  "SIGNATURE_PASSWORD_INPUT_ATTRS",
  "SIG_TOKEN_HEADER",
  "STEP_UP_ACTION_MAX_LENGTH",
  "STEP_UP_VERIFICATION_PATH",
  "SignOutConfirmModal",
  "THEME_CHANGE_EVENT",
  "THEME_MODES",
  "THEME_STORAGE_KEY",
  "applyThemeToDocument",
  "bootstrapTheme",
  "buildAuditHeaders",
  "buildLedgerBlock",
  "buildMutationHeaders",
  "buildSignedMutationHeaders",
  "buildStepUpVerificationPayload",
  "canonicalSerialize",
  "clearAuthReturnUrl",
  "computeFloatingPosition",
  "consumeAuthReturnUrl",
  "createConditionRowHTML",
  "createOidcSessionCoordinator",
  "createRuleEditorHTML",
  "createSrOnlyActionButton",
  "cycleThemePreference",
  "debounce",
  "decodeJwtPayloadClaims",
  "decryptAESGCM",
  "deriveKeyFromPIN",
  "deriveSessionKey",
  "deriveSignerRoleFromClaims",
  "deserializeConditionsTree",
  "detectSystemDarkPreference",
  "encodeChangeReason",
  "encryptAESGCM",
  "ensureEncodedChangeReasonHeader",
  "extractAssignedSites",
  "extractAssignedStudies",
  "extractPrimarySiteId",
  "extractPrimaryStudyId",
  "extractProblemDetail",
  "extractProblemErrorCode",
  "extractProblemFieldErrors",
  "extractTenantId",
  "flushRegisteredDraftSources",
  "flushRegisteredDraftSourcesSync",
  "formatAttestationTimestamp",
  "formatCgtBedsideBindingId",
  "formatCgtDestructionBindingId",
  "formatScopeForbiddenGuidance",
  "formatSigningMeaningLabel",
  "generateCanonicalSignature",
  "generateGatewaySignature",
  "getFocusableElements",
  "getTopActiveModalContainer",
  "getVisualViewportBounds",
  "handoffFocus",
  "handoffRetryFocus",
  "hasActiveModalFocusTrap",
  "hasRegisteredUnsavedDrafts",
  "initHoverDetection",
  "interpretComprehensionResult",
  "isCanonicalGuid",
  "isClinicalIconName",
  "isClinicalRouteIconName",
  "isClinicalShellIconName",
  "isForbiddenScopeError",
  "isStepUpAuthFailure",
  "isValidSemanticAction",
  "isValidStepUpAction",
  "normalizeApprovedConsent",
  "normalizeClinicalIconSize",
  "normalizeSigningMeanings",
  "normalizeThemePreference",
  "observeVisualViewport",
  "openEntityPeek",
  "parseClaimStringList",
  "parseContentDispositionFilename",
  "parseNodeRef",
  "peekAuthReturnUrl",
  "readStoredThemePreference",
  "registerDraftSource",
  "registerEntityPeekHandler",
  "renderClinicalIconSvg",
  "requestStepUpSignature",
  "requiresCustomSignatureReason",
  "resetDraftSourcesForTests",
  "resolveClinicalIcon",
  "resolveDefaultSemanticAction",
  "resolveEffectiveTheme",
  "resolveOidcRedirectUri",
  "resolveSignatureReason",
  "sanitizeReturnUrl",
  "saveAuthReturnUrl",
  "serializeConditionsTree",
  "sha256",
  "shapeComprehensionAnswers",
  "stripRawPermissionTokens",
  "subscribeThemeSync",
  "trapTabFocus",
  "use2DGrid",
  "useEscapeClose",
  "useFloatingPosition",
  "useFocusTrap",
  "useInlineFocusHandoff",
  "useRetryFocusHandoff",
  "useSignOutGuard",
  "useTheme",
  "useViewportMaxHeight",
  "validateField",
  "verifyGatewaySignature",
  "writeStoredThemePreference",
];

describe("packages/ui Export Surface & Subpath Parity", () => {
  it("preserves all 158 root exports with exact runtime parity", () => {
    const actualKeys = Object.keys(rootUi).sort();
    expect(actualKeys).toHaveLength(158);
    expect(actualKeys).toEqual([...EXPECTED_ROOT_EXPORTS].sort());
  });

  it("re-exports identical runtime references across root and domain subpaths", () => {
    const subpaths: Record<string, Record<string, unknown>> = {
      "./components": componentsSubpath,
      "./composables": composablesSubpath,
      "./icons": iconsSubpath,
      "./signing": signingSubpath,
      "./session": sessionSubpath,
      "./scope": scopeSubpath,
      "./transport": transportSubpath,
      "./econsent": econsentSubpath,
      "./builders": buildersSubpath,
    };

    const rootRecord = rootUi as Record<string, unknown>;
    const coveredBySubpaths = new Set<string>();
    for (const [subpath, mod] of Object.entries(subpaths)) {
      const keys = Object.keys(mod);
      expect(keys.length, `${subpath} should have exports`).toBeGreaterThan(0);
      for (const key of keys) {
        expect(
          rootRecord[key],
          `${subpath}#${key} must match root export identity`
        ).toBe(mod[key]);
        coveredBySubpaths.add(key);
      }
    }

    // Only initHoverDetection lives exclusively on root (alongside all 157 subpath exports)
    coveredBySubpaths.add("initHoverDetection");
    expect([...coveredBySubpaths].sort()).toEqual(
      [...EXPECTED_ROOT_EXPORTS].sort()
    );
  });

  it("declares all existing and domain subpath exports with colocated types in package.json", () => {
    const pkgPath = path.resolve(__dirname, "../package.json");
    const pkg = JSON.parse(fs.readFileSync(pkgPath, "utf8")) as {
      exports: Record<string, string | { types: string; default: string }>;
      sideEffects: string[];
    };

    expect(pkg.sideEffects).toEqual(["*.css"]);

    const requiredKeys = [
      ".",
      "./components",
      "./composables",
      "./icons",
      "./signing",
      "./session",
      "./scope",
      "./transport",
      "./econsent",
      "./builders",
      "./theme",
      "./testing",
      "./clinical",
      "./workflows",
      "./vitest",
      "./tokens.css",
      "./responsive.css",
      "./package.json",
    ];
    for (const key of requiredKeys) {
      expect(pkg.exports[key], `Missing export key ${key}`).toBeDefined();
    }

    const typedSubpaths = [
      "./components",
      "./composables",
      "./icons",
      "./signing",
      "./session",
      "./scope",
      "./transport",
      "./econsent",
      "./builders",
      "./theme",
      "./vitest",
    ];
    for (const key of typedSubpaths) {
      const entry = pkg.exports[key];
      expect(typeof entry).toBe("object");
      if (typeof entry === "object") {
        expect(
          fs.existsSync(path.resolve(__dirname, "..", entry.types)),
          `Missing types file for ${key}: ${entry.types}`
        ).toBe(true);
        expect(
          fs.existsSync(path.resolve(__dirname, "..", entry.default)),
          `Missing default file for ${key}: ${entry.default}`
        ).toBe(true);
      }
    }
  });

  it("has no top-level initHoverDetection() side effect in packages/ui/index.js", () => {
    const indexSource = fs.readFileSync(
      path.resolve(__dirname, "../index.js"),
      "utf8"
    );
    expect(indexSource).toContain("export function initHoverDetection()");
    expect(indexSource).not.toMatch(/^\s*initHoverDetection\(\);/m);
  });
});
