import { strict as assert } from 'node:assert';
import { describe, it } from 'node:test';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

const script = path.join(path.dirname(fileURLToPath(import.meta.url)), 'check-ci-timeouts.mjs');

function check(workflows) {
  const root = mkdtempSync(path.join(tmpdir(), 'dune-ci-timeouts-'));
  try {
    mkdirSync(path.join(root, '.github/workflows'), { recursive: true });
    for (const [file, content] of Object.entries(workflows)) writeFileSync(path.join(root, '.github/workflows', file), content);
    const result = spawnSync(process.execPath, [script, '--root', root], { encoding: 'utf8' });
    return { code: result.status, output: result.stdout + result.stderr };
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
}

function job(name, ...lines) {
  return [`  ${name}:`, '    runs-on: ubuntu-latest', ...lines.map(line => `    ${line}`), ''].join('\n');
}

const workflow = (...jobs) => `on: push\njobs:\n${jobs.join('')}`;

describe('check-ci-timeouts', () => {
  it('acepta jobs con un límite de hasta 8 minutos y uno que llama a otro workflow del repo', () => {
    const result = check({
      'ci.yml': workflow(job('build', 'timeout-minutes: 1'), job('test', 'timeout-minutes: 8')),
      'otro.yaml': 'on: push\njobs:\n  llama:\n    uses: ./.github/workflows/ci.yml\n',
    });
    assert.equal(result.code, 0, result.output);
    assert.match(result.output, /OK \(3 jobs, tope de 8 minutos\)/);
  });

  it('rechaza un job sin límite, en cualquier workflow', () => {
    const result = check({ 'ci.yml': workflow(job('build', 'timeout-minutes: 1')), 'nightly.yaml': workflow(job('slow')) });
    assert.equal(result.code, 1);
    assert.match(result.output, /timeout-missing: \.github\/workflows\/nightly\.yaml, job slow/);
  });

  it('rechaza un límite que pasa el tope', () => {
    const result = check({ 'ci.yml': workflow(job('build', 'timeout-minutes: 9')) });
    assert.equal(result.code, 1);
    assert.match(result.output, /timeout-too-high: .*job build: timeout-minutes es 9 y el tope es 8/);
  });

  it('rechaza un límite que no se puede leer en el archivo o que no limita', () => {
    for (const value of ['${{ vars.LIMITE }}', '0', '"8"']) {
      const result = check({ 'ci.yml': workflow(job('build', `timeout-minutes: ${value}`)) });
      assert.equal(result.code, 1, value);
      assert.match(result.output, /timeout-not-a-number/);
    }
  });

  it('rechaza un job que llama a un workflow de otro repo', () => {
    const result = check({ 'ci.yml': 'on: push\njobs:\n  llama:\n    uses: acme/ci/.github/workflows/build.yml@v1\n' });
    assert.equal(result.code, 1);
    assert.match(result.output, /timeout-external: .*job llama: llama a acme\/ci/);
  });

  it('rechaza un repo sin workflows', () => {
    const result = check({});
    assert.equal(result.code, 1);
    assert.match(result.output, /no-workflows/);
  });
});
