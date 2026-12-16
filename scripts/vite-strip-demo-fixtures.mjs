import crypto from "crypto";
import fs from "fs";
import path from "path";

const VIRTUAL_DEMO_MANIFEST_SOURCE = "virtual:demo-fixtures-manifest";
const VIRTUAL_DEMO_MANIFEST_ID = "\0virtual:demo-fixtures-manifest";
const VIRTUAL_DEMO_FIXTURES_ID = "\0virtual:demo-fixtures-prod-stub";
const VIRTUAL_DEMO_RUNTIME_ID = "\0virtual:demo-fixtures-runtime-prod-stub";
const VIRTUAL_DEMO_MOCKS_ID = "\0virtual:demo-fixtures-mocks-prod-stub";
const VIRTUAL_DEMO_TLDTS_SHIM_ID = "\0virtual:demo-tldts-shim";
const VIRTUAL_DEMO_TOUGH_COOKIE_SHIM_ID = "\0virtual:demo-tough-cookie-shim";
const VIRTUAL_DEMO_VIEW_PREFIX = "\0virtual:demo-view-prod-stub:";
const VIRTUAL_DEMO_STORE_PREFIX = "\0virtual:demo-store-prod-stub:";

const EMPTY_PROD_STUB_SOURCE = `
const EMPTY_LIST = /* @__PURE__ */ Object.freeze([]);
const EMPTY_RECORD = /* @__PURE__ */ Object.freeze({});

export const DEMO_MANIFEST = /* @__PURE__ */ Object.freeze({
  tenantCode: "",
  tenantUuid: "",
  epochIso: "",
  epochMs: 0,
  sponsor: /* @__PURE__ */ Object.freeze({ code: "", name: "", organizationUuid: "" }),
  study: /* @__PURE__ */ Object.freeze({
    code: "",
    title: "",
    phase: "",
    sponsorCode: "",
    uuid: "",
    ref: "",
  }),
  sites: EMPTY_LIST,
  participants: EMPTY_LIST,
  roles: EMPTY_LIST,
  personas: EMPTY_LIST,
});

export const DEMO_TENANT_CODE = "";
export const DEMO_TENANT_UUID = "";
export const DEMO_EPOCH_ISO = "";
export const DEMO_EPOCH_MS = 0;
export const DEMO_SPONSOR = DEMO_MANIFEST.sponsor;
export const DEMO_STUDY = DEMO_MANIFEST.study;
export const DEMO_SITES = EMPTY_LIST;
export const DEMO_PARTICIPANTS = EMPTY_LIST;
export const DEMO_ROLES = EMPTY_LIST;
export const DEMO_PERSONAS = EMPTY_LIST;
export const DEFAULT_DEMO_SITE = null;
export const DEFAULT_DEMO_PARTICIPANT = null;
export const DEMO_PERSONA_BY_WORKFLOW = EMPTY_RECORD;
export const DEMO_PERSONA_BY_WORKSPACE = EMPTY_RECORD;
export const DEMO_CAMERA_CHECK_PNG_FRAMES = EMPTY_LIST;

export function getDemoSiteByCode() {
  return null;
}

export function getDemoParticipantByCode() {
  return null;
}

export function getDemoPersonaByUsername() {
  return null;
}

export function getDemoPersonaByWorkflow() {
  return null;
}

export function getDemoPersonaForWorkspace() {
  return null;
}

export function toDemoAuthUser() {
  return null;
}
`;

const EMPTY_PROD_RUNTIME_STUB_SOURCE = `
const UINT32_MODULO = 2 ** 32;
const DEFAULT_UNBACKED_ACTION_DETAIL =
  "No Cadence service records this action yet, so nothing was saved.";

export function isDemoBuild(env) {
  return env !== undefined
    ? env?.MODE === "demo" || env?.VITE_DEMO_MODE === "true"
    : false;
}

function liveRandom() {
  if (typeof globalThis.crypto?.getRandomValues === "function") {
    const buf = new Uint32Array(1);
    globalThis.crypto.getRandomValues(buf);
    return buf[0] / UINT32_MODULO;
  }
  return 0.5;
}

export function createDemoRuntime({ defaultTokenLength = 7 } = {}) {
  function demoRandomToken(length = defaultTokenLength, radix = 36) {
    const alphabet = "0123456789abcdefghijklmnopqrstuvwxyz".slice(0, radix);
    let out = "";
    for (let i = 0; i < length; i++) {
      out += alphabet[Math.floor(liveRandom() * alphabet.length)];
    }
    return out;
  }

  return {
    createDemoPrng: () => liveRandom,
    resetDemoRandom() {},
    nextDemoStep: () => 0,
    demoNowMs: () => Date.now(),
    demoNowDate: () => new Date(),
    demoNowIso: () => new Date().toISOString(),
    demoRandom: liveRandom,
    demoRandomInt(min, maxInclusive) {
      const lower = Math.ceil(min);
      return Math.floor(lower + liveRandom() * (Math.floor(maxInclusive) - lower + 1));
    },
    demoRandomToken,
  };
}

export function createUnbackedActionGuard({
  isAllowed = (env) => isDemoBuild(env),
  defaultDetail = DEFAULT_UNBACKED_ACTION_DETAIL,
  onRefuse,
} = {}) {
  function refuseUnbackedAction(action, customDetail = null) {
    const title = \`\${action} isn't available yet\`;
    const detail = customDetail || defaultDetail;
    const message = \`\${title}. \${detail}\`;
    return typeof onRefuse === "function"
      ? onRefuse({ action, title, detail, message, customDetail })
      : message;
  }

  return {
    allowUnbackedAction(action, env) {
      if (isAllowed(env)) return true;
      refuseUnbackedAction(action);
      return false;
    },
    refuseUnbackedAction,
    unbackedActionsEnabled: (env) => Boolean(isAllowed(env)),
  };
}
`;

