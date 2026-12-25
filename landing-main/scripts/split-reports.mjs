#!/usr/bin/env node
/*
 * Split meetup pages into a public teaser and a private payload.
 *
 * The repo is public, so the details of a meetup (participants, topics, opinions,
 * takeaways, chat threads, the audio URL, the transcript, the chat photos and the raw
 * report) must not live in it. They go to the private store, which the backend serves to
 * members with a session (scripts/upload-reports.mjs loads it into the database).
 *
 *   TEAMLEADS_PRIVATE_DIR (default /Users/sbelyaev/repos/teamleads-private)
 *     events/<slug>.json              private payload: { participants, topics, opinions, takeaways, chat, audio }
 *     audio/<slug>.transcript.json    { duration, segments }
 *     files/<slug>/<name>             chat photos (payload src → /api/reports/<slug>/files/<name>)
 *     events-reports/<slug>/…         raw report.md + photos
 *     audio-renames.tsv               old audio URL → new unguessable URL (copy the objects yourself)
 *
 * The page keeps only the teaser keys, copied verbatim (formatting and comments of the
 * kept blocks untouched): title, description, date, mainTopic, cardTitle, cardDesc, tags,
 * nextQuestions. Unknown keys are kept and reported, so nothing is silently lost.
 *
 * Usage (from landing-main/):
 *   node scripts/split-reports.mjs --dry-run     # print the plan, change nothing
 *   node scripts/split-reports.mjs               # do it
 *   node scripts/split-reports.mjs --only meetup-2026-12-24
 *
 * Idempotent: a page that has no private keys left is skipped; an audio URL that was
 * already renamed (it is in audio-renames.tsv) keeps its new name.
 */
import { readFileSync, writeFileSync, existsSync, mkdirSync, readdirSync, renameSync, cpSync, rmSync, statSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { dirname, join, basename } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));
const site = join(here, '..');
const repo = join(site, '..');
const PRIVATE = process.env.TEAMLEADS_PRIVATE_DIR || '/Users/sbelyaev/repos/teamleads-private';

const args = process.argv.slice(2);
const DRY = args.includes('--dry-run');
const only = args.includes('--only') ? args[args.indexOf('--only') + 1] : null;

const PUBLIC_KEYS = new Set(['title', 'description', 'date', 'mainTopic', 'cardTitle', 'cardDesc', 'tags', 'nextQuestions', 'draft', 'aliases', 'weight', 'slug', 'url', 'lastmod', 'sourceEvent']);
const PRIVATE_KEYS = new Set(['participants', 'topics', 'opinions', 'takeaways', 'chat', 'audio', 'transcript', 'chatUrl']);

const log = (...a) => console.log(DRY ? '[dry-run]' : '', ...a);

function mk(dir) { if (!DRY) mkdirSync(dir, { recursive: true }); }
function move(src, dst) {
  log('move', src.replace(repo + '/', ''), '→', dst);
  if (DRY) return;
  mkdirSync(dirname(dst), { recursive: true });
  try { renameSync(src, dst); }
  catch { cpSync(src, dst, { recursive: true }); rmSync(src, { recursive: true, force: true }); }
}

// YAML → JSON via Ruby's bundled Psych: no npm dependency, and it is the same YAML 1.1
// family Hugo reads. Only the private blocks are parsed; the public ones are copied as text.
function yamlToJson(text) {
  const out = execFileSync('ruby', ['-ryaml', '-rjson', '-e',
    'd = YAML.load(STDIN.read) || {}; puts JSON.generate(d)'], { input: text, encoding: 'utf8' });
  return JSON.parse(out);
}

