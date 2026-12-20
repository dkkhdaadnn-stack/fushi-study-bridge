// Syntax-check every JavaScript file shipped in the extension with `node --check`.
// Usage: node tests/check-syntax.mjs
import { execFileSync } from 'node:child_process';
import { readdirSync, statSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const SKIP_DIRS = new Set(['node_modules', 'dist', '.git', 'artifacts', 'tmp']);

function walk(dir, out) {
  for (const name of readdirSync(dir)) {
    const full = join(dir, name);
    const stat = statSync(full);
    if (stat.isDirectory()) {
      if (!SKIP_DIRS.has(name)) walk(full, out);
    } else if (/\.(js|mjs|cjs)$/.test(name)) {
      out.push(full);
    }
  }
  return out;
}

const files = walk(root, []).sort();
let failed = 0;
for (const file of files) {
  try {
    execFileSync(process.execPath, ['--check', file], { stdio: 'pipe' });
    console.log('OK  ' + relative(root, file));
  } catch (err) {
    failed += 1;
    console.error('FAIL ' + relative(root, file));
    console.error(String(err.stderr || err.message || err));
  }
}
console.log(`\n${files.length - failed}/${files.length} JavaScript files passed node --check.`);
if (failed) process.exit(1);
