import { spawn, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const STATE = path.join(ROOT, '.verify');
const CACHE = path.join(STATE, 'passed.json');
const LOGS = path.join(STATE, 'logs');
const BIN = 'bin/Release/net10.0';
const GATES = 'dune/gates';
const FRONTEND = 'frontend';
const HAS_FRONTEND = existsSync(path.join(ROOT, FRONTEND, 'package.json'));
const HAS_PROMETHEUS = existsSync(path.join(ROOT, 'deploy/prometheus/prometheus.yml'));
const TEST_SCRIPT_FOLDERS = ['.github/scripts', '.agents/skills/verify-template/scripts'];

const USAGE = `Uso: node tools/verify.mjs [--all] [--fresh] [--only <paso>[,<paso>]]

Corre solo los pasos cuyas entradas cambiaron desde la última vez que pasaron en esta carpeta.
  --all     corre todos los pasos y toda la suite, aunque hayan pasado con el mismo código
  --fresh   como --all, y además borra lo recordado
  --only    corre solo esos pasos (más los que necesitan)`;

const NOT_CODE = [':(exclude)**/*.md', ':(exclude)**/*.html', ':(exclude)docs', `:(exclude)${GATES}`, ':(exclude)dune/node_modules', ':(exclude)dune/package.json', ':(exclude)dune/package-lock.json'];
const DOTNET = ['backend', 'dune', 'tools', 'TemplateApp.slnx', 'Directory.Build.props', 'global.json', '.editorconfig', '.config', ...NOT_CODE, ':(exclude)tools/verify.mjs'];
const PROJECT_FILES = [':(glob)**/*.csproj', ':(glob)**/*.props', ':(glob)**/*.targets', 'global.json', ':(glob)**/NuGet.config', ':(glob)**/nuget.config', ':(glob).config/dotnet-tools.json'];
const PRODUCT_CORE = [...DOTNET, ':(exclude)backend/Features', ':(exclude)dune/Dune.Analyzers.Tests', ':(exclude)tools'];
const EVERYTHING = ['.', ':(exclude).verify'];
const FRONTEND_CODE = [FRONTEND, `:(exclude)${FRONTEND}/e2e`];

const args = process.argv.slice(2);
if (args.includes('--help') || args.includes('-h')) {
  console.log(USAGE);
  process.exit(0);
}
const fresh = args.includes('--fresh');
const all = fresh || args.includes('--all');
const onlyIndex = args.indexOf('--only');
const only = onlyIndex >= 0 ? new Set(args[onlyIndex + 1].split(',')) : null;

function git(gitArgs) {
  const result = spawnSync('git', gitArgs, { cwd: ROOT, encoding: 'buffer', maxBuffer: 1 << 30 });
  if (result.status !== 0) throw new Error(`git ${gitArgs.join(' ')}: ${result.stderr}`);
  return result.stdout;
}

const fingerprints = new Map();
function fingerprint(pathspecs) {
  const key = pathspecs.join('\0');
  if (fingerprints.has(key)) return fingerprints.get(key);
  const hash = createHash('sha256');
  hash.update(git(['ls-files', '-s', '-z', '--', ...pathspecs]));
  hash.update(git(['diff', '--binary', '--no-ext-diff', '--', ...pathspecs]));
  for (const file of git(['ls-files', '--others', '--exclude-standard', '-z', '--', ...pathspecs]).toString().split('\0').filter(Boolean)) {
    hash.update(file);
    hash.update(readFileSync(path.join(ROOT, file)));
  }
  const value = hash.digest('hex');
  fingerprints.set(key, value);
  return value;
}

function features() {
  return readdirSync(path.join(ROOT, 'backend/Features'), { withFileTypes: true })
    .filter((entry) => entry.isDirectory())
    .map((entry) => entry.name);
}

function featureSpec(feature) {
  return [`backend/Features/${feature}`, ...NOT_CODE];
}

function contractsSpec() {
  return [':(glob)backend/Features/*/Contracts/**', ...NOT_CODE];
}

function hasCommand(command) {
  return spawnSync(command, ['version'], { encoding: 'utf8', shell: process.platform === 'win32' }).status === 0;
}

function findGitleaks() {
  if (process.env.GITLEAKS_BIN || hasCommand('gitleaks')) return true;
  const packages = path.join(process.env.LOCALAPPDATA ?? '', 'Microsoft/WinGet/Packages');
  if (!existsSync(packages)) return false;
  for (const folder of readdirSync(packages).filter((name) => name.startsWith('Gitleaks.Gitleaks_'))) {
    const binary = path.join(packages, folder, 'gitleaks.exe');
    if (existsSync(binary)) {
      process.env.GITLEAKS_BIN = binary;
      return true;
    }
  }
  return false;
}

function run(name, command, commandArgs, { cwd = ROOT, env = {} } = {}) {
  return new Promise((resolve) => {
    const log = path.join(LOGS, `${name}.log`);
    const chunks = [];
    const child = spawn(command, commandArgs, { cwd, env: { ...process.env, MSBUILDDISABLENODEREUSE: '1', ...env }, shell: process.platform === 'win32' });
    child.stdout.on('data', (data) => chunks.push(data));
    child.stderr.on('data', (data) => chunks.push(data));
    child.on('close', (code) => {
      const output = Buffer.concat(chunks).toString();
      writeFileSync(log, `$ ${command} ${commandArgs.join(' ')}\n${output}`);
      resolve({ ok: code === 0, output, log });
    });
  });
}

function npm(name, script, ...extra) {
  return run(name, 'npm', ['run', script, ...extra], { cwd: path.join(ROOT, FRONTEND) });
}

function promtool(name, ...promtoolArgs) {
  const image = readFileSync(path.join(ROOT, 'compose.yaml'), 'utf8').match(/prom\/prometheus:[^"\s]+/)[0];
  const rules = `${path.join(ROOT, 'deploy', 'prometheus')}:/etc/prometheus:ro`;
  return run(name, 'docker', ['run', '--rm', '--entrypoint', 'promtool', '--volume', rules, image, ...promtoolArgs]);
}

const RETRY_LIMIT = 20;

function failedTests(report) {
  if (!existsSync(report)) return null;
  const failed = new Set();
  for (const [tag] of readFileSync(report, 'utf8').matchAll(/<test\s[^>]*>/g)) {
    if (!/\sresult="Fail"/.test(tag)) continue;
    const type = /\stype="([^"]+)"/.exec(tag)?.[1];
    const method = /\smethod="([^"]+)"/.exec(tag)?.[1];
    if (!type || !method) return null;
    failed.add(`${type}.${method}`);
  }
  return [...failed];
}

