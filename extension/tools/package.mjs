// Zero-dependency zip packager for the Fushi Study Bridge extension.
//
//   node tools/package.mjs
//
// Produces: dist/fushi-study-bridge-extension-v0.4.2.zip
//   archive root: fushi-study-bridge-extension/  (manifest.json directly inside)
// and dist/SHA256SUMS.txt.
//
// The zip is written from scratch with Node's zlib (raw deflate + CRC32), so
// there are no npm dependencies and no external `zip` binary requirement.
import { deflateRawSync } from 'node:zlib';
import { createHash } from 'node:crypto';
import { readFileSync, readdirSync, statSync, mkdirSync, writeFileSync, existsSync } from 'node:fs';
import { dirname, join, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const outDir = join(root, 'dist');
const ZIP_NAME = 'fushi-study-bridge-extension-v0.4.2.zip';
const outFile = join(outDir, ZIP_NAME);
const TOP = 'fushi-study-bridge-extension';

const SKIP_DIRS = new Set(['dist', 'node_modules', '.git', '__pycache__', '.cache']);
const SKIP_FILES = new Set(['.DS_Store', 'Thumbs.db', 'desktop.ini']);
const SKIP_SUFFIXES = ['.log', '.tmp', '.pyc'];

function collect(dir, out) {
  for (const name of readdirSync(dir).sort()) {
    const full = join(dir, name);
    const rel = relative(root, full).split(sep).join('/');
    const stat = statSync(full);
    if (stat.isDirectory()) {
      if (SKIP_DIRS.has(name)) continue;
      collect(full, out);
    } else {
      if (SKIP_FILES.has(name) || SKIP_SUFFIXES.some((s) => name.endsWith(s))) continue;
      out.push({ full, rel, stat });
    }
  }
  return out;
}

/* ---------------- CRC32 + zip writer ---------------- */

const CRC_TABLE = (() => {
  const table = new Uint32Array(256);
  for (let n = 0; n < 256; n += 1) {
    let c = n;
    for (let k = 0; k < 8; k += 1) c = (c & 1) ? (0xedb88320 ^ (c >>> 1)) : (c >>> 1);
    table[n] = c >>> 0;
  }
  return table;
})();

function crc32(buffer) {
  let crc = 0xffffffff;
  for (let i = 0; i < buffer.length; i += 1) crc = CRC_TABLE[(crc ^ buffer[i]) & 0xff] ^ (crc >>> 8);
  return (crc ^ 0xffffffff) >>> 0;
}

function dosDateTime(date) {
  const d = date instanceof Date && !isNaN(date.getTime()) ? date : new Date();
  const year = Math.max(1980, d.getFullYear());
  const dosTime = (d.getHours() & 0x1f) << 11 | (d.getMinutes() & 0x3f) << 5 | ((d.getSeconds() / 2) & 0x1f);
  const dosDate = ((year - 1980) & 0x7f) << 9 | ((d.getMonth() + 1) & 0x0f) << 5 | (d.getDate() & 0x1f);
  return { dosTime, dosDate };
}

function buildZip(entries) {
  const localParts = [];
  const centralParts = [];
  let offset = 0;

  for (const entry of entries) {
    const data = readFileSync(entry.full);
    const nameBytes = Buffer.from(entry.entryName, 'utf8');
    const compressed = deflateRawSync(data, { level: 9 });
    const checksum = crc32(data);
    const { dosTime, dosDate } = dosDateTime(entry.stat.mtime);
    const FLAGS = 0x0800; // UTF-8 file names
    const METHOD = 8; // deflate

    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt16LE(20, 4); // version needed
    local.writeUInt16LE(FLAGS, 6);
    local.writeUInt16LE(METHOD, 8);
    local.writeUInt16LE(dosTime, 10);
    local.writeUInt16LE(dosDate, 12);
    local.writeUInt32LE(checksum, 14);
    local.writeUInt32LE(compressed.length, 18);
    local.writeUInt32LE(data.length, 22);
    local.writeUInt16LE(nameBytes.length, 26);
    local.writeUInt16LE(0, 28); // extra length
    localParts.push(local, nameBytes, compressed);

    const central = Buffer.alloc(46);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt16LE(20, 4); // version made by
    central.writeUInt16LE(20, 6); // version needed
    central.writeUInt16LE(FLAGS, 8);
    central.writeUInt16LE(METHOD, 10);
    central.writeUInt16LE(dosTime, 12);
    central.writeUInt16LE(dosDate, 14);
    central.writeUInt32LE(checksum, 16);
    central.writeUInt32LE(compressed.length, 20);
    central.writeUInt32LE(data.length, 24);
    central.writeUInt16LE(nameBytes.length, 28);
    central.writeUInt16LE(0, 30); // extra
    central.writeUInt16LE(0, 32); // comment
    central.writeUInt16LE(0, 34); // disk number start
    central.writeUInt16LE(0, 36); // internal attrs
    central.writeUInt32LE(0, 38); // external attrs
    central.writeUInt32LE(offset, 42);
    centralParts.push(central, nameBytes);

    offset += local.length + nameBytes.length + compressed.length;
  }

  const centralSize = centralParts.reduce((sum, part) => sum + part.length, 0);
  const localSize = localParts.reduce((sum, part) => sum + part.length, 0);
  const eocd = Buffer.alloc(22);
  eocd.writeUInt32LE(0x06054b50, 0);
  eocd.writeUInt16LE(0, 4); // disk number
  eocd.writeUInt16LE(0, 6); // central dir start disk
  eocd.writeUInt16LE(entries.length, 8);
  eocd.writeUInt16LE(entries.length, 10);
  eocd.writeUInt32LE(centralSize, 12);
  eocd.writeUInt32LE(localSize, 16);
  eocd.writeUInt16LE(0, 20); // comment length

  return Buffer.concat([...localParts, ...centralParts, eocd]);
}

/* ---------------- main ---------------- */

const files = collect(root, []);
const entries = files.map((file) => ({ ...file, entryName: TOP + '/' + file.rel }));

// Sanity: the extension manifest must be at the archive's top folder.
if (!entries.some((e) => e.entryName === TOP + '/manifest.json')) {
  throw new Error('manifest.json missing at archive root');
}

mkdirSync(outDir, { recursive: true });
const zip = buildZip(entries);
writeFileSync(outFile, zip);
const sha256 = createHash('sha256').update(zip).digest('hex');
writeFileSync(join(outDir, 'SHA256SUMS.txt'), `${sha256}  ${ZIP_NAME}\n`);

console.log(`Wrote ${relative(root, outFile)}`);
console.log(`  entries: ${entries.length}`);
console.log(`  size:    ${(zip.length / 1024).toFixed(1)} KiB`);
console.log(`  sha256:  ${sha256}`);
console.log(`  root:    ${TOP}/manifest.json`);
if (!existsSync(join(root, 'README.md'))) console.warn('warning: README.md missing');