// Split front matter into top-level key blocks. A block starts at a column-0 `key:` line
// and runs until the next one. Column-0 comment lines are dropped (they described the
// structured body, which is leaving).
function blocks(fm) {
  const res = [];
  let cur = null;
  for (const line of fm.split('\n')) {
    const m = line.match(/^([A-Za-z_][A-Za-z0-9_]*):/);
    if (m) { cur = { key: m[1], lines: [line] }; res.push(cur); continue; }
    if (/^#/.test(line)) continue;
    if (cur) cur.lines.push(line);
    else if (line.trim()) res.push({ key: null, lines: [line] });
  }
  return res;
}

const B62 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789';
function rand62(n) {
  let s = '';
  while (s.length < n) for (const b of randomBytes(n)) if (b < 248 && s.length < n) s += B62[b % 62];
  return s;
}

const renamesPath = join(PRIVATE, 'audio-renames.tsv');
const renames = new Map();
if (existsSync(renamesPath)) {
  for (const line of readFileSync(renamesPath, 'utf8').split('\n').slice(1)) {
    const [oldUrl, newUrl] = line.split('\t');
    if (oldUrl && newUrl) renames.set(oldUrl, newUrl);
  }
}
const knownNew = new Set(renames.values());

function renameAudio(slug, url) {
  if (!url) return url;
  if (knownNew.has(url)) return url;
  if (renames.has(url)) return renames.get(url);
  const m = url.match(/^(.*\/)([^/]+?)(\.[a-z0-9]+)$/i);
  if (!m) { console.warn('! audio URL not renamed (unexpected shape):', url); return url; }
  const next = `${m[1]}${slug}-${rand62(22)}${m[3]}`;
  renames.set(url, next); knownNew.add(next);
  log('audio', url, '→', next);
  return next;
}

const eventsDir = join(site, 'content', 'events');
const files = readdirSync(eventsDir).filter(f => /^meetup-.*\.md$/.test(f)).sort()
  .filter(f => !only || f === `${only}.md`);

let split = 0, skipped = 0, transcripts = 0, photoDirs = 0, reports = 0;

for (const f of files) {
  const slug = basename(f, '.md');
  const path = join(eventsDir, f);
  const text = readFileSync(path, 'utf8');
  const m = text.match(/^---\n([\s\S]*?)\n---\n?([\s\S]*)$/);
  if (!m) { console.warn('! no front matter, skipped:', f); continue; }
  const [, fm, body] = m;
  if (body.trim()) console.warn(`! ${f} has a body (${body.trim().length} chars) – kept on the page, review it by hand`);

  const bl = blocks(fm);
  const priv = bl.filter(b => b.key && PRIVATE_KEYS.has(b.key));
  const unknown = bl.filter(b => b.key && !PRIVATE_KEYS.has(b.key) && !PUBLIC_KEYS.has(b.key));
  for (const u of unknown) console.warn(`! ${f}: unknown key «${u.key}» kept on the public page – check it is not a detail`);

  if (!priv.length) { skipped++; continue; }

  const payload = yamlToJson(priv.map(b => b.lines.join('\n')).join('\n'));
  if (payload.audio) payload.audio = renameAudio(slug, payload.audio);
  for (const t of payload.chat?.threads ?? []) {
    for (const p of t.photos ?? []) {
      if (typeof p.src === 'string') p.src = `/api/reports/${slug}/files/${basename(p.src)}`;
    }
  }

  const keep = bl.filter(b => !(b.key && PRIVATE_KEYS.has(b.key)));
  const out = `---\n${keep.map(b => b.lines.join('\n').replace(/\n+$/, '')).join('\n')}\n---\n${body}`;

  log('split', f, '– private:', priv.map(b => b.key).join(', '));
  if (!DRY) {
    mkdirSync(join(PRIVATE, 'events'), { recursive: true });
    writeFileSync(join(PRIVATE, 'events', `${slug}.json`), JSON.stringify(payload, null, 2) + '\n');
    writeFileSync(path, out);
  }
  split++;
}

// Transcripts (text of the whole call). Peaks stay: a waveform is numbers, no words.
const audioDir = join(site, 'static', 'audio');
if (existsSync(audioDir)) {
  for (const f of readdirSync(audioDir).filter(f => f.endsWith('.transcript.json'))) {
    const slug = f.replace('.transcript.json', '');
    if (only && slug !== only) continue;
    move(join(audioDir, f), join(PRIVATE, 'audio', f));
    transcripts++;
  }
}

// Chat photos.
const imgDir = join(site, 'static', 'images', 'events');
if (existsSync(imgDir)) {
  for (const d of readdirSync(imgDir)) {
    if (only && d !== only) continue;
    if (!statSync(join(imgDir, d)).isDirectory()) continue;
    for (const f of readdirSync(join(imgDir, d))) move(join(imgDir, d, f), join(PRIVATE, 'files', d, f));
    if (!DRY) rmSync(join(imgDir, d), { recursive: true, force: true });
    photoDirs++;
  }
}

// Raw reports (2026/events-reports/<slug>/). The folder README stays in the repo.
const rawDir = join(repo, '2026', 'events-reports');
if (existsSync(rawDir)) {
  for (const d of readdirSync(rawDir).filter(d => d.startsWith('meetup-'))) {
    if (only && d !== only) continue;
    move(join(rawDir, d), join(PRIVATE, 'events-reports', d));
    reports++;
  }
}

if (!DRY && renames.size) {
  mk(PRIVATE);
  writeFileSync(renamesPath, 'old_url\tnew_url\n' + [...renames].map(([a, b]) => `${a}\t${b}`).join('\n') + '\n');
}

console.log(`${DRY ? '[dry-run] ' : ''}pages split: ${split}, already split: ${skipped}, transcripts moved: ${transcripts}, photo folders moved: ${photoDirs}, raw reports moved: ${reports}, audio renames: ${renames.size}`);
console.log(`private store: ${PRIVATE}`);
if (renames.size) console.log(`copy each audio object to its new name (see ${renamesPath}), then remove the old one`);
