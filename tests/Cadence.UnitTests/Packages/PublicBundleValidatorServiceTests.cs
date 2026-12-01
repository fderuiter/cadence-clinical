using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

using Cadence.Deid;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Verifies <see cref="PublicBundleValidatorService"/> (<c>check public-bundle</c>): fail-closed bundle presence,
/// zero comment or pragma exemptions, rejection of national identifiers, unapproved emails, secrets, external assets,
/// executable local backend URLs, and missing or permissive Content-Security-Policy meta directives.
/// </summary>
public sealed class PublicBundleValidatorServiceTests : IDisposable
{
    private const string ValidCsp =
        "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; media-src 'self'; worker-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'\">";

    private static readonly string PrivateKeyHeader = "-----BEGIN " + "PRIVATE KEY-----";
    private static readonly string GitHubPat = "ghp_" + "0123456789abcdefghijklmnopqrstuvwxyz";

    private readonly string _dir = Directory.CreateTempSubdirectory("cadence-public-bundle-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ValidatePublicBundles_FailsClosed_WhenAnyRequiredBundleIsMissing()
    {
        Write("docs/.vitepress/dist/index.html", CleanHtml());
        Write("apps/web/dist/index.html", CleanHtml());

        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1);
    }

    [Fact]
    public void ValidatePublicBundles_Passes_OnCleanDocsWebAndSubjectPortalBundles()
    {
        SeedCleanBundles();
        Write("docs/.vitepress/dist/assets/LOCAL_DEV_ENVIRONMENT.md.abc123.js", "export const doc = 'Dev gateway http://localhost:8000 in prose';\n");
        Write("docs/.vitepress/dist/assets/chunks/@localSearchIndexroot.abc123.js", "export const idx = 'http://127.0.0.1:5432';\n");
        Write("docs/.vitepress/dist/guide.html", $"<!doctype html><html><head>{ValidCsp}</head><body><pre><code>curl https://images.unsplash.com/example.png http://localhost:8000</code></pre></body></html>\n");
        string inlineScriptHash = Convert.ToBase64String(SHA256.HashData("window.__VP_HASH__=1;"u8));
        Write("docs/.vitepress/dist/blog/index.html", $"<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self' 'sha256-{inlineScriptHash}'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; media-src 'self'; worker-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'\"></head><body><script>window.__VP_HASH__=1;</script></body></html>\n");
        Write("docs/.vitepress/dist/demo/index.html", CleanHtml());
        Write("docs/.vitepress/dist/demo/assets/manifest.js", "export const persona = 'designer.lead@example.com';\n");
        Write("docs/.vitepress/dist/subject-portal/index.html", CleanHtml());
        Write("apps/web/dist/assets/consent-diagram.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"><text>fderuiter@cadence.clinical</text></svg>\n");
        Write("apps/subject-portal/dist/assets/support.js", "export const supportEmail = 'coordinator@cadence-clinical.com';\n");

        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(0);
    }

    [Fact]
    public void ValidatePublicBundles_RejectsLocalhostUrlInStagedSubpathDemoChunk()
    {
        SeedCleanBundles();
        Write("docs/.vitepress/dist/subject-portal/index.html", CleanHtml());
        Write("docs/.vitepress/dist/subject-portal/assets/LOCAL_DEV_ENVIRONMENT.md.abc123.js", "export const api = 'http://localhost:8000';\n");

        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1);
    }

    [Fact]
    public void ScanBundleFile_IgnoresAllCommentAndPragmaExemptions()
    {
        SeedCleanBundles();
        Write(
            "apps/web/dist/assets/index.js",
            string.Join('\n',
                "const ssn = '000-12-3456'; // deid-ignore",
                "const mail = 'john.doe@example.com'; // deid: ignore",
                $"const key = '{PrivateKeyHeader}'; // pragma: allowlist secret",
                $"const pat = '{GitHubPat}'; // pragma: allowlist secret"));

        var findings = PublicBundleValidatorService.ScanBundleFile(
            "apps/web/dist/assets/index.js",
            "assets/index.js",
            File.ReadAllText(Path.Combine(_dir, "apps/web/dist/assets/index.js")),
            isDocsBundle: false);

        var categories = findings.Select(f => f.Category).ToArray();
        categories.Should().Contain(DetectorCategory.SsnNationalId);
        categories.Should().Contain("unapproved_email");
        categories.Should().Contain("secret");
        findings.Count(f => f.Category == "secret").Should().Be(2);
    }

