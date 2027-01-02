// Vue SPA Vite configuration
import { defineConfig, loadEnv } from "vite";
import vue from "@vitejs/plugin-vue";
import fs from "fs";
import path from "path";
import { fileURLToPath } from "url";
import { createStripMockWorkerInProdPlugin } from "../../scripts/vite-strip-mock-worker.mjs";
import {
  buildModeAwareCspContent,
  computeSha384Sri,
  configureVitePreviewTimeouts,
  createSameOriginApiInDevPlugin,
  createThemeBootstrapPlugin,
  createViteGatewayProxy,
  injectHoistedCspMeta as injectHoistedWebCspMeta,
  injectSubresourceIntegrity,
  resolveMergedViteEnv,
  resolveViteOidcOrigin as resolveWebOidcOrigin,
} from "../../scripts/vite-hoist-csp.mjs";
import {
  createConstantFoldDemoModePlugin,
  createDemoFixturesPlugin,
  createUiWorkspaceAliases,
} from "../../scripts/vite-strip-demo-fixtures.mjs";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const DEV_PORT = 3000;
// Where the dev server's /api proxy forwards: the API gateway (the AppHost passes its endpoint).
const GATEWAY_URL = process.env.CADENCE_GATEWAY_URL || "http://localhost:8000";
const IS_E2E_BUILD = process.env.CADENCE_E2E_BUILD === "1";
const IS_E2E_LIVE_PROXY = process.env.CADENCE_E2E_LIVE_PROXY === "1";
const LIVE_PROXY_RULES = {
  ...createViteGatewayProxy(GATEWAY_URL),
  "/__e2e__": {
    target: GATEWAY_URL,
    changeOrigin: true,
    secure: false,
    xfwd: true,
  },
};

export {
  computeSha384Sri,
  injectHoistedWebCspMeta,
  injectSubresourceIntegrity,
  resolveWebOidcOrigin,
};

export function buildWebCspContent(options = {}) {
  return buildModeAwareCspContent(options, {
    allowBlobMedia: true,
    allowBlobWorker: false,
    allowBlobFrame: true,
    allowUnsafeInlineStyles: false,
  });
}

const E2E_BOOT_RECOVERY_SCRIPT = `(function () {
  var RETRY_KEY = "__cadence_e2e_boot_retry__";
  var assetFailed = false;
  var reloading = false;
  function retryBoot() {
    var attempts = Number(sessionStorage.getItem(RETRY_KEY) || "0");
    if (reloading || attempts >= 3) return;
    reloading = true;
    sessionStorage.setItem(RETRY_KEY, String(attempts + 1));
    window.location.reload();
  }
  window.addEventListener(
    "error",
    function (e) {
      var t = e && e.target;
      if (t && (t.tagName === "SCRIPT" || t.tagName === "LINK")) {
        assetFailed = true;
        if (document.readyState === "complete") {
          setTimeout(retryBoot, 150);
        }
      }
    },
    true
  );
  window.addEventListener("vite:preloadError", function (e) {
    e.preventDefault();
    setTimeout(retryBoot, 150);
  });
  window.addEventListener("load", function () {
    var app = document.getElementById("app");
    if (app) {
      if (app.childNodes.length > 0) {
        sessionStorage.removeItem(RETRY_KEY);
        return;
      }
      var obs = new MutationObserver(function () {
        if (app.childNodes.length > 0) {
          sessionStorage.removeItem(RETRY_KEY);
          obs.disconnect();
        }
      });
      obs.observe(app, { childList: true });
    }
    if (assetFailed) {
      setTimeout(retryBoot, 150);
      return;
    }
    setTimeout(function () {
      if (app && app.childNodes.length === 0) {
        retryBoot();
      }
    }, 1500);
  });
})();
`;

