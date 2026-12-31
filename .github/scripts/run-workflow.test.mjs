import { strict as assert } from 'node:assert';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import process from 'node:process';
import path from 'node:path';
import { describe, it } from 'node:test';
import { Unsupported, actionFor, bakeSets, condition, evaluate, interpolate, jobsToRun, readFileCommands, runWorkflow, sinks } from './run-workflow.mjs';

const context = (values = {}, status = 'success') => ({ status, values: { github: { ref: 'refs/heads/main', sha: 'abc' }, env: { A: 'uno' }, ...values } });

function git(root, ...args) {
  const result = spawnSync('git', ['-c', 'user.name=t', '-c', 'user.email=t@example.invalid', ...args], { cwd: root, encoding: 'utf8' });
  assert.equal(result.status, 0, result.stderr);
}

function project(workflow, files = {}) {
  const root = mkdtempSync(path.join(os.tmpdir(), 'run-workflow-'));
  const out = mkdtempSync(path.join(os.tmpdir(), 'run-workflow-out-'));
  mkdirSync(path.join(root, '.github', 'workflows'), { recursive: true });
  writeFileSync(path.join(root, '.github', 'workflows', 'ci.yml'), workflow.replaceAll('@OUT@', out.replaceAll(path.sep, '/')));
  for (const [file, content] of Object.entries(files)) writeFileSync(path.join(root, file), content);
  git(root, 'init', '--quiet');
  git(root, 'add', '-A');
  git(root, 'commit', '--quiet', '-m', 'proyecto');
  return { root, out, cleanup: () => [root, out].forEach((dir) => rmSync(dir, { recursive: true, force: true })) };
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

  it('lee de global.json el SDK que pide actions/setup-dotnet, y falla si el ejecutor tiene otro', () => {
    const root = mkdtempSync(path.join(os.tmpdir(), 'run-workflow-sdk-'));
    const setup = () => actionFor('actions/setup-dotnet@v4')({ withs: { 'global-json-file': 'global.json' }, root });
    try {
      const installed = spawnSync('dotnet', ['--version'], { cwd: root, encoding: 'utf8' }).stdout.trim();
      writeFileSync(path.join(root, 'global.json'), JSON.stringify({ sdk: { version: installed } }));
      assert.equal(setup(), `SDK ${installed}`);
      writeFileSync(path.join(root, 'global.json'), JSON.stringify({ sdk: { version: '1.2.3' } }));
      assert.throws(setup, /pide el SDK 1\.2\.3/);
    } finally {
      rmSync(root, { recursive: true, force: true });
    }
  });

  it('ordena los jobs por needs y encuentra los que ningún otro necesita', () => {
    const workflow = { jobs: { build: {}, shard: { needs: 'build' }, tests: { needs: ['build', 'shard'] }, gates: {} } };
    assert.deepEqual(jobsToRun(workflow, 'tests'), ['build', 'shard', 'tests']);
    assert.deepEqual(sinks(workflow), ['tests', 'gates']);
  });

  it('corre un workflow con salidas entre jobs, matriz y artefactos', () => {
    const { root, out, cleanup } = project(`name: Prueba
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
      - run: cat "$RUNNER_TEMP/in/saludo.txt" >> "@OUT@/shards.txt" && echo "\${{ matrix.index }}" >> "@OUT@/shards.txt"
`);
    try {
      const results = runWorkflow(root, 'shard');
      assert.equal(results.plan.result, 'success');
      assert.equal(results.shard.result, 'success');
      assert.equal(readFileSync(path.join(out, 'shards.txt'), 'utf8'), 'hola\n1\nhola\n2\n');
    } finally {
      cleanup();
    }
  });

  it('marca el job como fallido, corre los pasos de limpieza y no corre los jobs que dependen de él', () => {
    const { root, out, cleanup } = project(`jobs:
  a:
    runs-on: ubuntu-latest
    steps:
      - run: exit 3
      - run: echo no >> "@OUT@/log.txt"
      - if: always()
        run: echo limpieza >> "@OUT@/log.txt"
  b:
    needs: a
    runs-on: ubuntu-latest
    steps:
      - run: echo b >> "@OUT@/log.txt"
`);
    try {
      const results = runWorkflow(root, 'b');
      assert.equal(results.a.result, 'failure');
      assert.equal(results.b.result, 'skipped');
      assert.equal(readFileSync(path.join(out, 'log.txt'), 'utf8'), 'limpieza\n');
    } finally {
      cleanup();
    }
  });

  it('sube y baja un artefacto que es un archivo suelto', () => {
    const { root, out, cleanup } = project(`jobs:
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
      - run: cp "$RUNNER_TEMP/in/tiempos.json" "@OUT@/copia.json"
`);
    try {
      const results = runWorkflow(root, 'b');
      assert.equal(results.b.result, 'success');
      assert.equal(readFileSync(path.join(out, 'copia.json'), 'utf8'), '{"x":1}\n');
    } finally {
      cleanup();
    }
  });

  it('corre cada job en un checkout limpio: no ve lo que otro job dejó en disco', () => {
    const { root, cleanup } = project(`jobs:
  build:
    runs-on: ubuntu-latest
    steps:
      - run: mkdir -p bin && echo viejo > bin/app.dll
  test:
    needs: build
    runs-on: ubuntu-latest
    steps:
      - run: test ! -e bin/app.dll && test -f versionado.txt
`, { 'versionado.txt': 'sí\n' });
    try {
      const results = runWorkflow(root, 'test');
      assert.equal(results.test.result, 'success');
    } finally {
      cleanup();
    }
  });

  it('clona cada job en la misma ruta, como el checkout de un runner, así una ruta absoluta del build sigue valiendo', () => {
    const { root, cleanup } = project(`jobs:
  build:
    runs-on: ubuntu-latest
    steps:
      - run: pwd > "$RUNNER_TEMP/ruta.txt"
      - uses: actions/upload-artifact@v4
        with:
          name: ruta
          path: \${{ runner.temp }}/ruta.txt
  test:
    needs: build
    runs-on: ubuntu-latest
    steps:
      - uses: actions/download-artifact@v4
        with:
          name: ruta
          path: \${{ runner.temp }}/in
      - run: test "$(cat "$RUNNER_TEMP/in/ruta.txt")" = "$(pwd)"
`);
    try {
      assert.equal(runWorkflow(root, 'test').test.result, 'success');
    } finally {
      cleanup();
    }
  });

  it('en un runner dedicado borra los contenedores de cada entrada de la matriz, como un runner nuevo', { skip: process.env.RUNNER_DEDICADO !== '1' && 'borra contenedores: corre solo con RUNNER_DEDICADO=1, en un runner que no comparte Docker' }, () => {
    const name = `run-workflow-${process.pid}`;
    const { root, cleanup } = project(`jobs:
  shard:
    runs-on: ubuntu-latest
    strategy:
      matrix:
        index: [1, 2]
    steps:
      - run: docker run --detach --name ${name} busybox:1.37 sleep 30
`);
    try {
      const results = runWorkflow(root, 'shard', { dedicatedRunner: true });
      assert.equal(results.shard.result, 'success');
      assert.equal(spawnSync('docker', ['ps', '--all', '--quiet', '--filter', `name=^${name}$`], { encoding: 'utf8' }).stdout.trim(), '');
    } finally {
      spawnSync('docker', ['rm', '--force', name], { stdio: 'ignore' });
      cleanup();
    }
  });

  it('fuera de un runner dedicado no toca los contenedores', { skip: spawnSync('docker', ['info'], { stdio: 'ignore' }).status !== 0 && 'sin Docker' }, () => {
    const name = `run-workflow-ajeno-${process.pid}`;
    const { root, cleanup } = project(`jobs:
  a:
    runs-on: ubuntu-latest
    steps:
      - run: docker run --detach --name ${name} busybox:1.37 sleep 30
`);
    try {
      assert.equal(runWorkflow(root, 'a').a.result, 'success');
      assert.notEqual(spawnSync('docker', ['ps', '--all', '--quiet', '--filter', `name=^${name}$`], { encoding: 'utf8' }).stdout.trim(), '');
    } finally {
      spawnSync('docker', ['rm', '--force', name], { stdio: 'ignore' });
      cleanup();
    }
  });

  it('con --acciones-de, rechaza una acción cuya referencia no usa el workflow que GitHub corre', () => {
    const { root, cleanup } = project(`jobs:
  a:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@0000000000000000000000000000000000000000
`, { 'validado.yml': 'jobs:\n  a:\n    runs-on: ubuntu-latest\n    steps:\n      - uses: actions/checkout@v4\n' });
    try {
      assert.throws(() => runWorkflow(root, 'a', { actionsFrom: path.join(root, 'validado.yml') }), (error) => error instanceof Unsupported && /actions\/checkout@0{40}/.test(error.message));
      assert.equal(runWorkflow(root, 'a').a.result, 'success');
    } finally {
      cleanup();
    }
  });

  it('falla con una acción que no sabe correr acá', () => {
    const { root, out, cleanup } = project(`jobs:
  a:
    runs-on: ubuntu-latest
    steps:
      - uses: some/unknown-action@v1
`);
    try {
      assert.throws(() => runWorkflow(root, 'a'), (error) => error instanceof Unsupported && /some\/unknown-action/.test(error.message));
    } finally {
      cleanup();
    }
  });
});