    [Theory]
    [InlineData("<img src=\"https://images.unsplash.com/photo-1\">", "index.html", false)]
    [InlineData("<script src=\"https://cdn.jsdelivr.net/npm/vue@3\"></script>", "index.html", true)]
    [InlineData("<link rel=\"stylesheet\" href=\"//fonts.googleapis.com/css?family=Inter\">", "index.html", true)]
    public void ScanBundleFile_RejectsExternalHtmlAssets(string snippet, string fileName, bool isDocsBundle)
    {
        string html = $"<!doctype html><html><head>{ValidCsp}</head><body>{snippet}</body></html>";

        var findings = PublicBundleValidatorService.ScanBundleFile(fileName, fileName, html, isDocsBundle);

        findings.Select(f => f.Category).Should().Contain("external_asset");
    }

    [Fact]
    public void ScanBundleFile_RejectsExternalCssAndJsAssets()
    {
        var cssFindings = PublicBundleValidatorService.ScanBundleFile(
            "apps/web/dist/assets/app.css",
            "assets/app.css",
            ".hero { background-image: url('https://images.unsplash.com/photo-1'); }",
            isDocsBundle: false);

        var jsFindings = PublicBundleValidatorService.ScanBundleFile(
            "apps/web/dist/assets/app.js",
            "assets/app.js",
            "const ns='http://www.w3.org/2000/svg',diagram='https://images.unsplash.com/photo-1579684385127',remoteScript='https://evil-cdn.example/loader.js';",
            isDocsBundle: false);

        cssFindings.Select(f => f.Category).Should().Contain("external_asset");
        jsFindings.Count(f => f.Category == "external_asset").Should().Be(2);
    }

    [Fact]
    public void ScanBundleFile_RejectsExecutableLocalBackendUrlsInWebAndDocsRuntimeScripts()
    {
        var webFindings = PublicBundleValidatorService.ScanBundleFile(
            "apps/web/dist/assets/index.js",
            "assets/index.js",
            "const apiBase = 'http://localhost:8000/api';",
            isDocsBundle: false);

        var docsRuntimeFindings = PublicBundleValidatorService.ScanBundleFile(
            "docs/.vitepress/dist/assets/app.xyz.js",
            "assets/app.xyz.js",
            "fetch('http://127.0.0.1:8000/health');",
            isDocsBundle: true);

        var docsInlineScriptFindings = PublicBundleValidatorService.ScanBundleFile(
            "docs/.vitepress/dist/index.html",
            "index.html",
            $"<!doctype html><html><head>{ValidCsp}</head><body><script>fetch('http://0.0.0.0:8080');</script></body></html>",
            isDocsBundle: true);

        webFindings.Select(f => f.Category).Should().Contain("executable_local_url");
        docsRuntimeFindings.Select(f => f.Category).Should().Contain("executable_local_url");
        docsInlineScriptFindings.Select(f => f.Category).Should().Contain("executable_local_url");
    }

    [Theory]
    [InlineData("<!doctype html><html><head><title>No CSP</title></head><body></body></html>")]
    [InlineData("<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self' https:; media-src 'self'; worker-src 'self'; connect-src 'self'\"></head><body></body></html>")]
    [InlineData("<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self' 'unsafe-eval'; media-src 'self'; worker-src 'self'; connect-src 'self'\"></head><body></body></html>")]
    [InlineData("<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self'\"></head><body></body></html>")]
    [InlineData("<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self' 'unsafe-inline'; media-src 'self'; worker-src 'self'; connect-src 'self'\"></head><body></body></html>")]
    [InlineData("<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self' 'unsafe-hashes'; media-src 'self'; worker-src 'self'; connect-src 'self'\"></head><body></body></html>")]
    [InlineData("<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self' blob:; media-src 'self'; worker-src 'self'; connect-src 'self'\"></head><body></body></html>")]
    [InlineData("<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self'; media-src 'self' blob:; worker-src 'self' blob:; connect-src 'self'; frame-src 'self' data:\"></head><body></body></html>")]
    [InlineData("<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self'; media-src 'self'; worker-src 'self'; connect-src 'self' http://localhost:8080\"></head><body></body></html>")]
    public void ScanBundleFile_RejectsMissingOrPermissiveCspHeaders(string html)
    {
        var findings = PublicBundleValidatorService.ScanBundleFile("apps/web/dist/index.html", "index.html", html, isDocsBundle: false);

        findings.Select(f => f.Category).Should().Contain("csp_policy");
    }