const EMPTY_PROD_MOCKS_STUB_SOURCE = `
const EMPTY_LIST = /* @__PURE__ */ Object.freeze([]);
const EMPTY_RECORD = /* @__PURE__ */ Object.freeze({});

export const DEMO_CAMERA_CHECK_PNG_FRAMES = EMPTY_LIST;

export function buildDemoHealthPayload() {
  return EMPTY_RECORD;
}

export function buildSignatureVerificationOutcome() {
  return { status: 400, body: EMPTY_RECORD };
}

export function buildAmendmentReconsentPayload() {
  return EMPTY_RECORD;
}

export function computeMockReceiptDigest() {
  return null;
}

export function decodeReceiptImageText() {
  return "";
}

export function extractDemoReceiptOcr() {
  return EMPTY_RECORD;
}

export function evaluateDemoExpenseClaim() {
  return EMPTY_RECORD;
}
`;

const DEMO_TLDTS_SHIM_SOURCE = `
const MULTI_LABEL_PUBLIC_SUFFIXES = /* @__PURE__ */ new Set([
  "ac.uk",
  "co.jp",
  "co.nz",
  "co.uk",
  "com.au",
  "com.br",
  "github.io",
  "gov.uk",
  "org.uk",
]);

export function getDomain(input, options) {
  if (typeof input !== "string" || !input) return null;
  const host = input
    .trim()
    .toLowerCase()
    .replace(/\\.+$/, "");
  if (!host || host.includes(":") || /^[\\d.]+$/.test(host)) {
    return null;
  }
  const labels = host.split(".");
  if (labels.length < 2 || labels.some((part) => !part)) {
    return null;
  }
  const lastTwo = \`\${labels[labels.length - 2]}.\${labels[labels.length - 1]}\`;
  if (
    MULTI_LABEL_PUBLIC_SUFFIXES.has(lastTwo) &&
    (lastTwo !== "github.io" || options?.allowPrivateDomains !== false)
  ) {
    return labels.length >= 3 ? labels.slice(-3).join(".") : null;
  }
  return lastTwo;
}
`;