function createRouteSeedsIsolationPlugin() {
  const SUFFIX = "?destination-seeds-only";
  return {
    name: "cadence-isolate-route-destination-seeds",
    apply: "build",
    resolveId(source, importer) {
      if (!source.endsWith(SUFFIX) || !importer) return null;
      const cleanImporter = importer.split("?", 1)[0];
      const base = source.slice(0, -SUFFIX.length);
      return path.resolve(path.dirname(cleanImporter), base) + SUFFIX;
    },
    load(id) {
      if (!id.endsWith(SUFFIX)) return null;
      const filePath = id.slice(0, -SUFFIX.length);
      const source = fs.readFileSync(filePath, "utf8");
      const routesIdx = source.indexOf("export const routes");
      const seedsIdx = source.indexOf("export const destinationSeeds");
      if (routesIdx === -1 || seedsIdx === -1 || seedsIdx < routesIdx) {
        return source;
      }
      return `${source.slice(0, routesIdx)}\n${source.slice(seedsIdx)}`;
    },
    transform: {
      order: "post",
      handler(code, id) {
        const normalized = id.replace(/\\/g, "/").split("?", 1)[0];
        if (!normalized.endsWith("/src/router/workspaceDestinations.ts")) {
          return null;
        }
        const next = code.replace(
          /(\bfrom\s+["'])(\.\/routes\/[^"']+\.ts)(["'])/g,
          `$1$2${SUFFIX}$3`
        );
        return next === code ? null : { code: next, map: null };
      },
    },
  };
}

