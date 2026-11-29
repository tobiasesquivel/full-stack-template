import { spawnSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

const BASE = 'backend/Features/Auth';

export function basesFor(template) {
  const included = (template.sources[0].modifiers ?? []).flatMap((modifier) => modifier.include ?? []);
  const folders = included.map((glob) => {
    const parts = glob.split('/');
    const wildcard = parts.findIndex((part) => /[*?[]/.test(part));
    return (wildcard >= 0 ? parts.slice(0, wildcard) : parts.slice(0, -1)).join('/');
  });
  return [...new Set([BASE, '', ...folders])];
}

function patterns(gitignore) {
  return gitignore
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line && !line.startsWith('#') && !line.startsWith('!'));
}

function bare(pattern) {
  return pattern.replace(/^\*\*\//, '').replace(/\/$/, '');
}

export function samplesFor(gitignore, bases = [BASE]) {
  return bases.flatMap((base) =>
    patterns(gitignore).flatMap((pattern) => {
      const name = bare(pattern).replaceAll('*', 'muestra');
      const folder = base ? `${base}/` : '';
      const forms = pattern.endsWith('/') ? [(written) => `${written}/muestra-ignorada.txt`] : [(written) => written, (written) => `como-carpeta/${written}/muestra-ignorada.txt`];
      return forms.flatMap((form) => [
        { pattern, file: `${folder}${form(name)}` },
        { pattern: `${pattern} (en mayúsculas)`, file: `${folder}${form(name.toUpperCase())}` },
      ]);
    }),
  );
}

export function excludesFor(gitignore) {
  return patterns(gitignore).flatMap((pattern) => {
    const glob = [...bare(pattern)].map((char) => (/[a-z]/i.test(char) ? `[${char.toUpperCase()}${char.toLowerCase()}]` : char)).join('');
    return pattern.endsWith('/') ? [`**/${glob}/**`] : [`**/${glob}`, `**/${glob}/**`];
  });
}

function run(command, args, options = {}) {
  const result = spawnSync(command, args, { encoding: 'utf8', ...options });
  if (result.status !== 0) throw new Error(`${command} ${args.join(' ')} terminó con ${result.status}: ${result.stderr || result.stdout}`);
  return result.stdout;
}

function main() {
  const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
  const gitignore = readFileSync(path.join(repo, '.gitignore'), 'utf8');
  const template = JSON.parse(readFileSync(path.join(repo, '.template.config', 'template.json'), 'utf8'));
  const excludes = template.sources[0].exclude;
  const unmirrored = excludesFor(gitignore).filter((glob) => !excludes.includes(glob));
  if (unmirrored.length > 0) {
    console.log('probar-ignorados: FAIL (template.json no repite estos patrones de .gitignore, sin distinguir mayúsculas)');
    for (const glob of unmirrored) console.log(`- sumá "${glob}" a sources[0].exclude de .template.config/template.json`);
    process.exitCode = 1;
    return;
  }
  const work = mkdtempSync(path.join(os.tmpdir(), 'probar-ignorados-'));
  try {
    const source = path.join(work, 'fuente');
    for (const file of run('git', ['ls-files'], { cwd: repo }).split(/\r?\n/).filter(Boolean)) {
      if (!existsSync(path.join(repo, file))) continue;
      mkdirSync(path.dirname(path.join(source, file)), { recursive: true });
      cpSync(path.join(repo, file), path.join(source, file));
    }
    const samples = samplesFor(gitignore, basesFor(template)).filter(({ file }) => !existsSync(path.join(source, file)));
    for (const { file } of samples) {
      mkdirSync(path.dirname(path.join(source, file)), { recursive: true });
      writeFileSync(path.join(source, file), 'muestra de un archivo que Git ignora\n');
    }
    const hive = path.join(work, 'hive');
    const output = path.join(work, 'Acme.Shop');
    run('dotnet', ['new', 'install', source, '--debug:custom-hive', hive]);
    run('dotnet', ['new', 'fst', '-n', 'Acme.Shop', '--origen', 'probar-ignorados', '-o', output, '--debug:custom-hive', hive]);
    const leaked = samples.filter(({ file }) => existsSync(path.join(output, file)));
    console.log(`probar-ignorados: ${leaked.length === 0 ? 'PASS' : 'FAIL'} (${samples.length} muestras de los patrones de .gitignore, también en mayúsculas)`);
    for (const { pattern, file } of leaked) console.log(`- ${file} (patrón ${pattern} de .gitignore) viajó al proyecto`);
    if (leaked.length > 0) process.exitCode = 1;
  } finally {
    rmSync(work, { recursive: true, force: true });
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main();
