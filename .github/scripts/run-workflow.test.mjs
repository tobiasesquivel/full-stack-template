import { strict as assert } from 'node:assert';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import process from 'node:process';
import path from 'node:path';
import { describe, it } from 'node:test';
import { Unsupported, bakeSets, condition, evaluate, interpolate, jobsToRun, readFileCommands, runWorkflow, sinks } from './run-workflow.mjs';

const context = (values = {}, status = 'success') => ({ status, values: { github: { ref: 'refs/heads/main', sha: 'abc' }, env: { A: 'uno' }, ...values } });

function project(workflow) {
  const root = mkdtempSync(path.join(os.tmpdir(), 'run-workflow-'));
  mkdirSync(path.join(root, '.github', 'workflows'), { recursive: true });
  writeFileSync(path.join(root, '.github', 'workflows', 'ci.yml'), workflow);
  return root;
}

describe('run-workflow', () => {
  it('evalúa las expresiones de GitHub Actions que usa el ci.yml', () => {
    assert.equal(evaluate("github.ref == 'refs/heads/main' && 'cache' || ''", context()), 'cache');
    assert.equal(evaluate("github.ref == 'refs/heads/pr' && 'cache' || ''", context()), '');
    assert.deepEqual(evaluate("fromJSON('[{\"index\":1}]')", context()), [{ index: 1 }]);
    assert.equal(evaluate('!cancelled()', context()), true);
    assert.equal(evaluate("needs.build.result == 'success'", context({ needs: { build: { result: 'success' } } })), true);
    assert.equal(interpolate('echo ${{ env.A }}-${{ github.sha }}', context()), 'echo uno-abc');
  });

  it('rechaza un contexto o una función que no sabe imitar, en lugar de inventar un valor', () => {
    assert.throws(() => evaluate('secrets.TOKEN', context()), Unsupported);
    assert.throws(() => evaluate('hashFiles(\'a\')', context()), Unsupported);
  });

  it('corre un paso sin if solo si nada falló, y uno con always() o failure() también después de una falla', () => {
    assert.equal(condition(undefined, context({}, 'failure')), false);
    assert.equal(condition('${{ !cancelled() }}', context({}, 'failure')), true);
    assert.equal(condition('failure()', context({}, 'failure')), true);
    assert.equal(condition("github.sha == 'abc'", context({}, 'failure')), false);
  });

  it('pasa a bake cada línea de set entera, sin la caché de GitHub Actions', () => {
    assert.deepEqual(
      bakeSets('api.tags=x-api:latest\napi.cache-from=type=gha,scope=compose-api\n\napi.args.A=1,2\n'),
      ['api.tags=x-api:latest', 'api.args.A=1,2'],
    );
  });

  it('lee GITHUB_OUTPUT y GITHUB_ENV, también con heredoc', () => {
    assert.deepEqual(readFileCommands('a=1\nb<<EOF\nx\ny\nEOF\n'), { a: '1', b: 'x\ny' });
  });

  it('ordena los jobs por needs y encuentra los que ningún otro necesita', () => {
    const workflow = { jobs: { build: {}, shard: { needs: 'build' }, tests: { needs: ['build', 'shard'] }, gates: {} } };
    assert.deepEqual(jobsToRun(workflow, 'tests'), ['build', 'shard', 'tests']);
    assert.deepEqual(sinks(workflow), ['tests', 'gates']);
  });

  it('corre un workflow con salidas entre jobs, matriz y artefactos', () => {
    const root = project(`name: Prueba
env:
  SALUDO: hola
jobs:
  plan:
    runs-on: ubuntu-latest
    outputs:
      shards: \${{ steps.plan.outputs.shards }}
    steps:
      - uses: actions/checkout@v4
      - id: plan
        run: echo 'shards=[{"index":1},{"index":2}]' >> "$GITHUB_OUTPUT"
      - run: mkdir -p out && echo "$SALUDO" > out/saludo.txt
      - uses: actions/upload-artifact@v4
        with:
          name: saludo
          path: out/
          if-no-files-found: error
  shard:
    needs: plan
    runs-on: ubuntu-latest
    strategy:
      matrix:
        include: \${{ fromJSON(needs.plan.outputs.shards) }}
    steps:
      - uses: actions/download-artifact@v4
        with:
          name: saludo
          path: \${{ runner.temp }}/in
      - run: cat "$RUNNER_TEMP/in/saludo.txt" >> "$GITHUB_WORKSPACE/shards.txt" && echo "\${{ matrix.index }}" >> "$GITHUB_WORKSPACE/shards.txt"
`);
    try {
      const results = runWorkflow(root, 'shard');
      assert.equal(results.plan.result, 'success');
      assert.equal(results.shard.result, 'success');
      assert.equal(readFileSync(path.join(root, 'shards.txt'), 'utf8'), 'hola\n1\nhola\n2\n');
    } finally {
      rmSync(root, { recursive: true, force: true });
    }
  });

  it('marca el job como fallido, corre los pasos de limpieza y no corre los jobs que dependen de él', () => {
    const root = project(`jobs:
  a:
    runs-on: ubuntu-latest
    steps:
      - run: exit 3
      - run: echo no >> "$GITHUB_WORKSPACE/log.txt"
      - if: always()
        run: echo limpieza >> "$GITHUB_WORKSPACE/log.txt"
  b:
    needs: a
    runs-on: ubuntu-latest
    steps:
      - run: echo b >> "$GITHUB_WORKSPACE/log.txt"
`);
    try {
      const results = runWorkflow(root, 'b');
      assert.equal(results.a.result, 'failure');
      assert.equal(results.b.result, 'skipped');
      assert.equal(readFileSync(path.join(root, 'log.txt'), 'utf8'), 'limpieza\n');
    } finally {
      rmSync(root, { recursive: true, force: true });
    }
  });

  it('sube y baja un artefacto que es un archivo suelto', () => {
    const root = project(`jobs:
  a:
    runs-on: ubuntu-latest
    steps:
      - run: echo '{"x":1}' > "$RUNNER_TEMP/tiempos.json"
      - uses: actions/upload-artifact@v4
        with:
          name: tiempos
          path: \${{ runner.temp }}/tiempos.json
  b:
    needs: a
    runs-on: ubuntu-latest
    steps:
      - uses: actions/download-artifact@v4
        with:
          name: tiempos
          path: \${{ runner.temp }}/in
      - run: cp "$RUNNER_TEMP/in/tiempos.json" "$GITHUB_WORKSPACE/copia.json"
`);
    try {
      const results = runWorkflow(root, 'b');
      assert.equal(results.b.result, 'success');
      assert.equal(readFileSync(path.join(root, 'copia.json'), 'utf8'), '{"x":1}\n');
    } finally {
      rmSync(root, { recursive: true, force: true });
    }
  });

  it('borra los contenedores de cada entrada de la matriz, como un runner nuevo', { skip: spawnSync('docker', ['info'], { stdio: 'ignore' }).status !== 0 && 'sin Docker' }, () => {
    const name = `run-workflow-${process.pid}`;
    const root = project(`jobs:
  shard:
    runs-on: ubuntu-latest
    strategy:
      matrix:
        index: [1, 2]
    steps:
      - run: docker run --detach --name ${name} busybox:1.37 sleep 30
`);
    try {
      const results = runWorkflow(root, 'shard');
      assert.equal(results.shard.result, 'success');
      assert.equal(spawnSync('docker', ['ps', '--all', '--quiet', '--filter', `name=^${name}$`], { encoding: 'utf8' }).stdout.trim(), '');
    } finally {
      spawnSync('docker', ['rm', '--force', name], { stdio: 'ignore' });
      rmSync(root, { recursive: true, force: true });
    }
  });

  it('falla con una acción que no sabe correr acá', () => {
    const root = project(`jobs:
  a:
    runs-on: ubuntu-latest
    steps:
      - uses: some/unknown-action@v1
`);
    try {
      assert.throws(() => runWorkflow(root, 'a'), (error) => error instanceof Unsupported && /some\/unknown-action/.test(error.message));
    } finally {
      rmSync(root, { recursive: true, force: true });
    }
  });
});