// Minimal RFC 6265 in-memory cookie store shim for MSW's static demo browser worker,
// replacing the ~50 KiB tough-cookie dependency in build:demo bundles.
const DEMO_TOUGH_COOKIE_SHIM_SOURCE = `
function parseUrlParts(rawUrl) {
  try {
    const parsed = new URL(rawUrl, typeof location !== "undefined" ? location.href : "http://localhost/");
    return { host: parsed.hostname.toLowerCase(), path: parsed.pathname || "/" };
  } catch {
    return { host: "localhost", path: "/" };
  }
}

function defaultCookiePath(pathname) {
  if (!pathname || !pathname.startsWith("/")) return "/";
  const slash = pathname.lastIndexOf("/");
  return slash <= 0 ? "/" : pathname.slice(0, slash);
}

function domainMatches(host, domain) {
  const clean = String(domain || "").toLowerCase().replace(/^\\./, "");
  return Boolean(clean) && (host === clean || host.endsWith("." + clean));
}

function pathMatches(reqPath, cookiePath) {
  if (reqPath === cookiePath) return true;
  if (!reqPath.startsWith(cookiePath)) return false;
  return cookiePath.endsWith("/") || reqPath[cookiePath.length] === "/";
}

export class Cookie {
  constructor(props = {}) {
    this.key = String(props.key ?? "");
    this.value = String(props.value ?? "");
    this.domain = props.domain ? String(props.domain).toLowerCase().replace(/^\\./, "") : null;
    this.path = props.path || "/";
    this.expires = props.expires ?? "Infinity";
    this.secure = Boolean(props.secure);
    this.httpOnly = Boolean(props.httpOnly);
  }
  cookieString() {
    return this.key + "=" + this.value;
  }
  isExpired(now = Date.now()) {
    if (!this.expires || this.expires === "Infinity") return false;
    const ms = typeof this.expires === "number" ? this.expires : Date.parse(this.expires);
    return Number.isFinite(ms) && ms <= now;
  }
  toJSON() {
    return {
      key: this.key,
      value: this.value,
      domain: this.domain,
      path: this.path,
      expires: this.expires,
      secure: this.secure,
      httpOnly: this.httpOnly,
    };
  }
  static fromJSON(raw) {
    if (!raw || typeof raw !== "object") return null;
    const parsed = typeof raw === "string" ? JSON.parse(raw) : raw;
    if (!parsed || !parsed.key) return null;
    return new Cookie(parsed);
  }
  static parse(header, urlParts) {
    const segments = String(header || "").split(";").map((s) => s.trim()).filter(Boolean);
    if (!segments.length) return null;
    const eq = segments[0].indexOf("=");
    if (eq <= 0) return null;
    const key = segments[0].slice(0, eq).trim();
    const value = segments[0].slice(eq + 1).trim();
    const props = { key, value, domain: urlParts.host, path: defaultCookiePath(urlParts.path) };
    for (let i = 1; i < segments.length; i++) {
      const idx = segments[i].indexOf("=");
      const attr = (idx === -1 ? segments[i] : segments[i].slice(0, idx)).trim().toLowerCase();
      const val = idx === -1 ? "" : segments[i].slice(idx + 1).trim();
      if (attr === "domain" && val) props.domain = val.toLowerCase().replace(/^\\./, "");
      else if (attr === "path" && val) props.path = val;
      else if (attr === "max-age" && val !== "") {
        const sec = Number(val);
        if (Number.isFinite(sec)) props.expires = new Date(Date.now() + sec * 1000).toISOString();
      } else if (attr === "expires" && val) props.expires = val;
      else if (attr === "secure") props.secure = true;
      else if (attr === "httponly") props.httpOnly = true;
    }
    return new Cookie(props);
  }
}

export class MemoryCookieStore {
  constructor() {
    this.idx = {};
  }
}

export class CookieJar {
  constructor(store) {
    this.store = store || new MemoryCookieStore();
  }
  getCookiesSync(url) {
    const { host, path } = parseUrlParts(url);
    const now = Date.now();
    const out = [];
    const idx = this.store.idx || {};
    for (const domain of Object.keys(idx)) {
      if (!domainMatches(host, domain)) continue;
      const paths = idx[domain] || {};
      for (const cookiePath of Object.keys(paths)) {
        if (!pathMatches(path, cookiePath)) continue;
        const cookies = paths[cookiePath] || {};
        for (const key of Object.keys(cookies)) {
          const cookie = cookies[key];
          if (cookie && !cookie.isExpired(now)) out.push(cookie);
        }
      }
    }
    return out;
  }
  async setCookie(cookieOrStr, url) {
    const parts = parseUrlParts(url);
    const cookie = cookieOrStr instanceof Cookie ? cookieOrStr : Cookie.parse(cookieOrStr, parts);
    if (!cookie || !cookie.domain || !cookie.path) return cookie;
    const idx = this.store.idx || (this.store.idx = {});
    idx[cookie.domain] ||= {};
    idx[cookie.domain][cookie.path] ||= {};
    if (cookie.isExpired()) {
      delete idx[cookie.domain][cookie.path][cookie.key];
    } else {
      idx[cookie.domain][cookie.path][cookie.key] = cookie;
    }
    return cookie;
  }
}
`;

const EMPTY_DEMO_VIEW_STUB_SOURCE = `
import { defineComponent } from "vue";

export default defineComponent({
  name: "DemoWorkspaceProdStub",
  render() {
    return null;
  },
});
`;

function buildSubjectPortalDemoViewStubSource(landmark) {
  const childrenExpr = landmark.includeSyncStatusLiveRegion
    ? `[
      h(
        "div",
        {
          id: "sync-queue-status-text",
          class: "text-muted",
          role: "status",
          "aria-live": "polite",
        },
        "Checking sync status..."
      ),
    ]`
    : "undefined";

  return `
import { defineComponent, h } from "vue";

export default defineComponent({
  name: "DemoWorkspaceProdStub",
  render() {
    return h(
      "section",
      {
        id: ${JSON.stringify(landmark.id)},
        class: "portal-view",
        hidden: true,
        inert: true,
        role: "region",
        "aria-label": ${JSON.stringify(landmark.ariaLabel)},
        tabindex: "0",
      },
      ${childrenExpr}
    );
  },
});
`;
}