    [Theory]
    [InlineData("<!doctype html><html><head><script type=\"module\" src=\"/assets/app.js\"></script>" + ValidCsp + "</head><body></body></html>")]
    [InlineData("<!doctype html><html><head><link rel=\"modulepreload\" href=\"/assets/chunk.js\">" + ValidCsp + "</head><body></body></html>")]
    [InlineData("<!doctype html><html><head>" + ValidCsp + "</head><body><input type=\"range\" oninput=\"this.dataset.touched='true'\"></body></html>")]
    [InlineData("<!doctype html><html><head>" + ValidCsp + "</head><body><button type=\"button\" onclick=\"closePanel()\">x</button></body></html>")]
    public void ScanBundleFile_RejectsTrailingCspMetaOrInlineEventAttributes(string html)
    {
        var findings = PublicBundleValidatorService.ScanBundleFile(
            "docs/.vitepress/dist/index.html",
            "index.html",
            html,
            isDocsBundle: true);

        findings.Select(f => f.Category).Should().Contain("csp_policy");
    }

    [Fact]
    public void ScanBundleFile_AllowsEscapedCodeExamplesAndQuotedAttributesWithoutInlineEventFalsePositives()
    {
        string html =
            $"<!doctype html><html><head>{ValidCsp.Replace("connect-src 'self'", "connect-src 'self'; frame-src 'self' blob:", StringComparison.Ordinal)}</head>" +
            "<body><pre><code><button onclick=\"alert(1)\">Example</button></code></pre>" +
            "<button type=\"button\" title=\"Toggle on=true\" data-on-click=\"noop\">Safe</button></body></html>";

        var findings = PublicBundleValidatorService.ScanBundleFile(
            "docs/.vitepress/dist/guide.html",
            "guide.html",
            html,
            isDocsBundle: true);

        findings.Should().BeEmpty();
    }

    [Fact]
    public void ScanBundleFile_HandlesLargePunctuatedPayloadsAndUrlEmbeddedEmailsLinearly()
    {
        string densePayload = string.Concat(Enumerable.Repeat("abc+def-ghi.jkl%20", 12_000));
        string html = $"<!doctype html><html><head>{ValidCsp}</head><body><pre><code>{densePayload}</code></pre><p>mailto:https://leak.user@unapproved-domain.org/profile</p></body></html>";

        var findings = PublicBundleValidatorService.ScanBundleFile("docs/.vitepress/dist/spec.html", "spec.html", html, isDocsBundle: true);

        findings.Select(f => f.Category).Should().Contain("unapproved_email");
    }

