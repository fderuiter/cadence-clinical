import { readFileSync } from "node:fs";
import { join } from "node:path";
import process from "node:process";
import { gzipSync } from "node:zlib";

const maxBytes = 250_000;
let passed = true;

for (const app of ["web", "subject-portal"]) {
  const dist = `apps/${app}/dist`;
  const manifest = JSON.parse(
    readFileSync(join(dist, ".vite/manifest.json"), "utf8")
  );
  const html = readFileSync(join(dist, "index.html"), "utf8");
  const entries = Object.keys(manifest).filter(
    (key) => manifest[key].isEntry && key.endsWith(".html")
  );
  if (entries.length === 0)
    throw new Error(`${app} manifest has no HTML entrypoint.`);

  const assets = new Set();
  const visited = new Set();
  while (entries.length > 0) {
    const key = entries.pop();
    if (visited.has(key)) continue;
    visited.add(key);
    const chunk = manifest[key];
    if (!chunk)
      throw new Error(`${app} manifest references missing chunk ${key}.`);
    if (/\.[cm]?js$/.test(chunk.file)) assets.add(chunk.file);
    entries.push(...(chunk.imports ?? []));
  }

  for (const match of html.matchAll(/<script\b[^>]*\bsrc=["']([^"']+)["']/gi)) {
    const src = match[1];
    if (/^(?:[a-z][\w+.-]*:|\/\/)/i.test(src))
      throw new Error(`${app} initial script cannot be measured: ${src}`);
    const file = new URL(src, "https://cadence.invalid/").pathname.replace(
      /^\/(?:cadence-clinical\/|subject-portal\/)?/,
      ""
    );
    assets.add(file);
  }

  const bytes = [...assets].reduce(
    (total, file) => total + gzipSync(readFileSync(join(dist, file))).length,
    0
  );
  console.log(
    `${app} initial JavaScript: ${(bytes / 1_000).toFixed(3)} kB gzip (${bytes} bytes, ${assets.size} assets; budget < ${(maxBytes / 1_000).toFixed(0)} kB).`
  );
  if (bytes >= maxBytes) passed = false;
}

if (!passed) process.exitCode = 1;
