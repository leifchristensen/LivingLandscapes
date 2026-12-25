#!/usr/bin/env node
// Checks and renders the master architecture document (Docs/architecture).
//
//   node Docs/architecture/render.mjs            check everything, then render every page to Docs/architecture/out/
//   node Docs/architecture/render.mjs --check    check only (writes nothing inside the repository)
//
// What "check" means:
//   1. Every tracked file under Source/, 1.7/, Languages/ and About/ is listed exactly once in files.md, every listed
//      file exists, and the page and box it is listed under exist. A new source file fails this until it is placed.
//   2. Every page passes Archify's own validation, including that every file a box cites exists in the last commit.
//
// The pages are drawn by Archify (https://github.com/tt-a1i/archify). Set ARCHIFY_HOME to its folder, or keep it in one
// of the places archifyHome() looks. Rendering needs a Chrome or Edge install; checking does not.

import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const git = (...args) => execFileSync('git', args, { cwd: here, encoding: 'utf8' }).trim();
const root = git('rev-parse', '--show-toplevel');
const rel = (p) => path.relative(root, p).split(path.sep).join('/');
const checkOnly = process.argv.includes('--check');
const pagesDir = path.join(here, 'pages');
const outDir = path.join(here, 'out');
const COVERED = ['Source/', '1.7/', 'Languages/', 'About/'];
const NOT_SOURCE = /\.(png|jpg|jpeg|psd|dll|pdb)$/i;

const problems = [];
const fail = (message) => problems.push(message);

function archifyHome() {
  // The maintainer keeps tools in a folder beside the main checkout; a worktree finds it through git's common folder.
  const mainCheckout = path.dirname(path.resolve(root, git('-C', root, 'rev-parse', '--git-common-dir')));
  const candidates = [
    process.env.ARCHIFY_HOME,
    path.join(root, 'tools', 'archify', 'archify'),
    path.join(mainCheckout, 'tools', 'archify', 'archify'),
    path.join(path.dirname(mainCheckout), 'LivingLandscapes-tools', 'archify', 'archify'),
  ].filter(Boolean);
  const found = candidates.find((dir) => fs.existsSync(path.join(dir, 'bin', 'archify.mjs')));
  if (!found) fail(`Archify not found, so the pages were not checked or drawn. Looked in: ${candidates.join('; ')}. Set ARCHIFY_HOME to the folder that holds bin/archify.mjs.`);
  return found ?? null;
}

// ---------- pages ----------
const pageFiles = fs.readdirSync(pagesDir).filter((f) => f.endsWith('.workflow.json')).sort();
const pages = new Map(); // page name -> { file, json, nodeIds }
for (const file of pageFiles) {
  const name = file.replace(/\.workflow\.json$/, '');
  let json;
  try {
    json = JSON.parse(fs.readFileSync(path.join(pagesDir, file), 'utf8'));
  } catch (error) {
    fail(`pages/${file}: not valid JSON (${error.message})`);
    continue;
  }
  pages.set(name, { file, json, nodeIds: new Set((json.nodes ?? []).map((n) => n.id)) });
}

// ---------- check 1: every file has a place ----------
const tracked = git('-C', root, 'ls-files', '--', ...COVERED).split('\n').filter((f) => f && !NOT_SOURCE.test(f));
const listed = new Map(); // path -> count
const filesTable = fs.readFileSync(path.join(here, 'files.md'), 'utf8').split(/\r?\n/);
for (const line of filesTable) {
  const cells = line.split('|').map((c) => c.trim());
  if (cells.length < 6 || !cells[1].startsWith('`')) continue; // | `path` | page | box | role |
  const file = cells[1].replace(/`/g, '');
  const [page, box] = [cells[2], cells[3].replace(/`/g, '')];
  listed.set(file, (listed.get(file) ?? 0) + 1);
  if (!pages.has(page)) fail(`files.md: ${file} is listed under page "${page}", which does not exist`);
  else if (!pages.get(page).nodeIds.has(box)) fail(`files.md: ${file} is listed under box "${box}", which page "${page}" does not have`);
}
const trackedSet = new Set(tracked);
for (const file of tracked) if (!listed.has(file)) fail(`not placed: ${file} is in the repository but not in files.md (give it a page and a box)`);
for (const [file, count] of listed) {
  if (!trackedSet.has(file)) fail(`files.md: ${file} is listed but is not a tracked file (moved or deleted?)`);
  if (count > 1) fail(`files.md: ${file} is listed ${count} times`);
}