    [Fact]
    public void ValidatePublicBundles_RejectsAxeCoreContaminationAcrossAppAndStagedBundles()
    {
        SeedCleanBundles();
        Write("apps/web/dist/assets/axe-B12345.js", "export const audit = () => {};\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1);

        var inlineAxeFindings = PublicBundleValidatorService.ScanBundleFile(
            "apps/web/dist/assets/vendor.js",
            "assets/vendor.js",
            "window.axe={};axe._audit={};axe._tree=[];",
            isDocsBundle: false);
        inlineAxeFindings.Select(f => f.Category).Should().Contain("bundle_contamination");
    }

    [Fact]
    public void ValidatePublicBundles_RejectsKeycloakInStagedDemosWhileAllowingNonDemoApps()
    {
        SeedCleanBundles();
        Write("apps/web/dist/assets/vendor-auth-abc123.js", "export const kc = 'KeycloakAdapter';\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(0,
            "non-demo production builds legitimately include keycloak-js for PKCE S256 login");

        Write("docs/.vitepress/dist/demo/index.html", CleanHtml());
        Write("docs/.vitepress/dist/demo/assets/vendor-auth-abc123.js", "export const kc = 1;\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1);

        Directory.Delete(Path.Combine(_dir, "docs/.vitepress/dist/demo"), recursive: true);
        Write("apps/web/dist/assets/demo-router.js", "export const err = 'DEMO_UNMOCKED_ENDPOINT';\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1,
            "standalone demo bundles detected via DEMO_UNMOCKED_ENDPOINT must also reject keycloak-js chunks");

        File.Delete(Path.Combine(_dir, "apps/web/dist/assets/vendor-auth-abc123.js"));
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(0);

        Write("apps/web/dist/mockServiceWorker.js", "self.addEventListener('fetch', () => {});\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1,
            "retired mockServiceWorker.js scripts must fail public-bundle contamination checks");
    }

    [Fact]
    public void ValidatePublicBundles_RejectsKeycloakInSubjectPortalStagedDemoAndForbiddenPreloads()
    {
        SeedCleanBundles();
        Write("docs/.vitepress/dist/subject-portal/index.html", CleanHtml());
        Write("docs/.vitepress/dist/subject-portal/assets/keycloak-xyz987.js", "export default function Keycloak() {}\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1);

        var preloadFindings = PublicBundleValidatorService.ScanBundleFile(
            "docs/.vitepress/dist/demo/index.html",
            "demo/index.html",
            $"<!doctype html><html><head>{ValidCsp}<link rel=\"modulepreload\" href=\"/cadence-clinical/demo/assets/vendor-media-123.js\"></head><body></body></html>",
            isDocsBundle: false,
            isDemoBundle: true);
        preloadFindings.Select(f => f.Category).Should().Contain("bundle_preload");
    }

    [Fact]
    public void ValidatePublicBundles_EnforcesStagedDemoColdBootAndSubjectPortalByteBudgets()
    {
        SeedCleanBundles();
        Write(
            "docs/.vitepress/dist/demo/index.html",
            $"<!doctype html><html><head>{ValidCsp}<link rel=\"modulepreload\" href=\"/cadence-clinical/demo/assets/vendor-big.js\"></head><body><script type=\"module\" src=\"/cadence-clinical/demo/assets/index.js\"></script></body></html>\n");
        Write("docs/.vitepress/dist/demo/assets/index.js", "console.log('boot');\n");
        Write("docs/.vitepress/dist/demo/assets/vendor-big.js", new string('a', (int)PublicBundleValidatorService.MaxDemoColdBootRawBytes));

        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1,
            "staged /demo/ cold-boot raw bytes over 1.35 MiB must fail closed");

        Directory.Delete(Path.Combine(_dir, "docs/.vitepress/dist/demo"), recursive: true);
        Write("docs/.vitepress/dist/subject-portal/index.html", CleanHtml());
        Write("docs/.vitepress/dist/subject-portal/assets/index.js", new string('b', (int)PublicBundleValidatorService.MaxSubjectPortalAssetsRawBytes));

        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1,
            "staged /subject-portal/assets/ volume over 920 KiB must fail closed");
    }

    [Fact]
    public void ScanBundleFile_RejectsDisallowedEmojiGlyphsInAppAndStagedDemoBundles()
    {
        var webFindings = PublicBundleValidatorService.ScanBundleFile(
            "apps/web/dist/assets/index.js",
            "assets/index.js",
            "export const badge = \"\U0001F512 Held\";\n",
            isDocsBundle: false);
        webFindings.Select(f => f.Category).Should().Contain("emoji_glyph");

        var legalBannerFindings = PublicBundleValidatorService.ScanBundleFile(
            "docs/.vitepress/dist/assets/style.css",
            "assets/style.css",
            "/*! MIT License | \u00A9 Vendor, Inc. */\n",
            isDocsBundle: true);
        legalBannerFindings.Select(f => f.Category).Should().NotContain("emoji_glyph");

        var emojiCopyrightFindings = PublicBundleValidatorService.ScanBundleFile(
            "docs/.vitepress/dist/assets/style.css",
            "assets/style.css",
            ".badge::before { content: \"\u00A9\uFE0F\"; }\n",
            isDocsBundle: true);
        emojiCopyrightFindings.Select(f => f.Category).Should().Contain("emoji_glyph");

        SeedCleanBundles();
        Write("apps/subject-portal/dist/assets/tasks.js", "export const done = \"\U0001F389 Done\";\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1,
            "Unicode emoji glyphs in built application bundles must fail public-bundle");
    }

    [Fact]
    public void ValidatePublicBundles_EnforcesStandaloneWebAndSubjectPortalColdBootBudgets()
    {
        // 1. Standalone apps/web/dist transitive static ESM import closure exceeding MaxWebColdBootRawBytes fails closed.
        SeedCleanBundles();
        Write(
            "apps/web/dist/index.html",
            $"<!doctype html><html><head>{ValidCsp}</head><body><script type=\"module\" src=\"/assets/entry.js\"></script></body></html>\n");
        Write("apps/web/dist/assets/entry.js", "import './shared-chunk.js';\nconsole.log('web boot');\n");
        Write("apps/web/dist/assets/shared-chunk.js", "export const payload = '" + new string('x', (int)PublicBundleValidatorService.MaxWebColdBootRawBytes) + "';\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1,
            "standalone apps/web/dist cold-boot raw bytes over MaxWebColdBootRawBytes across transitive static imports must fail closed");

        // Lazy non-imported chunks in apps/web/dist do not inflate cold-boot closure when cold-boot entry is small.
        Write("apps/web/dist/assets/shared-chunk.js", "export const payload = 'small';\n");
        Write("apps/web/dist/assets/lazy-route.js", "export const lazyView = '" + new string('y', (int)PublicBundleValidatorService.MaxWebColdBootRawBytes) + "';\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(0,
            "lazy route chunks outside the static cold-boot closure must not trip the cold-boot budget");

        // 2. Standalone apps/web/dist incompressible payload under raw cap but exceeding MaxWebColdBootGzipBytes fails closed.
        string incompressibleWebJs = BuildIncompressibleJsPayload((int)PublicBundleValidatorService.MaxWebColdBootGzipBytes + 16_384);
        incompressibleWebJs.Length.Should().BeLessThan((int)PublicBundleValidatorService.MaxWebColdBootRawBytes);
        Write("apps/web/dist/assets/shared-chunk.js", incompressibleWebJs);
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1,
            "standalone apps/web/dist cold-boot gzip bytes over MaxWebColdBootGzipBytes must fail closed");

        // Reset apps/web/dist to clean budget.
        Write("apps/web/dist/assets/shared-chunk.js", "export const payload = 'ok';\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(0);

        // 3. Standalone apps/subject-portal/dist (/subject-portal/assets/...) exceeding MaxSubjectPortalColdBootRawBytes fails closed.
        Write(
            "apps/subject-portal/dist/index.html",
            $"<!doctype html><html><head>{ValidCsp}<link rel=\"stylesheet\" href=\"/subject-portal/assets/portal.css\"></head><body><script type=\"module\" src=\"/subject-portal/assets/index.js\"></script></body></html>\n");
        Write("apps/subject-portal/dist/assets/portal.css", "body { margin: 0; }\n");
        Write("apps/subject-portal/dist/assets/index.js", "export const boot = '" + new string('z', (int)PublicBundleValidatorService.MaxSubjectPortalColdBootRawBytes) + "';\n");
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1,
            "standalone apps/subject-portal/dist cold-boot raw bytes over MaxSubjectPortalColdBootRawBytes must fail closed");

        // 4. Standalone apps/subject-portal/dist under raw cap but exceeding MaxSubjectPortalColdBootGzipBytes fails closed.
        string incompressiblePortalJs = BuildIncompressibleJsPayload((int)PublicBundleValidatorService.MaxSubjectPortalColdBootGzipBytes + 16_384);
        incompressiblePortalJs.Length.Should().BeLessThan((int)PublicBundleValidatorService.MaxSubjectPortalColdBootRawBytes);
        Write("apps/subject-portal/dist/assets/index.js", incompressiblePortalJs);
        PublicBundleValidatorService.ValidatePublicBundles(_dir).Should().Be(1,
            "standalone apps/subject-portal/dist cold-boot gzip bytes over MaxSubjectPortalColdBootGzipBytes must fail closed");
    }