const EMPTY_DEMO_STORE_STUB_SOURCE = `
const EMPTY_LIST = Object.freeze([]);
const EMPTY_RECORD = Object.freeze({});

export const DEFAULT_CLINICAL_USDM = Object.freeze({
  studyId: "",
  studyTitle: "",
  objectives: EMPTY_LIST,
  arms: EMPTY_LIST,
  epochs: EMPTY_LIST,
  encounters: EMPTY_LIST,
  rows: EMPTY_LIST,
});

export function cloneDefaultClinicalUsdm() {
  return {
    studyId: "",
    studyTitle: "",
    objectives: [],
    arms: [],
    epochs: [],
    encounters: [],
    rows: [],
  };
}

export function buildUsdmSoaSchedule() {
  return {
    arms: [],
    epochs: [],
    encounters: [],
    rows: [],
  };
}

export function formatZodIssues() {
  return [];
}

export function buildMutationValidationPayload() {
  return null;
}

export function registerUsdmSchemas() {}

export async function ensureUsdmSchemas() {
  return {};
}

export async function assertValidUsdmGraph() {}

export function createClinicalUsdmState() {
  return {
    currentUsdm: cloneDefaultClinicalUsdm(),
    activeStudyVersionId: "",
    soaLoading: false,
    soaError: null,
  };
}

export function createClinicalUsdmActions() {
  return {
    async fetchSoAProjection() {},
    validateModel() {
      return { success: true };
    },
    async pushSoAMutation() {},
    async pushSoALink() {},
  };
}

export function createClinicalCtmsState() {
  return {
    currentCtmsData: {
      milestones: [],
      visits: [],
      allocations: [],
      recruitment: [],
    },
  };
}

export const DEFAULT_DEMO_SUBJECTS = EMPTY_LIST;
export const DEFAULT_FORM_VALUES = EMPTY_RECORD;

export function createClinicalEcrfState() {
  return {
    ecrfFields: [],
    formValues: {},
    fieldVisibility: {},
    formQueries: {},
  };
}

export function createClinicalEcrfActions() {
  return {
    async evaluateRules() {},
    triggerValueChange() {},
    getEcrfFieldsForVersion() {
      return [];
    },
    async enrollSubject() {
      return null;
    },
  };
}

export function createClinicalLedgerState() {
  return {
    ledgerBlocks: [],
  };
}

export function createClinicalLedgerActions() {
  return {
    async addLedgerBlock() {
      return {
        index: 0,
        timestamp: "",
        action: "",
        details: {},
        reason: "",
        prevHash: "",
        hash: "",
        synced: false,
      };
    },
    clearLedger() {},
  };
}

export function createClinicalIngestionState() {
  return {
    candidateDraft: null,
    ingestionJobs: [],
    ingestionLoading: false,
    ingestionError: null,
  };
}

export function createClinicalIngestionActions() {
  return {
    async uploadProtocolDocument() {
      return { id: "", status: "EMPTY" };
    },
    async fetchCandidateDraft() {
      return null;
    },
    async transitionCandidateItemState() {
      return null;
    },
    async promoteCandidateDraft() {
      return null;
    },
  };
}
`;

function toPosixPath(value) {
  return value.split(path.sep).join("/");
}