async function runTests(name, dll, threads, filter) {
  const results = path.join(STATE, 'results');
  const report = `${name}.xml`;
  rmSync(path.join(results, report), { force: true });
  const reportArgs = ['--report-xunit-xml', '--report-xunit-xml-filename', report, '--results-directory', results];
  const first = await run(name, 'dotnet', [dll, '--max-threads', threads, ...filter, ...reportArgs]);
  if (first.ok) return first;
  const failed = failedTests(path.join(results, report));
  if (!failed || failed.length === 0 || failed.length > RETRY_LIMIT) return first;
  const retry = await run(`${name}-reintento`, 'dotnet', [dll, '--max-threads', '1', ...failed.flatMap((test) => ['--filter-method', test])]);
  const note = retry.ok
    ? `${failed.length} test(s) fallaron con la máquina cargada y pasaron solos: ${failed.join(', ')}`
    : `${failed.length} test(s) fallaron y siguen fallando solos: ${failed.join(', ')}`;
  const output = [first.output, '--- reintento ---', retry.output].join('\n');
  return { ok: retry.ok, output, log: retry.ok ? first.log : retry.log, note };
}

function gateTests() {
  return [
    ...readdirSync(path.join(ROOT, GATES))
      .filter((file) => file.endsWith('.test.mjs') && file !== 'check-frontend.test.mjs')
      .map((file) => `${GATES}/${file}`),
    ...TEST_SCRIPT_FOLDERS.filter((folder) => existsSync(path.join(ROOT, folder))).flatMap((folder) =>
      readdirSync(path.join(ROOT, folder)).filter((file) => file.endsWith('.test.mjs')).map((file) => `${folder}/${file}`),
    ),
  ];
}