    private static string BuildIncompressibleJsPayload(int targetEntropyBytes)
    {
        byte[] raw = new byte[targetEntropyBytes];
        Span<byte> counter = stackalloc byte[4];
        int offset = 0;
        int blockIndex = 0;
        while (offset < raw.Length)
        {
            BitConverter.TryWriteBytes(counter, blockIndex++);
            byte[] digest = SHA256.HashData(counter);
            int toCopy = Math.Min(digest.Length, raw.Length - offset);
            Buffer.BlockCopy(digest, 0, raw, offset, toCopy);
            offset += toCopy;
        }

        // Replace '+' and '/' with '_' and '-' so the deterministic high-entropy stream cannot synthesize email-like '@' or URL patterns.
        string token = Convert.ToBase64String(raw).Replace('+', '_').Replace('/', '-').TrimEnd('=');
        return $"export const entropy = '{token}';\n";
    }

    private void SeedCleanBundles()
    {
        Write("docs/.vitepress/dist/index.html", CleanHtml());
        Write("apps/web/dist/index.html", CleanHtml());
        Write("apps/subject-portal/dist/index.html", CleanHtml());
    }

    private static string CleanHtml() =>
        $"<!doctype html><html><head>{ValidCsp}</head><body><script src=\"/assets/app.js\"></script></body></html>\n";

    private void Write(string relativePath, string content)
    {
        string path = Path.Combine(_dir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