function deriveUuidV8(tenantScope, kind, name) {
  const digest = crypto
    .createHash("sha256")
    .update(`cadence-development-demo:${tenantScope}:${kind}:${name}`, "utf8")
    .digest();
  const bytes = Uint8Array.from(digest.subarray(0, 16));
  bytes[6] = (bytes[6] & 0x0f) | 0x80;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = Buffer.from(bytes).toString("hex");
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20, 32)}`;
}

function formatUtcIsoSeconds(epochMs) {
  return new Date(epochMs).toISOString().replace(".000Z", "Z");
}

function resolveWorkflowAndWorkspace(username, kernelRoleCode, realmRoles) {
  switch (kernelRoleCode) {
    case "DEMO_CRC":
      return ["coordinator", "site_crc"];
    case "DEMO_INVESTIGATOR":
      return ["investigator", "site_investigator"];
    case "DEMO_MONITOR":
      return ["monitor", "cra_monitor"];
    case "DEMO_DATA_MANAGER":
      return ["data_manager", "data_manager"];
    case "DEMO_DESIGNER":
      return realmRoles.includes("Sponsor Admin")
        ? ["designer_lead", "super_admin"]
        : ["designer", "sponsor_designer"];
    case "DEMO_SAFETY":
      return ["safety", "safety_officer"];
    case "DEMO_AUDITOR":
      return ["auditor", "auditor"];
    case "DEMO_STATISTICIAN":
      return username === "stat.approver"
        ? ["statistician_approver", "unblinded_statistician"]
        : ["statistician", "unblinded_statistician"];
    case "DEMO_PHARMACIST":
      return ["pharmacist", "pharmacist"];
    default:
      return [String(kernelRoleCode || "").toLowerCase(), "super_admin"];
  }
}

export function synthesizeDemoManifestModuleSource(demoSeedPath, realmPath) {
  const seed = JSON.parse(fs.readFileSync(demoSeedPath, "utf8"));
  const realm = JSON.parse(fs.readFileSync(realmPath, "utf8"));
  const realmUsersByName = new Map();
  let defaultTenantCode = "cadence-local";

  for (const user of realm.users || []) {
    if (!user?.username) continue;
    const attrs = user.attributes || {};
    const tenantId =
      Array.isArray(attrs.tenant_id) && attrs.tenant_id.length > 0
        ? String(attrs.tenant_id[0])
        : "";
    if (tenantId && defaultTenantCode === "cadence-local") {
      defaultTenantCode = tenantId;
    }
    realmUsersByName.set(user.username, {
      id: String(user.id || ""),
      email: String(user.email || ""),
      firstName: String(user.firstName || ""),
      lastName: String(user.lastName || ""),
      tenantCode: tenantId || "cadence-local",
      realmRoles: Array.isArray(user.realmRoles)
        ? user.realmRoles.map((r) => String(r))
        : [],
    });
  }

  const tenantCode = defaultTenantCode;
  const tenantUuid = deriveUuidV8(tenantCode, "tenant", tenantCode);
  const epochMs = Date.parse(seed.epoch);
  const epochIso = formatUtcIsoSeconds(epochMs);
  const sponsor = {
    code: seed.sponsor.code,
    name: seed.sponsor.name,
    organizationUuid: deriveUuidV8(tenantUuid, "organization", "sponsor"),
  };
  const studyUuid = deriveUuidV8(tenantUuid, "study", seed.study.code);
  const study = {
    code: seed.study.code,
    title: seed.study.title,
    phase: seed.study.phase,
    sponsorCode: seed.sponsor.code,
    uuid: studyUuid,
    ref: `study:${studyUuid}`,
  };

  const sites = (seed.sites || []).map((site) => {
    const institutionUuid = deriveUuidV8(tenantUuid, "organization", site.code);
    const siteUuid = deriveUuidV8(tenantUuid, "site", site.code);
    const studySiteUuid = deriveUuidV8(tenantUuid, "study-site", site.code);
    return {
      code: site.code,
      name: site.name,
      country: site.country,
      institutionCode: site.institutionCode,
      complianceStage: site.complianceStage || "CONDUCT",
      institutionUuid,
      siteUuid,
      studySiteUuid,
      studySiteRef: `study_site:${studySiteUuid}`,
    };
  });

  const participants = (seed.participants || []).map((participant, index) => {
    const participantUuid = deriveUuidV8(
      tenantUuid,
      "participant",
      participant.subjectCode
    );
    const enrollmentUuid = deriveUuidV8(
      tenantUuid,
      "enrollment",
      participant.subjectCode
    );
    return {
      subjectCode: participant.subjectCode,
      siteCode: participant.siteCode,
      enrollmentIndex: index,
      status: "SCREENED",
      screenedAt: formatUtcIsoSeconds(epochMs + (7 + index) * 86_400_000),
      participantUuid,
      enrollmentUuid,
      enrollmentRef: `enrollment:${enrollmentUuid}`,
    };
  });

  const roles = (seed.roles || []).map((role) => ({
    code: role.code,
    name: role.name,
    roleUuid: deriveUuidV8(tenantUuid, "role", role.code),
    capabilities: [...(role.capabilities || [])],
  }));

  const personas = (seed.users || []).map((user) => {
    const realmUser = realmUsersByName.get(user.username) || {
      id: user.subject,
      email: "",
      firstName: "",
      lastName: "",
      tenantCode,
      realmRoles: [],
    };
    const [workflow, workspacePersona] = resolveWorkflowAndWorkspace(
      user.username,
      user.role,
      realmUser.realmRoles
    );
    return {
      username: user.username,
      id: user.subject,
      email: realmUser.email,
      firstName: realmUser.firstName,
      lastName: realmUser.lastName,
      tenantId: realmUser.tenantCode || tenantCode,
      kernelRole: user.role,
      workflow,
      workspacePersona,
      siteCode: user.site ?? null,
      grantUuid: deriveUuidV8(tenantUuid, "grant", user.username),
      realmRoles: [...realmUser.realmRoles],
    };
  });

  const manifest = {
    tenantCode,
    tenantUuid,
    epochIso,
    epochMs,
    sponsor,
    study,
    sites,
    participants,
    roles,
    personas,
  };

  return `function deepFreeze(value) {
  if (!value || typeof value !== "object" || Object.isFrozen(value)) {
    return value;
  }
  for (const key of Object.keys(value)) {
    deepFreeze(value[key]);
  }
  return Object.freeze(value);
}

