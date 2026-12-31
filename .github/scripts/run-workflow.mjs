import { spawnSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import os from 'node:os';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const require = createRequire(path.join(here, '..', '..', 'dune', 'package.json'));
const YAML = require('yaml');

export class Unsupported extends Error {}

export function tokenize(source) {
  const tokens = [];
  const pattern = /\s*(?:('(?:[^']|'')*')|(\d+(?:\.\d+)?)|(&&|\|\||==|!=|[!().,\[\]*])|([A-Za-z_][A-Za-z0-9_-]*))/y;
  let index = 0;
  while (index < source.length) {
    if (/^\s*$/.test(source.slice(index))) break;
    pattern.lastIndex = index;
    const match = pattern.exec(source);
    if (!match) throw new Unsupported(`expresión que este ejecutor no entiende: ${source}`);
    index = pattern.lastIndex;
    if (match[1] !== undefined) tokens.push({ kind: 'string', value: match[1].slice(1, -1).replaceAll("''", "'") });
    else if (match[2] !== undefined) tokens.push({ kind: 'number', value: Number(match[2]) });
    else if (match[3] !== undefined) tokens.push({ kind: 'op', value: match[3] });
    else tokens.push({ kind: 'name', value: match[4] });
  }
  return tokens;
}

function truthy(value) {
  return !(value === false || value === null || value === undefined || value === 0 || value === '');
}

function loose(value) {
  return typeof value === 'string' ? value.toLowerCase() : value;
}

export function evaluate(source, context) {
  const tokens = tokenize(source);
  let position = 0;
  const peek = () => tokens[position];
  const take = (value) => {
    const token = tokens[position];
    if (!token || (value !== undefined && token.value !== value)) throw new Unsupported(`expresión que este ejecutor no entiende: ${source}`);
    position += 1;
    return token;
  };
  const functions = {
    success: () => context.status === 'success',
    failure: () => context.status === 'failure',
    always: () => true,
    cancelled: () => false,
    fromJSON: (text) => JSON.parse(text),
    toJSON: (value) => JSON.stringify(value),
    contains: (haystack, needle) => (Array.isArray(haystack) ? haystack.includes(needle) : String(haystack).toLowerCase().includes(String(needle).toLowerCase())),
    startsWith: (text, prefix) => String(text).toLowerCase().startsWith(String(prefix).toLowerCase()),
    format: (template, ...values) => String(template).replace(/\{(\d+)\}/g, (_, at) => String(values[Number(at)] ?? '')),
  };
  function primary() {
    const token = take();
    if (token.kind === 'string' || token.kind === 'number') return token.value;
    if (token.kind === 'op' && token.value === '(') {
      const value = or();
      take(')');
      return value;
    }
    if (token.kind === 'op' && token.value === '!') return !truthy(primary());
    if (token.kind !== 'name') throw new Unsupported(`expresión que este ejecutor no entiende: ${source}`);
    if (token.value === 'true') return true;
    if (token.value === 'false') return false;
    if (token.value === 'null') return null;
    if (peek()?.value === '(') {
      const fn = functions[token.value];
      if (!fn) throw new Unsupported(`la función ${token.value}() no está soportada: ${source}`);
      take('(');
      const args = [];
      while (peek()?.value !== ')') {
        args.push(or());
        if (peek()?.value === ',') take(',');
      }
      take(')');
      return fn(...args);
    }
    if (!Object.hasOwn(context.values, token.value)) throw new Unsupported(`el contexto ${token.value} no está soportado: ${source}`);
    let value = context.values[token.value];
    while (peek()?.value === '.' || peek()?.value === '[') {
      if (take().value === '.') {
        const key = take().value;
        value = value?.[key];
      } else {
        const key = or();
        take(']');
        value = value?.[key];
      }
    }
    return value;
  }
  function not() {
    return primary();
  }
  function comparison() {
    let left = not();
    while (peek()?.value === '==' || peek()?.value === '!=') {
      const op = take().value;
      const right = not();
      left = op === '==' ? loose(left) === loose(right) : loose(left) !== loose(right);
    }
    return left;
  }
  function and() {
    let left = comparison();
    while (peek()?.value === '&&') {
      take();
      const right = comparison();
      left = truthy(left) ? right : left;
    }
    return left;
  }
  function or() {
    let left = and();
    while (peek()?.value === '||') {
      take();
      const right = and();
      left = truthy(left) ? left : right;
    }
    return left;
  }
  const value = or();
  if (position !== tokens.length) throw new Unsupported(`expresión que este ejecutor no entiende: ${source}`);
  return value;
}

export function interpolate(text, context) {
  if (typeof text !== 'string') return text;
  return text.replace(/\$\{\{([\s\S]*?)\}\}/g, (_, expression) => {
    const value = evaluate(expression, context);
    if (value === null || value === undefined) return '';
    return typeof value === 'object' ? JSON.stringify(value) : String(value);
  });
}

export function condition(source, context) {
  if (source === undefined) return context.status === 'success';
  const text = String(source).trim();
  const expression = text.startsWith('${{') && text.endsWith('}}') ? text.slice(3, -2) : text;
  const uses = /\b(always|failure|cancelled|success)\(/.test(expression);
  const value = truthy(evaluate(expression, context));
  return uses ? value : value && context.status === 'success';
}

export function readFileCommands(text) {
  const values = {};
  const lines = text.split(/\r?\n/);
  for (let index = 0; index < lines.length; index += 1) {
    const line = lines[index];
    if (!line) continue;
    const heredoc = /^([^=<]+)<<(.+)$/.exec(line);
    if (heredoc) {
      const body = [];
      index += 1;
      while (index < lines.length && lines[index] !== heredoc[2]) body.push(lines[index++]);
      values[heredoc[1]] = body.join('\n');
      continue;
    }
    const equals = line.indexOf('=');
    if (equals > 0) values[line.slice(0, equals)] = line.slice(equals + 1);
  }
  return values;
}

export function jobsToRun(workflow, target) {
  const jobs = workflow.jobs ?? {};
  if (!jobs[target]) throw new Unsupported(`el workflow no tiene el job ${target}`);
  const order = [];
  const visit = (name, trail) => {
    if (order.includes(name)) return;
    if (trail.includes(name)) throw new Unsupported(`ciclo en needs: ${[...trail, name].join(' -> ')}`);
    for (const need of [].concat(jobs[name]?.needs ?? [])) {
      if (!jobs[need]) throw new Unsupported(`${name} necesita ${need}, que no existe`);
      visit(need, [...trail, name]);
    }
    order.push(name);
  };
  visit(target, []);
  return order;
}

export function sinks(workflow) {
  const jobs = Object.keys(workflow.jobs ?? {});
  const needed = new Set(jobs.flatMap((name) => [].concat(workflow.jobs[name].needs ?? [])));
  return jobs.filter((name) => !needed.has(name));
}

function lines(value, separator = /[\n,]/) {
  return String(value ?? '')
    .split(separator)
    .map((line) => line.trim())
    .filter(Boolean);
}

function copyInto(source, destination) {
  mkdirSync(destination, { recursive: true });
  if (statSync(source).isFile()) {
    cpSync(source, path.join(destination, path.basename(source)));
    return;
  }
  for (const entry of readdirSync(source)) cpSync(path.join(source, entry), path.join(destination, entry), { recursive: true });
}

function containers() {
  const result = spawnSync('docker', ['ps', '--all', '--quiet', '--no-trunc'], { encoding: 'utf8' });
  return result.status === 0 ? new Set(result.stdout.split(/\s+/).filter(Boolean)) : new Set();
}

export function removeContainersSince(before) {
  const left = [...containers()].filter((id) => !before.has(id));
  if (left.length === 0) return 0;
  const removed = spawnSync('docker', ['rm', '--force', '--volumes', ...left], { encoding: 'utf8' });
  if (removed.status !== 0) throw new Error(`docker rm de los contenedores del job terminó con ${removed.status}: ${removed.stderr.trim()}`);
  return left.length;
}

function checkout(root, workspace) {
  rmSync(workspace, { recursive: true, force: true });
  const cloned = spawnSync('git', ['clone', '--quiet', '--no-hardlinks', root, workspace], { encoding: 'utf8' });
  if (cloned.status !== 0) throw new Unsupported(`no pude clonar ${root}; el proyecto tiene que ser un repo git con un commit: ${cloned.stderr.trim()}`);
  return workspace;
}

function artifactPath(root, value, context) {
  return lines(interpolate(value, context)).map((entry) => path.resolve(root, entry));
}

export function bakeSets(value) {
  return lines(value, /\n/).filter((entry) => !/\.cache-(from|to)=/.test(entry));
}

export function actionFor(uses) {
  const name = uses.split('@')[0];
  const actions = {
    'actions/checkout': () => 'el proyecto ya está en la carpeta de trabajo',
    'actions/setup-dotnet': ({ withs, root }) => {
      const pinned = withs['global-json-file'];
      const wanted = pinned ? JSON.parse(readFileSync(path.join(root, pinned), 'utf8')).sdk.version : withs['dotnet-version'];
      const version = spawnSync('dotnet', ['--version'], { cwd: root, encoding: 'utf8', shell: process.platform === 'win32' });
      const installed = version.status === 0 ? version.stdout.trim() : 'ninguno que sirva';
      if (wanted && installed !== String(wanted)) throw new Error(`el workflow pide el SDK ${wanted} y el ejecutor tiene ${installed}`);
      return `SDK ${installed}`;
    },
    'actions/setup-node': ({ withs }) => {
      const wanted = withs['node-version'];
      if (wanted && process.versions.node !== String(wanted)) throw new Error(`el workflow pide Node ${wanted} y el ejecutor tiene ${process.versions.node}`);
      return `Node ${process.versions.node}`;
    },
    'docker/setup-buildx-action': () => 'docker buildx del ejecutor',
    'actions/upload-artifact': ({ withs, root, context, artifacts }) => {
      const destination = path.join(artifacts, withs.name);
      const sources = artifactPath(root, withs.path, context).filter((source) => existsSync(source));
      if (sources.length === 0) {
        if ((withs['if-no-files-found'] ?? 'warn') === 'error') throw new Error(`el artefacto ${withs.name} no tiene archivos en ${withs.path}`);
        return `artefacto ${withs.name} vacío`;
      }
      for (const source of sources) copyInto(source, destination);
      return `artefacto ${withs.name}`;
    },
    'actions/download-artifact': ({ withs, root, context, artifacts }) => {
      const [destination] = artifactPath(root, withs.path ?? '.', context);
      if (withs.name) {
        const source = path.join(artifacts, withs.name);
        if (!existsSync(source)) throw new Error(`no hay un artefacto ${withs.name}`);
        copyInto(source, destination);
        return `artefacto ${withs.name}`;
      }
      const pattern = new RegExp(`^${String(withs.pattern).replace(/[.+^${}()|[\]\\]/g, '\\$&').replaceAll('*', '.*')}$`);
      const found = existsSync(artifacts) ? readdirSync(artifacts).filter((entry) => pattern.test(entry)) : [];
      for (const entry of found) copyInto(path.join(artifacts, entry), path.join(destination, entry));
      return `${found.length} artefactos ${withs.pattern}`;
    },
    'docker/bake-action': ({ withs, root, context, env }) => {
      const sets = bakeSets(interpolate(withs.set, context));
      const args = ['buildx', 'bake', ...lines(withs.files).flatMap((file) => ['--file', file]), ...sets.flatMap((entry) => ['--set', entry])];
      if (String(withs.load) === 'true') args.push('--load');
      args.push(...lines(withs.targets));
      const result = spawnSync('docker', args, { cwd: path.resolve(root, withs.source ?? '.'), env, stdio: 'inherit', shell: false });
      if (result.status !== 0) throw new Error(`docker ${args.join(' ')} terminó con ${result.status}`);
      return `docker buildx bake ${lines(withs.targets).join(', ')} sin la caché de GitHub Actions`;
    },
  };
  return actions[name];
}

function runStep(step, job, context, state) {
  const label = interpolate(step.name ?? step.uses ?? step.run.split('\n')[0], context);
  if (!condition(step.if, context)) {
    console.log(`  - ${label}: NOT_RUN (if)`);
    return;
  }
  const env = { ...state.env };
  for (const [key, value] of Object.entries(step.env ?? {})) env[key] = interpolate(String(value), context);
  const files = {
    GITHUB_ENV: path.join(state.temp, `env-${state.counter}`),
    GITHUB_OUTPUT: path.join(state.temp, `output-${state.counter}`),
    GITHUB_PATH: path.join(state.temp, `path-${state.counter}`),
  };
  state.counter += 1;
  for (const file of Object.values(files)) writeFileSync(file, '');
  try {
    if (step.uses) {
      if (state.allowedActions && !state.allowedActions.has(step.uses)) {
        throw new Unsupported(`el paso usa ${step.uses}, que no figura con esa referencia en el workflow que GitHub sí corre (${state.allowedActionsFrom})`);
      }
      const action = actionFor(step.uses);
      if (!action) throw new Unsupported(`el paso usa ${step.uses}, que este ejecutor no sabe correr`);
      const withs = Object.fromEntries(Object.entries(step.with ?? {}).map(([key, value]) => [key, interpolate(String(value), context)]));
      console.log(`  - ${label}: ${action({ withs, root: state.root, context, artifacts: state.artifacts, env })}`);
    } else {
      const directory = path.resolve(state.root, interpolate(step['working-directory'] ?? job.defaults?.run?.['working-directory'] ?? '.', context));
      const script = interpolate(step.run, context);
      console.log(`  - ${label}`);
      const result = spawnSync('bash', ['--noprofile', '--norc', '-eo', 'pipefail', '-c', script], {
        cwd: directory,
        env: { ...env, ...files },
        stdio: 'inherit',
      });
      if (result.status !== 0) throw new Error(`terminó con ${result.status}`);
    }
  } catch (error) {
    if (error instanceof Unsupported) throw error;
    console.log(`  - ${label}: FAIL (${error.message})`);
    context.status = 'failure';
  }
  Object.assign(state.env, readFileCommands(readFileSync(files.GITHUB_ENV, 'utf8')));
  const paths = readFileSync(files.GITHUB_PATH, 'utf8').split(/\r?\n/).filter(Boolean);
  if (paths.length > 0) state.env.PATH = [...paths, state.env.PATH].join(path.delimiter);
  if (step.id) context.values.steps[step.id] = { outputs: readFileCommands(readFileSync(files.GITHUB_OUTPUT, 'utf8')) };
}

function runJob(name, job, base, results) {
  const runsOn = String(job['runs-on'] ?? '');
  if (!runsOn.startsWith('ubuntu-')) throw new Unsupported(`${name} corre en ${runsOn}; este ejecutor solo imita ubuntu`);
  for (const key of ['container', 'services', 'uses']) {
    if (job[key] !== undefined) throw new Unsupported(`${name} usa ${key}, que este ejecutor no sabe correr`);
  }
  const needs = Object.fromEntries([].concat(job.needs ?? []).map((need) => [need, results[need]]));
  const values = { ...base.values, needs, steps: {} };
  const matrixSource = job.strategy?.matrix;
  let entries = [{}];
  if (matrixSource !== undefined) {
    const include = matrixSource.include ?? matrixSource;
    const resolved = typeof include === 'string' ? evaluate(include.trim().replace(/^\$\{\{|\}\}$/g, ''), { values, status: 'success' }) : include;
    const keys = Object.keys(matrixSource).filter((key) => key !== 'include' && key !== 'exclude');
    entries = Array.isArray(resolved) ? resolved : keys.length === 1 ? matrixSource[keys[0]].map((value) => ({ [keys[0]]: value })) : null;
    if (!Array.isArray(entries)) throw new Unsupported(`${name} tiene una matriz que este ejecutor no sabe expandir`);
  }
  let outputs = {};
  let status = 'success';
  for (const matrix of entries) {
    const workspace = checkout(base.root, base.workspace);
    const context = { status: 'success', values: { ...values, github: { ...values.github, workspace }, matrix, steps: {} } };
    const temp = path.join(path.dirname(base.workspace), '_temp');
    rmSync(temp, { recursive: true, force: true });
    mkdirSync(temp, { recursive: true });
    context.values.runner = { temp, os: 'Linux' };
    const env = { ...process.env, ...base.env, RUNNER_TEMP: temp, GITHUB_WORKSPACE: workspace, CI: 'true' };
    const state = { root: workspace, temp, artifacts: base.artifacts, env, counter: 0, allowedActions: base.allowedActions, allowedActionsFrom: base.allowedActionsFrom };
    for (const [key, value] of Object.entries(job.env ?? {})) state.env[key] = interpolate(String(value), context);
    context.values.env = state.env;
    console.log(`${name}${Object.keys(matrix).length ? ` ${JSON.stringify(matrix)}` : ''}`);
    const before = base.dedicatedRunner ? containers() : null;
    try {
      for (const step of job.steps ?? []) runStep(step, job, context, state);
    } finally {
      if (before) {
        try {
          const removed = removeContainersSince(before);
          if (removed > 0) console.log(`  - ${removed} contenedores del job borrados, como en un runner nuevo`);
        } catch (error) {
          console.log(`  - limpieza de contenedores: FAIL (${error.message})`);
          context.status = 'failure';
        }
      }
    }
    outputs = Object.fromEntries(Object.entries(job.outputs ?? {}).map(([key, value]) => [key, interpolate(String(value), context)]));
    if (context.status !== 'success') status = 'failure';
    rmSync(temp, { recursive: true, force: true });
  }
  console.log(`${name}: ${status === 'success' ? 'PASS' : 'FAIL'}`);
  return { result: status, outputs };
}

export function actionsUsedBy(workflowPath) {
  const workflow = YAML.parse(readFileSync(workflowPath, 'utf8'));
  return new Set(Object.values(workflow.jobs ?? {}).flatMap((job) => (job.steps ?? []).map((step) => step.uses).filter(Boolean)));
}

export function runWorkflow(root, target, { workflowFile = '.github/workflows/ci.yml', dedicatedRunner = false, actionsFrom } = {}) {
  const workflow = YAML.parse(readFileSync(path.join(root, workflowFile), 'utf8'));
  const artifacts = mkdtempSync(path.join(os.tmpdir(), 'workflow-artifacts-'));
  const workspace = path.join(mkdtempSync(path.join(os.tmpdir(), 'workflow-runner-')), path.basename(root));
  const github = {
    workspace: root,
    token: process.env.GITHUB_TOKEN ?? '',
    repository: process.env.GITHUB_REPOSITORY ?? '',
    ref: process.env.GITHUB_REF ?? 'refs/heads/local',
    sha: process.env.GITHUB_SHA ?? '',
    run_id: process.env.GITHUB_RUN_ID ?? '0',
    workflow: workflow.name ?? '',
    event_name: 'push',
  };
  const baseContext = { status: 'success', values: { github, env: {}, runner: { temp: os.tmpdir(), os: 'Linux' } } };
  const env = Object.fromEntries(Object.entries(workflow.env ?? {}).map(([key, value]) => [key, interpolate(String(value), baseContext)]));
  const allowedActions = actionsFrom ? actionsUsedBy(actionsFrom) : null;
  const base = { root, artifacts, workspace, env, dedicatedRunner, allowedActions, allowedActionsFrom: actionsFrom, values: { ...baseContext.values, env } };
  const results = {};
  try {
    for (const name of jobsToRun(workflow, target)) {
      const job = workflow.jobs[name];
      const needs = [].concat(job.needs ?? []);
      const blocked = needs.some((need) => results[need].result !== 'success');
      if (blocked && !(job.if && /\b(always|cancelled)\(\)/.test(String(job.if)))) {
        results[name] = { result: 'skipped', outputs: {} };
        console.log(`${name}: NOT_RUN (falló un job del que depende)`);
        continue;
      }
      results[name] = runJob(name, job, base, results);
    }
  } finally {
    rmSync(artifacts, { recursive: true, force: true });
    rmSync(path.dirname(workspace), { recursive: true, force: true });
  }
  return results;
}

function main(args) {
  const option = (name) => {
    const at = args.indexOf(name);
    return at >= 0 ? args[at + 1] : undefined;
  };
  const root = path.resolve(option('--root') ?? '.');
  const workflowFile = option('--workflow') ?? '.github/workflows/ci.yml';
  if (args.includes('--sinks')) {
    const workflow = YAML.parse(readFileSync(path.join(root, workflowFile), 'utf8'));
    console.log(JSON.stringify(sinks(workflow)));
    return;
  }
  const target = option('--job');
  if (!target) {
    console.error('uso: node .github/scripts/run-workflow.mjs --root <proyecto> (--job <job> | --sinks) [--workflow <archivo>] [--runner-dedicado] [--acciones-de <workflow que GitHub corre>]');
    process.exit(2);
  }
  try {
    const results = runWorkflow(root, target, { workflowFile, dedicatedRunner: args.includes('--runner-dedicado'), actionsFrom: option('--acciones-de') && path.resolve(option('--acciones-de')) });
    const failed = Object.entries(results).filter(([, result]) => result.result !== 'success');
    console.log(`run-workflow ${target}: ${failed.length === 0 ? 'PASS' : `FAIL (${failed.map(([name, result]) => `${name} ${result.result}`).join(', ')})`}`);
    if (failed.length > 0) process.exit(1);
  } catch (error) {
    if (error instanceof Unsupported) {
      console.error(`run-workflow: el paso no puede correr acá: ${error.message}`);
      process.exit(1);
    }
    throw error;
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main(process.argv.slice(2));
