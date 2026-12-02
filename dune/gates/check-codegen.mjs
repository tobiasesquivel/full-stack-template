import { spawnSync } from 'node:child_process';
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';
import { discoverHosts } from './hosts.mjs';

export function targetsFor(projects) {
  return projects.map((project) => ({
    project,
    generated: path.posix.join(path.posix.dirname(project), 'Internal/Generated'),
  }));
}

export function verdict(target, porcelain) {
  const stale = porcelain
    .split(/\r?\n/)
    .map((line) => line.trimEnd())
    .filter((line) => line.length > 2 && line[1] !== ' ');
  return stale.length === 0
    ? { ok: true, message: `${target.generated} coincide con lo que genera codegen write` }
    : {
        ok: false,
        message: `${target.generated} no coincide con lo que genera codegen write: corré "dotnet run --project ${target.project} -- codegen write" y versioná el resultado (${stale.join(', ')})`,
      };
}

export function coverage(target, tracked) {
  return tracked.split(/\r?\n/).some((line) => line.trim().length > 0)
    ? { ok: true, message: `${target.generated} tiene código generado versionado` }
    : { ok: false, message: `${target.generated} no tiene código generado versionado: la ruta de ${target.project} en check-codegen.mjs no es la carpeta donde escribe codegen write` };
}

function run(root, cmd, args, env) {
  const result = spawnSync(cmd, args, { cwd: root, env: { ...process.env, ...env }, encoding: 'utf8', shell: process.platform === 'win32' });
  if (result.status !== 0) {
    process.stderr.write(result.stdout ?? '');
    process.stderr.write(result.stderr ?? '');
    throw new Error(`${cmd} ${args.join(' ')} terminó con ${result.status}`);
  }
  return result.stdout;
}

export function toLf(dir) {
  for (const entry of readdirSync(dir, { withFileTypes: true, recursive: true })) {
    if (!entry.isFile()) continue;
    const file = path.join(entry.parentPath, entry.name);
    const text = readFileSync(file, 'utf8');
    if (text.includes('\r\n')) writeFileSync(file, text.replaceAll('\r\n', '\n'));
  }
}

function check(root, configuration, target, build) {
  const tracked = coverage(target, run(root, 'git', ['ls-files', '--', target.generated]));
  if (!tracked.ok) return tracked;
  run(root, 'dotnet', ['run', '--project', target.project, '--configuration', configuration, ...(build ? [] : ['--no-build']), '--', 'codegen', 'write'], {
    ConnectionStrings__DefaultConnection: 'Host=localhost;Database=codegen;Username=codegen;Password=codegen',
    Messaging__RabbitMqUri: 'amqp://localhost:5672/',
  });
  toLf(path.join(root, target.generated));
  const lines = (args, status) => run(root, 'git', args).split(/\r?\n/).filter(Boolean).map((file) => `${status} ${file}`);
  return verdict(target, [
    ...lines(['diff', '--name-only', '--', target.generated], ' M'),
    ...lines(['ls-files', '--others', '--exclude-standard', '--', target.generated], '??'),
  ].join('\n'));
}

function main() {
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
  const configuration = process.argv.includes('--release') ? 'Release' : 'Debug';
  const build = !process.argv.includes('--no-build');
  const { projects, problems } = discoverHosts(root);
  const failures = [
    ...problems.map((message) => ({ ok: false, message })),
    ...targetsFor(projects).map((target) => check(root, configuration, target, build)).filter((result) => !result.ok),
  ];
  console.log(`check-codegen: ${failures.length === 0 ? 'PASS' : 'FAIL'} (${projects.join(', ')})`);
  for (const result of failures) console.log(`- ${result.message}`);
  if (failures.length > 0) process.exit(1);
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main();