export const DEMO_MANIFEST = /* @__PURE__ */ deepFreeze(${JSON.stringify(manifest, null, 2)});
`;
}

/**
 * Excludes \`packages/demo-fixtures\`, \`src/views/demo/*\`, and \`src/stores/demo/*\`
 * from non-demo production Rollup bundles by resolving them to inert virtual modules
 * during production builds, while synthesizing \`DEMO_MANIFEST\` virtually from
 * \`packages/demo-fixtures/demo-seed.json\` and \`docker/cadence-realm.json\` in demo
 * builds (\`build:demo\`), dev servers, and Vitest runs.
 *
 * @param {string} appDir - Absolute directory of the Vite app.
 * @returns {import("vite").Plugin}
 */
export function isDemoBuildResolved(appDir, resolved) {
  let fileFlag = false;
  const modeEnvPath = path.join(appDir, `.env.${resolved.mode}`);
  if (fs.existsSync(modeEnvPath)) {
    const content = fs.readFileSync(modeEnvPath, "utf8");
    fileFlag = /^\s*VITE_DEMO_MODE\s*=\s*true\s*$/m.test(content);
  }
  return (
    resolved.mode === "demo" ||
    resolved.env?.VITE_DEMO_MODE === "true" ||
    process.env.VITE_DEMO_MODE === "true" ||
    fileFlag
  );
}

export const WEB_NON_DEMO_STUBBED_VIEWS = Object.freeze([
  // Unbacked top-level DEMO_AVAILABLE_SCREENS views (apps/web/src/router/availability.js)
  "AggregateSafetyView.vue",
  "CecAdjudicationView.vue",
  "DeviceInvestigationView.vue",
  "DocumentsHubView.vue",
  "ImagingView.vue",
  "LabGovernanceView.vue",
  "LakehouseView.vue",
  "ParticipantWalletView.vue",
  "SensorTelemetryView.vue",
  // Legacy top-level views whose beforeEnter redirects in non-demo builds (apps/web/src/router/index.js)
  "AmendmentDiffView.vue",
  "DataLockView.vue",
  "ExportWizardView.vue",
]);

export const SUBJECT_PORTAL_NON_DEMO_VIEW_LANDMARKS = Object.freeze({
  "ComplianceView.vue": Object.freeze({
    id: "view-compliance",
    ariaLabel: "My Compliance Overview",
    includeSyncStatusLiveRegion: false,
  }),
  "InboxView.vue": Object.freeze({
    id: "view-inbox",
    ariaLabel: "My Notification Inbox",
    includeSyncStatusLiveRegion: false,
  }),
  "LaySummariesView.vue": Object.freeze({
    id: "view-lay-summaries",
    ariaLabel: "Plain-Language Clinical Trial Results",
    includeSyncStatusLiveRegion: false,
  }),
  "QuestionnaireView.vue": Object.freeze({
    id: "view-questionnaire",
    ariaLabel: "Questionnaire",
    includeSyncStatusLiveRegion: false,
  }),
  "TasksView.vue": Object.freeze({
    id: "view-tasks",
    ariaLabel: "My Daily Questionnaires",
    includeSyncStatusLiveRegion: true,
  }),
});

export const SUBJECT_PORTAL_NON_DEMO_STUBBED_VIEWS = Object.freeze(
  // DEMO_AVAILABLE_SCREENS views (apps/subject-portal/src/router/availability.js)
  Object.keys(SUBJECT_PORTAL_NON_DEMO_VIEW_LANDMARKS)
);

export function createDemoFixturesPlugin(appDir) {
  let stripDemoFixtures = false;
  let isDemoStaticBuild = false;
  const resolvedAppDir = path.resolve(appDir);
  const appName = path.basename(resolvedAppDir);
  const repoRoot = path.resolve(resolvedAppDir, "../..");
  const demoSeedPath = path.join(
    repoRoot,
    "packages/demo-fixtures/demo-seed.json"
  );
  const realmPath = path.join(repoRoot, "docker/cadence-realm.json");
  const demoFixturesEntry = path.join(
    repoRoot,
    "packages/demo-fixtures/src/index.js"
  );
  const demoFixturesRuntimeEntry = path.join(
    repoRoot,
    "packages/demo-fixtures/src/runtime.js"
  );
  const demoFixturesMocksEntry = path.join(
    repoRoot,
    "packages/demo-fixtures/src/mocks.js"
  );
  const viewsDemoPrefix = `${toPosixPath(path.resolve(resolvedAppDir, "src/views/demo"))}/`;
  const storesDemoPrefix = `${toPosixPath(path.resolve(resolvedAppDir, "src/stores/demo"))}/`;
  const stubbedTopLevelViews =
    appName === "web"
      ? WEB_NON_DEMO_STUBBED_VIEWS
      : appName === "subject-portal"
        ? SUBJECT_PORTAL_NON_DEMO_STUBBED_VIEWS
        : [];
  const stubbedTopLevelViewPaths = new Set(
    stubbedTopLevelViews.map((fileName) =>
      toPosixPath(path.resolve(resolvedAppDir, "src/views", fileName))
    )
  );

  function resolveCandidateSource(source, importer) {
    if (!source || source.startsWith("\0")) return null;
    const cleanSource = source.split("?")[0];
    if (cleanSource.startsWith("@/")) {
      return toPosixPath(path.resolve(appDir, "src", cleanSource.slice(2)));
    }
    if (cleanSource.startsWith(".")) {
      if (!importer || importer.startsWith("\0")) return null;
      const cleanImporter = importer.split("?")[0];
      return toPosixPath(
        path.resolve(path.dirname(cleanImporter), cleanSource)
      );
    }
    if (path.isAbsolute(cleanSource)) {
      return toPosixPath(path.resolve(cleanSource));
    }
    return null;
  }

  return {
    name: "strip-demo-fixtures-in-prod",
    enforce: "pre",
    configResolved(resolved) {
      const isDemo = isDemoBuildResolved(appDir, resolved);
      stripDemoFixtures = resolved.command === "build" && !isDemo;
      isDemoStaticBuild = resolved.command === "build" && isDemo;
    },
    resolveId(source, importer) {
      if (isDemoStaticBuild && source === "tldts") {
        return VIRTUAL_DEMO_TLDTS_SHIM_ID;
      }
      if (isDemoStaticBuild && source === "tough-cookie") {
        return VIRTUAL_DEMO_TOUGH_COOKIE_SHIM_ID;
      }
      if (source === VIRTUAL_DEMO_MANIFEST_SOURCE) {
        return stripDemoFixtures
          ? VIRTUAL_DEMO_FIXTURES_ID
          : VIRTUAL_DEMO_MANIFEST_ID;
      }
      if (source === "demo-fixtures") {
        return stripDemoFixtures ? VIRTUAL_DEMO_FIXTURES_ID : demoFixturesEntry;
      }
      if (source === "demo-fixtures/runtime") {
        return stripDemoFixtures
          ? VIRTUAL_DEMO_RUNTIME_ID
          : demoFixturesRuntimeEntry;
      }
      if (source === "demo-fixtures/mocks") {
        return stripDemoFixtures
          ? VIRTUAL_DEMO_MOCKS_ID
          : demoFixturesMocksEntry;
      }
      if (!stripDemoFixtures) {
        return null;
      }
      const resolvedPath = resolveCandidateSource(source, importer);
      if (!resolvedPath) {
        return null;
      }
      if (resolvedPath.startsWith(viewsDemoPrefix)) {
        return `${VIRTUAL_DEMO_VIEW_PREFIX}${path.basename(resolvedPath)}`;
      }
      const candidateViewPath = path.posix.extname(resolvedPath)
        ? resolvedPath
        : `${resolvedPath}.vue`;
      if (stubbedTopLevelViewPaths.has(candidateViewPath)) {
        return `${VIRTUAL_DEMO_VIEW_PREFIX}${path.basename(candidateViewPath)}`;
      }
      if (resolvedPath.startsWith(storesDemoPrefix)) {
        return `${VIRTUAL_DEMO_STORE_PREFIX}${path.basename(resolvedPath)}`;
      }
      return null;
    },
    load(id) {
      if (id === VIRTUAL_DEMO_MANIFEST_ID) {
        this?.addWatchFile?.(demoSeedPath);
        this?.addWatchFile?.(realmPath);
        return synthesizeDemoManifestModuleSource(demoSeedPath, realmPath);
      }
      if (id === VIRTUAL_DEMO_FIXTURES_ID) {
        return EMPTY_PROD_STUB_SOURCE;
      }
      if (id === VIRTUAL_DEMO_RUNTIME_ID) {
        return EMPTY_PROD_RUNTIME_STUB_SOURCE;
      }
      if (id === VIRTUAL_DEMO_MOCKS_ID) {
        return EMPTY_PROD_MOCKS_STUB_SOURCE;
      }
      if (id === VIRTUAL_DEMO_TLDTS_SHIM_ID) {
        return DEMO_TLDTS_SHIM_SOURCE;
      }
      if (id === VIRTUAL_DEMO_TOUGH_COOKIE_SHIM_ID) {
        return DEMO_TOUGH_COOKIE_SHIM_SOURCE;
      }
      if (id.startsWith(VIRTUAL_DEMO_VIEW_PREFIX)) {
        if (appName === "subject-portal") {
          const viewFileName = id.slice(VIRTUAL_DEMO_VIEW_PREFIX.length);
          const landmark = SUBJECT_PORTAL_NON_DEMO_VIEW_LANDMARKS[viewFileName];
          if (landmark) {
            return buildSubjectPortalDemoViewStubSource(landmark);
          }
        }
        return EMPTY_DEMO_VIEW_STUB_SOURCE;
      }
      if (id.startsWith(VIRTUAL_DEMO_STORE_PREFIX)) {
        return EMPTY_DEMO_STORE_STUB_SOURCE;
      }
      return null;
    },
  };
}

/**
 * Constant-folds zero-argument `isDemoBuild()` calls during `vite build` so Rollup
 * dead-code-eliminates OIDC (`keycloak-js`) branches in demo bundles and `vue-i18n`
 * / demo tab-icon branches in non-demo production bundles while preserving
 * `isDemoBuild(env)` overrides and `vi.stubEnv` in Vitest.
 *
 * @param {string} appDir - Absolute directory of the Vite app.
 * @returns {import("vite").Plugin}
 */
export function createConstantFoldDemoModePlugin(appDir) {
  let isDemo = false;
  const resolvedAppDir = path.resolve(appDir);
  const appName = path.basename(resolvedAppDir);
  const srcRoot = `${path.resolve(resolvedAppDir, "src").replace(/\\/g, "/")}/`;
  const webStubbedViewSet = new Set(WEB_NON_DEMO_STUBBED_VIEWS);

  return {
    name: "constant-fold-demo-mode",
    apply: "build",
    configResolved(resolved) {
      isDemo = isDemoBuildResolved(resolvedAppDir, resolved);
    },
    transform(code, id) {
      const cleanId = id.split("?")[0].replace(/\\/g, "/");
      if (
        !cleanId.startsWith(srcRoot) ||
        cleanId.endsWith("/demoMode.js") ||
        !/\.(?:[cm]?js|ts|vue)$/.test(cleanId)
      ) {
        return null;
      }

      let transformed = code;
      if (transformed.includes("isDemoBuild")) {
        const literal = isDemo ? "(true)" : "(false)";
        transformed = transformed.replace(
          /(?<!function\s+)(?<![.\w$])isDemoBuild\(\s*\)/g,
          literal
        );
      }

      if (
        !isDemo &&
        appName === "web" &&
        (cleanId.endsWith("/src/router/index.js") ||
          cleanId.endsWith("/src/router/index.ts") ||
          /\/src\/router\/routes\/[^/]+\.[jt]s$/.test(cleanId))
      ) {
        transformed = transformed.replace(
          /import\(\s*"((?:\.\.\/)+views\/)([^"]+)"\s*\)/g,
          (fullMatch, viewPrefix, viewFile) =>
            webStubbedViewSet.has(viewFile)
              ? `import("${viewPrefix}UnavailableView.vue")`
              : fullMatch
        );
      }

      if (
        !isDemo &&
        appName === "web" &&
        (cleanId.endsWith("/src/views/CtmsView.vue") ||
          cleanId.endsWith("/src/views/EcrfView.vue"))
      ) {
        transformed = transformed.replace(
          /defineAsyncComponent\(\s*\(\)\s*=>\s*import\(\s*["']\.\/demo\/(?:Ctms|Ecrf)DemoWorkspace\.vue["']\s*\)\s*,?\s*\)/g,
          "null"
        );
      }

      if (transformed === code) {
        return null;
      }
      return {
        code: transformed,
        map: null,
      };
    },
  };
}

/**
 * Builds the shared `packages/ui` subpath aliases (`ui/testing`, `ui/vitest`, and `ui`)
 * so `apps/web` and `apps/subject-portal` keep mock-gateway and Vitest-only entrypoints
 * isolated from the library root export (#5335, ADR-2537, ADR-2538).
 *
 * @param {string} appDir - Absolute directory of the Vite app.
 * @param {{ uiEntry?: string }} [options] - Relative entry inside `packages/ui`.
 * @returns {import("vite").Alias[]}
 */
export function createUiWorkspaceAliases(
  appDir,
  { uiEntry = "index.js" } = {}
) {
  const uiRoot = path.resolve(appDir, "../../packages/ui");
  return [
    {
      find: /^ui\/components$/,
      replacement: path.resolve(uiRoot, "components.js"),
    },
    {
      find: /^ui\/composables$/,
      replacement: path.resolve(uiRoot, "composables.js"),
    },
    {
      find: /^ui\/icons$/,
      replacement: path.resolve(uiRoot, "icons.js"),
    },
    {
      find: /^ui\/signing$/,
      replacement: path.resolve(uiRoot, "signing.js"),
    },
    {
      find: /^ui\/session$/,
      replacement: path.resolve(uiRoot, "session.js"),
    },
    {
      find: /^ui\/scope$/,
      replacement: path.resolve(uiRoot, "callerScope.js"),
    },
    {
      find: /^ui\/transport$/,
      replacement: path.resolve(uiRoot, "transport.js"),
    },
    {
      find: /^ui\/econsent$/,
      replacement: path.resolve(uiRoot, "econsent.js"),
    },
    {
      find: /^ui\/builders$/,
      replacement: path.resolve(uiRoot, "builders.js"),
    },
    {
      find: /^ui\/clinical$/,
      replacement: path.resolve(uiRoot, "src/clinical/index.ts"),
    },
    {
      find: /^ui\/workflows$/,
      replacement: path.resolve(uiRoot, "src/workflows/index.ts"),
    },
    {
      find: /^ui\/theme$/,
      replacement: path.resolve(uiRoot, "src/utils/themeController.js"),
    },
    {
      find: /^ui\/testing$/,
      replacement: path.resolve(uiRoot, "mockGateway.js"),
    },
    {
      find: /^ui\/vitest$/,
      replacement: path.resolve(uiRoot, "accessibility-matcher.js"),
    },
    {
      find: /^ui$/,
      replacement: path.resolve(uiRoot, uiEntry),
    },
  ];
}