function selectTests(passed) {
  const core = fingerprint(PRODUCT_CORE);
  const contracts = fingerprint(contractsSpec());
  const featureKeys = Object.fromEntries(features().map((feature) => [feature, fingerprint(featureSpec(feature))]));
  const record = { core, contracts, features: featureKeys };
  const previous = passed['backend-tests'];
  if (all || !previous || previous.core !== core || previous.contracts !== contracts) return { record, filter: [], scope: 'toda la suite' };
  const changed = Object.keys(featureKeys).filter((feature) => previous.features?.[feature] !== featureKeys[feature]);
  if (changed.length === 0) return { record, skip: true };
  return {
    record,
    filter: changed.flatMap((feature) => ['--filter-namespace', `TemplateApp.Features.${feature}*`]),
    scope: `solo ${changed.map((feature) => `Features/${feature}`).join(', ')}`,
  };
}

const CHEAP_GATES = ['check-comments', 'check-structure', 'check-runbooks', 'check-ci-timeouts', 'check-doc-paths', 'check-doc-names'];
const TESTS = ['backend-tests', 'dune-analyzer-tests', 'molde-tests', 'comment-verifier', 'check-codegen'];
const GATE_TEST_INPUTS = [
  GATES,
  ...TEST_SCRIPT_FOLDERS,
  'Directory.Build.props',
  'dune/Dune.props',
  'global.json',
  '.gitleaks.toml',
  'backend/Hosts',
  ':(glob)**/*.csproj',
  ':(exclude)dune/node_modules',
  `:(exclude)${GATES}/check-frontend.mjs`,
  `:(exclude)${GATES}/check-frontend.test.mjs`,
];

const FRONTEND_STEPS = [
  {
    name: 'frontend-npm-ci',
    waits: ['gate-tests', 'check-secrets'],
    inputs: [`${FRONTEND}/package.json`, `${FRONTEND}/package-lock.json`],
    needed: () => !existsSync(path.join(ROOT, FRONTEND, 'node_modules')),
    action: () => run('frontend-npm-ci', 'npm', ['ci', '--prefix', FRONTEND, '--no-audit', '--no-fund']),
  },
  {
    name: 'frontend-build',
    after: ['frontend-npm-ci'],
    inputs: FRONTEND_CODE,
    action: () => npm('frontend-build', 'build'),
  },
  {
    name: 'frontend-format',
    after: ['frontend-npm-ci'],
    waits: ['frontend-build'],
    inputs: [FRONTEND],
    action: () => npm('frontend-format', 'format:check'),
  },
  {
    name: 'frontend-tests',
    after: ['frontend-npm-ci'],
    waits: ['frontend-format'],
    inputs: FRONTEND_CODE,
    action: () => npm('frontend-tests', 'test', '--', '--watch=false'),
  },
  {
    name: 'check-frontend',
    after: ['frontend-npm-ci'],
    waits: ['frontend-tests'],
    inputs: [...FRONTEND_CODE, `${GATES}/check-frontend.mjs`, `${GATES}/check-frontend.test.mjs`],
    action: async () => {
      const tests = await run('check-frontend-test', 'node', ['--test', `${GATES}/check-frontend.test.mjs`]);
      return tests.ok ? run('check-frontend', 'node', [`${GATES}/check-frontend.mjs`, '--root', '.']) : tests;
    },
  },
];

const PROMETHEUS_STEPS = [
  {
    name: 'promtool',
    waits: ['gate-tests'],
    inputs: ['deploy/prometheus', 'compose.yaml'],
    action: async () => {
      const config = await promtool('promtool', 'check', 'config', '--lint-fatal', '/etc/prometheus/prometheus.yml');
      return config.ok ? promtool('promtool', 'test', 'rules', '/etc/prometheus/rules/slo-api.test.yml') : config;
    },
  },
];

