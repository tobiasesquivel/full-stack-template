import { existsSync, readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';

const here = path.dirname(fileURLToPath(import.meta.url));
const require = createRequire(path.join(here, '..', 'package.json'));
const YAML = require('yaml');

const WORKFLOW_DIR = '.github/workflows';
const MAX_MINUTES = 8;

function parseArgs(argv) {
  const flags = { root: process.cwd() };
  for (let i = 0; i < argv.length; i += 1) {
    if (argv[i] === '--root') {
      flags.root = path.resolve(argv[i + 1]);
      i += 1;
    } else {
      throw new Error(`opción desconocida: ${argv[i]}`);
    }
  }
  return flags;
}

function checkJob(where, job, violations) {
  if (job?.uses) {
    if (!String(job.uses).startsWith('./')) {
      violations.push(['timeout-external', `${where}: llama a ${job.uses}, un workflow de otro repo, y acá no se puede ver su límite de tiempo`]);
    }
    return;
  }
  const minutes = job?.['timeout-minutes'];
  if (minutes === undefined) {
    violations.push(['timeout-missing', `${where}: falta timeout-minutes (sin él, GitHub espera 6 horas)`]);
  } else if (typeof minutes !== 'number' || !(minutes > 0)) {
    violations.push(['timeout-not-a-number', `${where}: timeout-minutes debe ser un número escrito a mano, no "${minutes}"`]);
  } else if (minutes > MAX_MINUTES) {
    violations.push(['timeout-too-high', `${where}: timeout-minutes es ${minutes} y el tope es ${MAX_MINUTES}. Hacé más rápido el job o partilo; el tope lo sube solo una persona`]);
  }
}

function main() {
  const { root } = parseArgs(process.argv.slice(2));
  const dir = path.join(root, WORKFLOW_DIR);
  const files = existsSync(dir) ? readdirSync(dir).filter(file => /\.ya?ml$/.test(file)) : [];
  const violations = [];
  let jobs = 0;
  if (files.length === 0) violations.push(['no-workflows', `${WORKFLOW_DIR} no tiene ningún workflow`]);
  for (const file of files) {
    const workflow = YAML.parse(readFileSync(path.join(dir, file), 'utf8'));
    for (const [name, job] of Object.entries(workflow?.jobs ?? {})) {
      jobs += 1;
      checkJob(`${WORKFLOW_DIR}/${file}, job ${name}`, job, violations);
    }
  }
  if (violations.length) {
    for (const [rule, detail] of violations) console.error(`${rule}: ${detail}`);
    console.error(`check-ci-timeouts: FAIL (${violations.length} violaciones)`);
    process.exit(1);
  }
  console.log(`check-ci-timeouts: OK (${jobs} jobs, tope de ${MAX_MINUTES} minutos)`);
}

main();
