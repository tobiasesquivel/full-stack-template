import { spawnSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

const BASE = 'backend/Features/Auth';

export function samplesFor(gitignore) {
  return gitignore
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line && !line.startsWith('#') && !line.startsWith('!'))
    .map((pattern) => {
      const folder = pattern.endsWith('/');
      const name = pattern.replace(/^\*\*\//, '').replace(/\/$/, '').replaceAll('**/', '').replaceAll('*', 'muestra');
      const anchored = !pattern.startsWith('**/') && pattern.includes('/') && !pattern.endsWith('/');
      const relative = anchored ? name : `${BASE}/${name}`;
      return { pattern, file: folder ? `${relative}/muestra-ignorada.txt` : relative };
    });
}

function run(command, args, options = {}) {
  const result = spawnSync(command, args, { encoding: 'utf8', shell: process.platform === 'win32', ...options });
  if (result.status !== 0) throw new Error(`${command} ${args.join(' ')} terminó con ${result.status}: ${result.stderr || result.stdout}`);
  return result.stdout;
}

function main() {
  const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
  const work = mkdtempSync(path.join(os.tmpdir(), 'probar-ignorados-'));
  try {
    const source = path.join(work, 'fuente');
    for (const file of run('git', ['ls-files'], { cwd: repo }).split(/\r?\n/).filter(Boolean)) {
      if (!existsSync(path.join(repo, file))) continue;
      mkdirSync(path.dirname(path.join(source, file)), { recursive: true });
      cpSync(path.join(repo, file), path.join(source, file));
    }
    const samples = samplesFor(readFileSync(path.join(repo, '.gitignore'), 'utf8'));
    for (const { file } of samples) {
      mkdirSync(path.dirname(path.join(source, file)), { recursive: true });
      writeFileSync(path.join(source, file), 'muestra de un archivo que Git ignora\n');
    }
    const hive = path.join(work, 'hive');
    const output = path.join(work, 'Acme.Shop');
    run('dotnet', ['new', 'install', source, '--debug:custom-hive', hive]);
    run('dotnet', ['new', 'fst', '-n', 'Acme.Shop', '--origen', 'probar-ignorados', '-o', output, '--debug:custom-hive', hive]);
    const leaked = samples.filter(({ file }) => existsSync(path.join(output, file)));
    console.log(`probar-ignorados: ${leaked.length === 0 ? 'PASS' : 'FAIL'} (${samples.length} patrones de .gitignore)`);
    for (const { pattern, file } of leaked) console.log(`- ${file} (patrón ${pattern} de .gitignore) viajó al proyecto: sumá su exclusión a .template.config/template.json`);
    if (leaked.length > 0) process.exitCode = 1;
  } finally {
    rmSync(work, { recursive: true, force: true });
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main();