const STEPS = [
  {
    name: 'npm-ci',
    inputs: ['dune/package.json', 'dune/package-lock.json'],
    needed: () => !existsSync(path.join(ROOT, 'dune/node_modules')),
    action: () => run('npm-ci', 'npm', ['ci', '--prefix', 'dune', '--no-audit', '--no-fund']),
  },
  {
    name: 'restore',
    inputs: PROJECT_FILES,
    action: () => run('restore', 'dotnet', ['restore', 'TemplateApp.slnx', '-nodeReuse:false', '-nologo', '-warnaserror:NU1903;NU1904']),
  },
  ...CHEAP_GATES.map((gate) => ({
    name: gate,
    after: ['npm-ci'],
    inputs: EVERYTHING,
    action: () => run(gate, 'node', [`${GATES}/${gate}.mjs`, ...(gate === 'check-comments' ? ['--root', '.'] : [])]),
  })),
  {
    name: 'build',
    after: ['restore'],
    waits: CHEAP_GATES,
    inputs: DOTNET,
    action: () => run('build', 'dotnet', ['build', 'TemplateApp.slnx', '--configuration', 'Release', '--no-restore', '-nologo', '-nodeReuse:false', '-clp:NoSummary;ErrorsOnly']),
  },
  {
    name: 'backend-tests',
    after: ['build'],
    inputs: DOTNET,
    tests: true,
    action: (filter) => runTests('backend-tests', `backend/Tests/${BIN}/TemplateApp.Tests.dll`, process.env.TEMPLATEAPP_TEST_THREADS ?? '4', filter),
  },
  {
    name: 'dune-analyzer-tests',
    after: ['build'],
    waits: ['backend-tests'],
    inputs: ['dune', 'Directory.Build.props', ...NOT_CODE],
    action: () => run('dune-analyzer-tests', 'dotnet', [`dune/Dune.Analyzers.Tests/${BIN}/Dune.Analyzers.Tests.dll`]),
  },
  {
    name: 'molde-tests',
    after: ['build'],
    waits: ['backend-tests'],
    inputs: ['tools', ':(exclude)tools/verify.mjs'],
    action: () => run('molde-tests', 'dotnet', [`tools/Molde.Tests/${BIN}/Molde.Tests.dll`]),
  },
  {
    name: 'comment-verifier',
    after: ['build'],
    waits: ['backend-tests'],
    inputs: [':(glob)**/*.cs', 'dune/Dune.CommentVerifier'],
    action: () => run('comment-verifier', 'dotnet', [`dune/Dune.CommentVerifier/${BIN}/Dune.CommentVerifier.dll`, '--root', '.']),
  },
  {
    name: 'check-codegen',
    after: ['build'],
    waits: ['backend-tests'],
    inputs: [...DOTNET, `${GATES}/check-codegen.mjs`, `${GATES}/hosts.mjs`],
    action: () => run('check-codegen', 'node', [`${GATES}/check-codegen.mjs`, '--release', '--no-build']),
  },
  {
    name: 'check-host-items',
    waits: ['build', 'backend-tests'],
    inputs: [...DOTNET, `${GATES}/check-host-items.mjs`, `${GATES}/hosts.mjs`],
    action: () => run('check-host-items', 'node', [`${GATES}/check-host-items.mjs`]),
  },
  {
    name: 'gate-tests',
    after: ['npm-ci'],
    waits: [...TESTS, 'check-host-items'],
    inputs: GATE_TEST_INPUTS,
    unavailable: () => (findGitleaks() ? null : 'falta gitleaks: los tests de check-secrets lo necesitan'),
    action: () => run('gate-tests', 'node', ['--test', ...gateTests()]),
  },
  {
    name: 'check-secrets',
    inputs: EVERYTHING,
    unavailable: () => (findGitleaks() ? null : 'falta gitleaks en el PATH (o GITLEAKS_BIN)'),
    action: () => run('check-secrets', 'node', [`${GATES}/check-secrets.mjs`]),
  },
  ...(HAS_PROMETHEUS ? PROMETHEUS_STEPS : []),
  ...(HAS_FRONTEND ? FRONTEND_STEPS : []),
];

