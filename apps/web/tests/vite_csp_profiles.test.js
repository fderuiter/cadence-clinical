import fs from "fs";
import os from "os";
import path from "path";
import { describe, expect, it } from "vitest";
import viteConfig, {
  buildWebCspContent,
  computeSha384Sri,
  injectHoistedWebCspMeta,
  injectSubresourceIntegrity,
  resolveWebOidcOrigin,
} from "../vite.config.js";

describe("apps/web mode-aware CSP profiles", () => {
  it("enables xfwd and changeOrigin on the /api gateway proxy route", () => {
    expect(viteConfig.server?.proxy?.["/api"]).toMatchObject({
      changeOrigin: true,
      secure: false,
      xfwd: true,
    });
  });
  it("emits strict same-origin + blob CSP with zero localhost tokens in demo mode even when VITE_KEYCLOAK_URL is set", () => {
    const csp = buildWebCspContent({
      mode: "demo",
      isProduction: true,
      env: {
        VITE_KEYCLOAK_URL: "http://127.0.0.1:8080/",
      },
    });

    expect(csp).toContain("script-src 'self'");
    expect(csp).toContain("media-src 'self' blob:");
    expect(csp).toContain("worker-src 'self'");
    expect(csp).not.toContain("worker-src 'self' blob:");
    expect(csp).toContain("connect-src 'self'");
    expect(csp).toContain("frame-src 'self' blob:");
    expect(csp).not.toContain("localhost");
    expect(csp).not.toContain("127.0.0.1");
    expect(csp).toContain("style-src 'self'");
    expect(csp).not.toContain("'unsafe-inline'");
    expect(csp).not.toMatch(
      /script-src[^;]*(?:unsafe-inline|unsafe-hashes|blob:|data:)/
    );
    expect(csp).not.toMatch(/frame-src[^;]*data:/);
  });

  it("includes configured VITE_KEYCLOAK_URL origin in connect-src and frame-src for non-demo builds", () => {
    expect(
      resolveWebOidcOrigin({
        mode: "production",
        isProduction: true,
        env: { VITE_KEYCLOAK_URL: "https://sso.cadence.example/auth/" },
      })
    ).toBe("https://sso.cadence.example");

    const prodWithOidc = buildWebCspContent({
      mode: "production",
      isProduction: true,
      env: { VITE_KEYCLOAK_URL: "https://sso.cadence.example/auth/" },
    });
    expect(prodWithOidc).toContain("worker-src 'self'");
    expect(prodWithOidc).not.toContain("worker-src 'self' blob:");
    expect(prodWithOidc).toContain(
      "connect-src 'self' https://sso.cadence.example"
    );
    expect(prodWithOidc).toContain(
      "frame-src 'self' blob: https://sso.cadence.example"
    );

    const devDefault = buildWebCspContent({
      mode: "development",
      isProduction: false,
      env: {},
    });
    expect(devDefault).toContain("style-src 'self' 'unsafe-inline'");
    expect(devDefault).toContain("connect-src 'self' http://localhost:8080");
    expect(devDefault).toContain(
      "frame-src 'self' blob: http://localhost:8080"
    );
  });

  it("hoists CSP meta immediately after <head> before all <script> and <link> tags", () => {
    const rawHtml = `<!doctype html>
<html>
  <head>
    <link rel="modulepreload" href="/assets/vendor.js" />
    <script type="module" src="/assets/index.js"></script>
    <meta http-equiv="Content-Security-Policy" content="default-src 'none'" />
  </head>
  <body><div id="app"></div></body>
</html>`;

    const transformed = injectHoistedWebCspMeta(
      rawHtml,
      buildWebCspContent({ mode: "demo", isProduction: true, env: {} })
    );

    const cspCount = (
      transformed.match(/http-equiv="Content-Security-Policy"/g) || []
    ).length;
    expect(cspCount).toBe(1);

    const cspIdx = transformed.indexOf('http-equiv="Content-Security-Policy"');
    const linkIdx = transformed.indexOf("<link");
    const scriptIdx = transformed.indexOf("<script");
    expect(cspIdx).toBeGreaterThan(0);
    expect(cspIdx).toBeLessThan(linkIdx);
    expect(cspIdx).toBeLessThan(scriptIdx);
  });

  it("WORK-NFR-715 / WORK-ADR-703: injects sha384 SRI and crossorigin=anonymous on emitted scripts (including theme-bootstrap.js) and stylesheets", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "cadence-sri-test-"));
    try {
      const assetsDir = path.join(tmpDir, "assets");
      fs.mkdirSync(assetsDir, { recursive: true });
      const bootstrapJs = "console.log('theme');\n";
      const entryJs = "export const ok = true;\n";
      const styleCss = "body { color: #111; }\n";
      fs.writeFileSync(path.join(tmpDir, "theme-bootstrap.js"), bootstrapJs);
      fs.writeFileSync(path.join(assetsDir, "index-abc.js"), entryJs);
      fs.writeFileSync(path.join(assetsDir, "index-abc.css"), styleCss);

      const rawHtml = `<!doctype html>
<html>
  <head>
    <script src="/cadence-clinical/theme-bootstrap.js"></script>
    <script type="module" crossorigin src="/cadence-clinical/assets/index-abc.js"></script>
    <link rel="stylesheet" crossorigin href="/cadence-clinical/assets/index-abc.css">
  </head>
  <body><div id="app"></div></body>
</html>`;

      const withSri = injectSubresourceIntegrity(
        rawHtml,
        tmpDir,
        "/cadence-clinical/"
      );

      expect(withSri).toContain(
        `src="/cadence-clinical/theme-bootstrap.js" integrity="${computeSha384Sri(bootstrapJs)}" crossorigin="anonymous"`
      );
      expect(withSri).toContain(
        `src="/cadence-clinical/assets/index-abc.js" integrity="${computeSha384Sri(entryJs)}" crossorigin="anonymous"`
      );
      expect(withSri).toContain(
        `href="/cadence-clinical/assets/index-abc.css" integrity="${computeSha384Sri(styleCss)}" crossorigin="anonymous"`
      );
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("rewrites emitted index.html and silent-check-sso.html in place via writeBundle and tolerates missing files", () => {
    const htmlTransformPlugin = (viteConfig.plugins || []).find(
      (plugin) => plugin && plugin.name === "html-transform"
    );
    expect(htmlTransformPlugin).toBeTruthy();

    htmlTransformPlugin.configResolved({
      base: "/cadence-clinical/",
      mode: "demo",
      isProduction: true,
      env: {},
      build: { outDir: "dist" },
    });

    const tmpDir = fs.mkdtempSync(
      path.join(os.tmpdir(), "cadence-write-bundle-test-")
    );
    try {
      // Tolerate missing index.html and silent-check-sso.html (ENOENT)
      expect(() =>
        htmlTransformPlugin.writeBundle({ dir: tmpDir })
      ).not.toThrow();

      const entryJs = "export const booted = true;\n";
      fs.mkdirSync(path.join(tmpDir, "assets"), { recursive: true });
      fs.writeFileSync(path.join(tmpDir, "assets/app.js"), entryJs, "utf8");
      fs.writeFileSync(
        path.join(tmpDir, "index.html"),
        '<!doctype html><html><head><script type="module" src="/cadence-clinical/assets/app.js"></script></head><body></body></html>',
        "utf8"
      );
      fs.writeFileSync(
        path.join(tmpDir, "silent-check-sso.html"),
        "<!doctype html><html><head></head><body></body></html>",
        "utf8"
      );

      htmlTransformPlugin.writeBundle({ dir: tmpDir });

      const rewrittenIndex = fs.readFileSync(
        path.join(tmpDir, "index.html"),
        "utf8"
      );
      expect(rewrittenIndex).toContain(
        `integrity="${computeSha384Sri(entryJs)}" crossorigin="anonymous"`
      );

      const rewrittenSso = fs.readFileSync(
        path.join(tmpDir, "silent-check-sso.html"),
        "utf8"
      );
      expect(rewrittenSso).toContain('http-equiv="Content-Security-Policy"');
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});
