const workspace = "^apps/web/src/";
const beacon = "^apps/subject-portal/src/";
const ui = "^packages/ui/";
const source = `(?:${workspace}|${beacon}|${ui})`;
const appLayer = (name) =>
  `^apps/(?:web|subject-portal)/src/(?:${name}/|.*/${name}/)`;
const domain = `${appLayer("domain")}|^packages/ui/src/workflows/`;
const components = `${appLayer("components")}|^packages/ui/src/clinical/`;
const slices = [
  "blueprint",
  "folio",
  "atlas",
  "beacon-admin",
  "assure",
  "_reference",
];

module.exports = {
  forbidden: [
    {
      name: "no-frontend-cycles",
      severity: "error",
      from: { path: source },
      to: { circular: true },
    },
    {
      name: "workspace-does-not-import-beacon",
      severity: "error",
      from: { path: workspace },
      to: { path: "^apps/subject-portal/" },
    },
    {
      name: "beacon-does-not-import-workspace",
      severity: "error",
      from: { path: beacon },
      to: { path: "^apps/web/" },
    },
    {
      name: "ui-is-independent-of-apps",
      severity: "error",
      from: { path: ui },
      to: { path: "^apps/(?:web|subject-portal)/" },
    },
    {
      name: "framework-independent-domain",
      severity: "error",
      from: { path: domain },
      to: {
        path: "(?:^|/)node_modules/(?:vue|@vue/[^/]+|pinia|vue-router)(?:/|$)|^(?:vue|@vue/[^/]+|pinia|vue-router)$|\\.vue$",
      },
    },
    {
      name: "presentation-does-not-import-transport",
      severity: "error",
      from: { path: components },
      to: { path: "(?:^|/)(?:api|axios|openapi-fetch|ky|ofetch)(?:/|$)" },
    },
    {
      name: "slices-consume-module-or-shared-contracts",
      severity: "error",
      from: { path: `${workspace}modules/` },
      to: { path: `${workspace}(?!(?:modules|shared)/)` },
    },
    ...slices.map((name) => ({
      name: `public-${name}-entrypoint`,
      severity: "error",
      from: { path: workspace, pathNot: `${workspace}modules/${name}/` },
      to: { path: `${workspace}modules/${name}/(?!index\\.ts$)` },
    })),
    {
      name: "no-unresolved-frontend-imports",
      severity: "error",
      from: { path: source },
      to: { couldNotResolve: true },
    },
  ],
  options: {
    doNotFollow: { path: "(?:^|/)node_modules/" },
    exclude: { path: "(?:^|/)(?:dist|coverage)/|^apps/web/src/api/generated/" },
    tsConfig: { fileName: "apps/web/tsconfig.json" },
    tsPreCompilationDeps: true,
    enhancedResolveOptions: {
      conditionNames: ["types", "import", "browser", "default"],
      exportsFields: ["exports"],
      mainFields: ["types", "module", "main"],
      extensions: [".ts", ".tsx", ".vue", ".mjs", ".js", ".json"],
    },
  },
};