function wanted() {
  if (!only) return new Set(STEPS.map((step) => step.name));
  const names = new Set();
  const add = (name) => {
    if (names.has(name)) return;
    names.add(name);
    for (const dependency of STEPS.find((step) => step.name === name)?.after ?? []) add(dependency);
  };
  for (const name of only) {
    if (!STEPS.some((step) => step.name === name)) throw new Error(`no conozco el paso ${name}; pasos: ${STEPS.map((step) => step.name).join(', ')}`);
    add(name);
  }
  return names;
}

function format(seconds) {
  return seconds < 60 ? `${seconds.toFixed(1)} s` : `${Math.floor(seconds / 60)} min ${Math.round(seconds % 60)} s`;
}

async function main() {
  mkdirSync(LOGS, { recursive: true });
  const passed = !fresh && existsSync(CACHE) ? JSON.parse(readFileSync(CACHE, 'utf8')) : {};
  const selected = wanted();
  const results = new Map();
  const started = Date.now();

  async function execute(step) {
    for (const waited of step.waits ?? []) await results.get(waited);
    if (!selected.has(step.name)) return { status: 'SKIP', detail: 'no pedido' };
    for (const dependency of step.after ?? []) {
      const before = await results.get(dependency);
      if (before && (before.status === 'FAIL' || before.status === 'NOT_RUN')) return { status: 'NOT_RUN', detail: `${before.status === 'FAIL' ? 'falló' : 'no corrió'} ${dependency}` };
    }
    const unavailable = step.unavailable?.();
    if (unavailable) return { status: 'NOT_RUN', detail: unavailable };

    let key = fingerprint(step.inputs);
    let filter = [];
    let scope = '';
    if (step.tests) {
      const selection = selectTests(passed);
      if (selection.skip && !all) return { status: 'CACHED', detail: 'sin cambios desde la última vez que pasó' };
      key = selection.record;
      filter = selection.filter;
      scope = selection.scope;
    } else if (step.needed ? !step.needed() && passed[step.name] === key : !all && passed[step.name] === key) {
      return { status: 'CACHED', detail: 'sin cambios desde la última vez que pasó' };
    }

    const clock = Date.now();
    const result = await step.action(filter);
    const seconds = (Date.now() - clock) / 1000;
    if (!result.ok) return { status: 'FAIL', seconds, detail: path.relative(ROOT, result.log), output: result.output };
    passed[step.name] = key;
    writeFileSync(CACHE, JSON.stringify(passed, null, 2));
    return { status: 'PASS', seconds, detail: [scope, result.note].filter(Boolean).join('; ') };
  }

  for (const step of STEPS) results.set(step.name, execute(step));
  const rows = [];
  for (const step of STEPS) {
    const result = await results.get(step.name);
    if (result.status === 'SKIP') continue;
    rows.push([step.name, result]);
    const time = result.seconds === undefined ? '' : ` (${format(result.seconds)})`;
    console.log(`${result.status.padEnd(8)} ${step.name}${time}${result.detail ? `: ${result.detail}` : ''}`);
  }
  for (const [name, result] of rows.filter(([, result]) => result.status === 'FAIL')) {
    console.log(`\n--- ${name} (últimas líneas, completo en ${result.detail}) ---`);
    console.log(result.output.trimEnd().split(/\r?\n/).slice(-40).join('\n'));
  }
  console.log(`\nverify: ${rows.some(([, result]) => result.status === 'FAIL') ? 'FAIL' : 'PASS'} en ${format((Date.now() - started) / 1000)}`);
  process.exitCode = rows.some(([, result]) => result.status === 'FAIL') ? 1 : 0;
}

await main();