// ---------- check 2 and rendering: Archify ----------
const home = archifyHome();
const cli = home ? path.join(home, 'bin', 'archify.mjs') : null;
const revision = git('rev-parse', 'HEAD');
// Node on some Windows machines reports device 0 from lstat, which Archify's safe-write check rejects; the shim evens it out.
const shim = path.join(here, 'fsdev-shim.cjs');
const env = { ...process.env, ARCHIFY_UPDATE_NOTICE_DISABLED: '1' };
if (process.platform === 'win32') env.NODE_OPTIONS = `${env.NODE_OPTIONS ?? ''} -r "${shim.split(path.sep).join('/')}"`.trim();

// The drawn pages are ours alone (git-ignored), and Archify will not overwrite its own earlier receipts: start clean.
if (!checkOnly) fs.rmSync(outDir, { recursive: true, force: true });
const buildDir = checkOnly ? fs.mkdtempSync(path.join(os.tmpdir(), 'll-architecture-')) : path.join(outDir, '.build');
fs.mkdirSync(buildDir, { recursive: true });

function archify(args) {
  const run = spawnSync(process.execPath, [cli, ...args, '--json'], { cwd: root, env, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  let receipt = null;
  try { receipt = JSON.parse(run.stdout); } catch { /* reported below */ }
  return { ok: run.status === 0 && receipt?.ok !== false, receipt, raw: `${run.stdout}\n${run.stderr}` };
}

let rendered = 0;
for (const [name, page] of home ? pages : []) {
  const candidate = structuredClone(page.json);
  candidate.meta = {
    ...candidate.meta,
    output: `Docs/architecture/out/${name}.html`,
  };
  // Archify checks every cited file against the last commit; a page that cites nothing (the overview) carries no pin.
  if ((candidate.nodes ?? []).some((n) => n.sources?.length)) {
    candidate.meta.repository = { url: 'https://github.com/leifchristensen/LivingLandscapes', provider: 'github', revision };
  }
  const candidatePath = path.join(buildDir, `${name}.json`);
  fs.writeFileSync(candidatePath, JSON.stringify(candidate, null, 1));
  const quality = candidate.meta.quality_profile ?? 'showcase';
  const target = checkOnly
    ? ['validate', 'workflow', candidatePath, '--repo-root', root, '--quality', quality]
    : ['finalize', 'workflow', rel(candidatePath), `Docs/architecture/out/${name}.html`, '--repo-root', root, '--quality', quality];
  const result = archify(target);
  if (result.ok) { rendered += 1; continue; }
  const diagnostics = result.receipt?.diagnostics ?? [];
  if (!diagnostics.length) fail(`pages/${page.file}: Archify failed without a diagnostic:\n${result.raw.slice(0, 1500)}`);
  for (const d of diagnostics.slice(0, 12)) fail(`pages/${page.file}: ${d.code}: ${d.message}`);
}
if (checkOnly) fs.rmSync(buildDir, { recursive: true, force: true });

// ---------- report ----------
console.log(`Master architecture document at ${revision.slice(0, 7)}: ${pages.size} pages, ${tracked.length} tracked files, ${listed.size} placed.`);
if (problems.length) {
  console.log(`\nFAIL: ${problems.length} problem(s)`);
  for (const p of problems) console.log(`  - ${p}`);
  process.exit(1);
}
console.log(checkOnly
  ? `PASS: every file has a place and all ${rendered} pages are valid.`
  : `PASS: ${rendered} pages rendered. Open ${path.join(outDir, 'index.html')}`);
