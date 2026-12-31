import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

const TOOLS = path.dirname(fileURLToPath(import.meta.url));
const MOLDE = path.join(TOOLS, 'Molde');
const DLL = path.join(MOLDE, 'bin/Release/net10.0/Molde.dll');
const HUELLA = path.join(MOLDE, 'obj/molde.huella');

function huella() {
  const hash = createHash('sha256');
  const archivos = readdirSync(MOLDE, { recursive: true, withFileTypes: true })
    .filter((entrada) => entrada.isFile())
    .map((entrada) => path.relative(TOOLS, path.join(entrada.parentPath, entrada.name)).replaceAll('\\', '/'))
    .filter((archivo) => !/^Molde\/(bin|obj)\//.test(archivo));
  for (const archivo of [...archivos.sort(), '../global.json', '../Directory.Build.props']) {
    hash.update(`${archivo}\0`);
    hash.update(readFileSync(path.join(TOOLS, archivo)));
  }
  return hash.digest('hex');
}

const actual = huella();
if (!existsSync(DLL) || !existsSync(HUELLA) || readFileSync(HUELLA, 'utf8') !== actual) {
  const build = spawnSync('dotnet', ['build', path.join(MOLDE, 'Molde.csproj'), '-c', 'Release', '-nologo', '-v', 'q', '-clp:NoSummary'], { stdio: 'inherit' });
  if (build.status !== 0) process.exit(build.status ?? 1);
  mkdirSync(path.dirname(HUELLA), { recursive: true });
  writeFileSync(HUELLA, actual);
}

const molde = spawnSync('dotnet', [DLL, ...process.argv.slice(2)], { stdio: 'inherit' });
if (molde.error) console.error(`molde: no pude arrancar dotnet: ${molde.error.message}`);
process.exitCode = molde.status ?? 1;