export default defineConfig({
  base: process.env.VITE_BASE_PATH || "/cadence-clinical/",
  plugins: [
    vue(),
    createRouteSeedsIsolationPlugin(),
    createThemeBootstrapPlugin(),
    createSameOriginApiInDevPlugin({
      rootDir: __dirname,
      devPort: DEV_PORT,
      loadEnv,
    }),
    (() => {
      let resolvedBase = "/cadence-clinical/";
      let resolvedOutDir = "dist";
      let resolvedCsp = buildWebCspContent();
      return {
        name: "html-transform",
        configResolved(resolved) {
          resolvedBase = resolved.base || "/cadence-clinical/";
          resolvedOutDir = resolved.build?.outDir || "dist";
          resolvedCsp = buildWebCspContent({
            mode: resolved.mode,
            isProduction: Boolean(resolved.isProduction),
            env: resolveMergedViteEnv(resolved, __dirname, loadEnv),
          });
        },
        transformIndexHtml: {
          order: "post",
          handler(html) {
            const title = process.env.VITE_APP_TITLE || "Cadence Clinical";
            const transformed = html.replace(/%VITE_APP_TITLE%/g, title);
            const withRecovery = IS_E2E_BUILD
              ? transformed.replace(
                  "</title>",
                  `</title>\n    <script src="${resolvedBase}e2e-boot-recovery.js"></script>`
                )
              : transformed;
            return injectHoistedWebCspMeta(withRecovery, resolvedCsp);
          },
        },
        configureServer(server) {
          server.middlewares.use((req, res, next) => {
            const cleanPath = (req.url || "").split("?")[0];
            if (
              cleanPath === "/silent-check-sso.html" ||
              cleanPath ===
                `${resolvedBase.replace(/\/?$/, "/")}silent-check-sso.html`
            ) {
              const ssoSrcPath = path.resolve(
                __dirname,
                "public/silent-check-sso.html"
              );
              if (fs.existsSync(ssoSrcPath)) {
                const rawHtml = fs.readFileSync(ssoSrcPath, "utf8");
                res.statusCode = 200;
                res.setHeader("Content-Type", "text/html; charset=utf-8");
                res.end(injectHoistedWebCspMeta(rawHtml, resolvedCsp));
                return;
              }
            }
            next();
          });
        },
        generateBundle() {
          if (!IS_E2E_BUILD) return;
          this.emitFile({
            type: "asset",
            fileName: "e2e-boot-recovery.js",
            source: E2E_BOOT_RECOVERY_SCRIPT,
          });
        },
        writeBundle(outputOptions) {
          const rewriteUtf8FileInPlace = (filePath, transform) => {
            let fd;
            try {
              fd = fs.openSync(filePath, "r+");
              const rawContent = fs.readFileSync(fd, "utf8");
              const updatedBuffer = Buffer.from(transform(rawContent), "utf8");
              fs.ftruncateSync(fd, 0);
              let offset = 0;
              while (offset < updatedBuffer.length) {
                offset += fs.writeSync(
                  fd,
                  updatedBuffer,
                  offset,
                  updatedBuffer.length - offset,
                  offset
                );
              }
            } catch (err) {
              if (err?.code !== "ENOENT") {
                throw err;
              }
            } finally {
              if (fd !== undefined) {
                fs.closeSync(fd);
              }
            }
          };

          const outDir = outputOptions?.dir
            ? path.resolve(__dirname, outputOptions.dir)
            : path.resolve(__dirname, resolvedOutDir);
          const emittedIndexPath = path.join(outDir, "index.html");
          rewriteUtf8FileInPlace(emittedIndexPath, (rawIndexHtml) =>
            injectSubresourceIntegrity(rawIndexHtml, outDir, resolvedBase)
          );
          const emittedSsoPath = path.join(outDir, "silent-check-sso.html");
          rewriteUtf8FileInPlace(emittedSsoPath, (rawSsoHtml) =>
            injectHoistedWebCspMeta(rawSsoHtml, resolvedCsp)
          );
        },
        configurePreviewServer: configureVitePreviewTimeouts,
      };
    })(),
    createStripMockWorkerInProdPlugin(__dirname),
    createDemoFixturesPlugin(__dirname),
    createConstantFoldDemoModePlugin(__dirname),
  ],
  resolve: {
    alias: [
      ...createUiWorkspaceAliases(__dirname),
      { find: "@", replacement: path.resolve(__dirname, "./src") },
      {
        find: "pinia",
        replacement: path.resolve(__dirname, "node_modules/pinia"),
      },
      {
        find: /^vuedraggable$/,
        replacement: path.resolve(
          __dirname,
          "node_modules/vuedraggable/src/vuedraggable.js"
        ),
      },
      { find: "vue", replacement: path.resolve(__dirname, "node_modules/vue") },
    ],
  },
  server: {
    port: DEV_PORT,
    strictPort: true,
    proxy: LIVE_PROXY_RULES,
  },
  preview: {
    host: "::",
    ...(IS_E2E_LIVE_PROXY
      ? { proxy: LIVE_PROXY_RULES }
      : IS_E2E_BUILD
        ? { proxy: {} }
        : {}),
  },
  optimizeDeps: {
    entries: [
      "index.html",
      "tests/browser/observation.html",
      "../../packages/ui/index.js",
    ],
    include: ["ui > axe-core"],
  },
  build: {
    outDir: "dist",
    emptyOutDir: true,
    rollupOptions: {
      output: IS_E2E_BUILD
        ? {
            codeSplitting: false,
          }
        : {
            manualChunks(id) {
              const normalizedId = id.replace(/\\/g, "/");
              if (normalizedId.includes("vite/preload-helper")) {
                return "preload-helper";
              }
              if (
                /\/packages\/ui\/(?:session|callerScope)\.js(?:$|\?)/.test(
                  normalizedId
                ) ||
                /\/src\/auth\/sessionCoordinator\.js(?:$|\?)/.test(normalizedId)
              ) {
                return "ui-shell";
              }
              if (!normalizedId.includes("node_modules/")) {
                return undefined;
              }

              const pkgPath = normalizedId.slice(
                normalizedId.lastIndexOf("node_modules/") +
                  "node_modules/".length
              );

              if (
                pkgPath.startsWith("vue/") ||
                pkgPath.startsWith("@vue/") ||
                pkgPath.startsWith("vue-router/") ||
                pkgPath.startsWith("pinia/")
              ) {
                return "vendor-vue";
              }
              if (pkgPath.startsWith("keycloak-js/")) {
                return "vendor-auth";
              }
              // The typed OpenAPI client every API slice shares; its own vendor chunk keeps
              // third-party code out of the shared application chunks it would otherwise land in.
              if (pkgPath.startsWith("openapi-fetch/")) {
                return "vendor-openapi";
              }
              if (pkgPath.startsWith("@tanstack/query-core/")) {
                return "vendor-query";
              }
              if (
                pkgPath.startsWith("vuedraggable/") ||
                pkgPath.startsWith("sortablejs/")
              ) {
                return "vendor-vuedraggable";
              }
              return undefined;
            },
          },
    },
    chunkSizeWarningLimit: 1000,
  },
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: [path.resolve(__dirname, "./tests/setup.js")],
    exclude: [
      "**/node_modules/**",
      "**/dist/**",
      "**/tests/e2e/**",
      "**/tests/browser/**",
    ],
  },
});
