#!/usr/bin/env node
// Fushi Study Bridge — 版本一致性检查 / 批量更新当前版本号。
//
//   node scripts/version.mjs check        # 校验代码、配置、测试与当前文档的版本一致
//   node scripts/version.mjs set 0.4.4    # 把当前版本号批量替换为 0.4.4（release 仍需补 CHANGELOG/证据/哈希）
//
// 单一事实来源：extension/manifest.json 的 version。CHANGELOG.md、历史测试证据
// 与 bridge/README.md 中的历史/说明性版本引用不自动改写，发布时人工核对。
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const manifestRel = 'extension/manifest.json';
const read = (rel) => fs.readFileSync(path.join(root, rel), 'utf8');
const current = () => JSON.parse(read(manifestRel)).version;
const semver = /^\d+\.\d+\.\d+$/;

// 这些文件里的当前版本号可以被批量替换；不含 CHANGELOG、bridge/README 与历史证据。
const BUMP_FILES = [
  '.github/ISSUE_TEMPLATE/bug_report.yml',
  'CONTRIBUTING.md',
  'README.md',
  'SECURITY.md',
  'bridge/Directory.Build.props',
  'bridge/src/FushiStudyBridge.Core/BridgeInfo.cs',
  'bridge/tests/FushiStudyBridge.Tests/OrchestratorTests.cs',
  'bridge/tests/FushiStudyBridge.Tests/WebSocketTests.cs',
  'bridge/tests/smoke.ps1',
  'docs/compliance.md',
  'docs/protocol.md',
  'extension/README.md',
  'extension/manifest.json',
  'extension/options/options.html',
  'extension/options/options.js',
  'extension/package.json',
  'extension/popup/popup.html',
  'extension/popup/popup.js',
  'extension/src/shared/constants.js',
  'extension/src/shared/protocol.js',
  'extension/tests/browser/mock-ws-server.mjs',
  'extension/tests/browser/run.mjs',
  'extension/tests/manifest.test.js',
  'extension/tests/protocol.test.js',
  'extension/tools/package.mjs',
  'tests/joint/e2e.mjs',
];

function check() {
  const version = current();
  if (!semver.test(version)) throw new Error(`extension/manifest.json version is not semver: ${version}`);
  const errors = [];
  const expectMatch = (rel, label, pattern) => {
    let text;
    try { text = read(rel); } catch (_err) { errors.push(`${rel}: missing file`); return; }
    const match = pattern.exec(text);
    if (!match) errors.push(`${rel}: ${label} not found`);
    else if (match[1] !== version) errors.push(`${rel}: ${label} is ${match[1]}, expected ${version}`);
  };
  const expectContains = (rel, needle) => {
    let text;
    try { text = read(rel); } catch (_err) { errors.push(`${rel}: missing file`); return; }
    if (!text.includes(needle)) errors.push(`${rel}: missing "${needle}"`);
  };

  expectMatch('extension/package.json', 'version', /"version"\s*:\s*"([^"]+)"/);
  expectMatch('bridge/Directory.Build.props', '<Version>', /<Version>([^<]+)<\/Version>/);
  expectMatch('bridge/src/FushiStudyBridge.Core/BridgeInfo.cs', 'Version const', /public const string Version = "([^"]+)"/);
  expectMatch('extension/src/shared/constants.js', 'VERSION', /var VERSION = '([^']+)'/);
  expectMatch('extension/src/shared/protocol.js', 'VERSION fallback', /var VERSION = \(C && C\.VERSION\) \|\| '([^']+)'/);
  expectMatch('extension/popup/popup.js', 'VERSION fallback', /var VERSION = C\.VERSION \|\| '([^']+)'/);
  expectMatch('extension/options/options.js', 'VERSION fallback', /var VERSION = C\.VERSION \|\| '([^']+)'/);
  expectMatch('extension/tools/package.mjs', 'ZIP_NAME', /const ZIP_NAME = 'fushi-study-bridge-extension-v([^']+)\.zip'/);
  expectMatch('extension/tests/browser/mock-ws-server.mjs', 'readyVersion default', /readyVersion = '([^']+)'/);
  expectMatch('extension/tests/browser/run.mjs', 'hello version assertion', /client\.hello\.version, '([^']+)'/);
  expectMatch('extension/tests/browser/run.mjs', 'ready version assertion', /state\.connection\.serverVersion, '([^']+)'/);
  expectMatch('extension/tests/manifest.test.js', 'manifest version assertion', /assert\.equal\(manifest\.version, '([^']+)'\)/);
  expectMatch('extension/tests/protocol.test.js', 'buildHello version assertion', /assert\.deepEqual\(P\.buildHello\(\), \{ type: 'hello', version: '([^']+)' \}\);/);

  for (const rel of ['extension/popup/popup.html', 'extension/options/options.html']) {
    const text = read(rel);
    const hits = [...text.matchAll(/v(\d+\.\d+\.\d+)/g)].map((m) => m[1]);
    if (!hits.includes(version)) errors.push(`${rel}: no v${version} literal`);
    for (const hit of hits) if (hit !== version) errors.push(`${rel}: v${hit} is not ${version}`);
  }
  expectContains('extension/README.md', `v${version}`);
  expectContains('extension/README.md', `fushi-study-bridge-extension-v${version}.zip`);
  expectContains('README.md', `fushi-study-bridge-v${version}.zip`);
  expectContains('README.md', `fushi-study-bridge-extension-v${version}.zip`);
  expectContains('docs/protocol.md', version);
  expectContains('docs/compliance.md', `v${version}`);
  expectContains('SECURITY.md', `v${version}`);
  expectContains('tests/joint/e2e.mjs', version);
  expectContains('CHANGELOG.md', `## [${version}]`);
  expectContains('CHANGELOG.md', `[${version}]:`);

  // 所有可批量替换文件里不应残留“上一版当前版本”的孤立引用（CHANGELOG/证据/README 由人工维护）。
  if (errors.length) {
    console.error(`FAIL version check (manifest=${version}):`);
    for (const err of errors) console.error('  - ' + err);
    process.exitCode = 1;
    return;
  }
  console.log(`OK version ${version} is consistent across code, config, tests and current docs.`);
}

function setVersion(next) {
  if (!semver.test(next)) throw new Error('new version must be x.y.z, got: ' + next);
  const old = current();
  if (old === next) { console.log('version unchanged: ' + old); return; }
  let changedFiles = 0;
  let changedHits = 0;
  for (const rel of BUMP_FILES) {
    const file = path.join(root, rel);
    const before = fs.readFileSync(file, 'utf8');
    const hits = before.split(old).length - 1;
    if (!hits) continue;
    const after = before.split(old).join(next);
    fs.writeFileSync(file, after, 'utf8');
    changedFiles++;
    changedHits += hits;
    console.log(`  ${rel}: ${hits}`);
  }
  console.log(`updated ${changedHits} occurrence(s) in ${changedFiles} file(s): ${old} -> ${next}`);
  console.log('next: manually update bridge/README.md, CHANGELOG.md, evidence files, extension icons/zips if needed, then run check + tests.');
}

const [command, arg] = process.argv.slice(2);
try {
  if (command === 'set') setVersion(arg || '');
  else if (!command || command === 'check') check();
  else {
    console.error('usage: node scripts/version.mjs check | set <x.y.z>');
    process.exitCode = 2;
  }
} catch (err) {
  console.error('FAIL:', err.message);
  process.exitCode = 1;
}
