#!/usr/bin/env node
/*
 * Load the paywalled meetup details from the private store into the backend.
 *
 *   PUT /api/admin/reports/{slug}               { payload, transcript }   (X-Api-Key)
 *   PUT /api/admin/reports/{slug}/files/{name}  raw image bytes           (X-Api-Key)
 *
 * The store is TEAMLEADS_PRIVATE_DIR (default /Users/sbelyaev/repos/teamleads-private),
 * laid out by scripts/split-reports.mjs: events/<slug>.json, audio/<slug>.transcript.json,
 * files/<slug>/<name>.
 *
 * Usage (from landing-main/):
 *   node scripts/upload-reports.mjs --dry-run
 *   ADMIN_API_KEY=… node scripts/upload-reports.mjs --api http://127.0.0.1:5080
 *   node scripts/upload-reports.mjs --api https://teamleads.kz --key … --only meetup-2026-12-24
 *
 * Defaults to the local backend on purpose: pointing it at production is a deliberate act.
 * Re-running is safe – each PUT replaces the stored copy.
 */
import { readFileSync, existsSync, readdirSync } from 'node:fs';
import { join, extname } from 'node:path';

const args = process.argv.slice(2);
const opt = (name, def) => (args.includes(name) ? args[args.indexOf(name) + 1] : def);
const DRY = args.includes('--dry-run');
const API = opt('--api', 'http://127.0.0.1:5080').replace(/\/+$/, '');
const KEY = opt('--key', process.env.ADMIN_API_KEY || '');
const ONLY = opt('--only', null);
const PRIVATE = process.env.TEAMLEADS_PRIVATE_DIR || '/Users/sbelyaev/repos/teamleads-private';

const TYPES = { '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.png': 'image/png', '.webp': 'image/webp' };

if (!DRY && !KEY) { console.error('✗ no admin key: pass --key or set ADMIN_API_KEY'); process.exit(2); }

const eventsDir = join(PRIVATE, 'events');
if (!existsSync(eventsDir)) { console.error(`✗ no private store at ${eventsDir}`); process.exit(2); }

const slugs = readdirSync(eventsDir).filter(f => f.endsWith('.json')).map(f => f.slice(0, -5)).sort()
  .filter(s => !ONLY || s === ONLY);
if (ONLY && !slugs.length) { console.error(`✗ ${ONLY} is not in the private store`); process.exit(2); }

async function put(path, body, type) {
  if (DRY) { console.log(`[dry-run] PUT ${API}${path} (${type}, ${body.length} bytes)`); return; }
  const res = await fetch(`${API}${path}`, { method: 'PUT', headers: { 'X-Api-Key': KEY, 'Content-Type': type }, body });
  if (!res.ok) throw new Error(`PUT ${path} → ${res.status} ${await res.text().catch(() => '')}`.trim());
}

let reports = 0, files = 0, failed = 0;
for (const slug of slugs) {
  try {
    const payload = JSON.parse(readFileSync(join(eventsDir, `${slug}.json`), 'utf8'));
    const tPath = join(PRIVATE, 'audio', `${slug}.transcript.json`);
    const transcript = existsSync(tPath) ? JSON.parse(readFileSync(tPath, 'utf8')) : null;
    if (transcript) { delete transcript.text; delete transcript.audio; }
    await put(`/api/admin/reports/${encodeURIComponent(slug)}`,
      Buffer.from(JSON.stringify({ payload, transcript })), 'application/json');
    reports++;

    const fDir = join(PRIVATE, 'files', slug);
    if (existsSync(fDir)) {
      for (const name of readdirSync(fDir).sort()) {
        const type = TYPES[extname(name).toLowerCase()];
        if (!type) { console.warn(`! skipped ${slug}/${name}: not an image type the backend accepts`); continue; }
        await put(`/api/admin/reports/${encodeURIComponent(slug)}/files/${encodeURIComponent(name)}`,
          readFileSync(join(fDir, name)), type);
        files++;
      }
    }
    console.log(`✓ ${slug}${transcript ? ' + transcript' : ''}`);
  } catch (e) {
    failed++;
    console.error(`✗ ${slug}: ${e.message}`);
  }
}

console.log(`${DRY ? '[dry-run] ' : ''}reports: ${reports}, files: ${files}, failed: ${failed} → ${API}`);
process.exit(failed ? 1 : 0);
