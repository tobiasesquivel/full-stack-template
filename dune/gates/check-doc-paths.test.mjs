import { strict as assert } from 'node:assert';
import { describe, it } from 'node:test';
import { mkdtemp, mkdir, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';

const run = promisify(execFile);
const script = path.join(path.dirname(fileURLToPath(import.meta.url)), 'check-doc-paths.mjs');
const REPO = 'https://github.com/tobiasesquivel/full-stack-template';
const SHA = 'a'.repeat(40);
const FENCE = '```';
const ORIGIN = ['SHA', 'DEL', 'TEMPLATE'].join('-');
const RENAMED = ['Template', 'App'].join('');

const PROJECT_FILES = {
  'fst.json': JSON.stringify({ template: 'fst', origen: SHA, repositorio: REPO }),
  '.gitignore': 'otel-export/\n',
  'backend/Features/Users/Access/UsersPermissions.cs': '',
  'backend/Infrastructure/Messaging/Outbox.cs': '',
  'backend/Infrastructure/Http/ApiSecurityHeaders.cs': '',
  'dune/gates/check-structure.mjs': '',
  'docs/conventions.md': '# Convenciones\n',
};

const VALID_DOC = [
  '# Guía',
  '',
  'Las reglas están en [conventions.md](docs/conventions.md) y en [la carpeta](docs/).',
  'Mensajería en `Infrastructure/Messaging`; permisos en `Access/<Feature>Permissions.cs`; cabeceras en `Infrastructure/Http/ApiSecurityHeaders`.',
  'La exportación deja `otel-export/traces.json`. La ruta `/api/v1/users/me` responde `application/json`.',
  `El caso del template es [Project.cs](${REPO}/blob/${SHA}/backend/Features/Projects/Domain/Project.cs); afuera, [YARP](https://microsoft.github.io/reverse-proxy/).`,
  'La CLI deja el snapshot en `Hosts/<Host>/Migrations/`.<!-- ruta-no-existe: Hosts/<Host>/Migrations/ (la CLI la crea de paso) -->',
  'Corré `node dune/gates/check-structure.mjs --root .` antes del PR.',
  '',
  `${FENCE}sh`,
  'node dune/gates/check-structure.mjs',
  `   ${FENCE}`,
  '',
  'Fin.',
  '',
].join('\n');

async function makeProject(files) {
  const dir = await mkdtemp(path.join(tmpdir(), 'dune-doc-paths-'));
  for (const [rel, content] of Object.entries(files)) {
    if (content === null) continue;
    const full = path.join(dir, rel);
    await mkdir(path.dirname(full), { recursive: true });
    await writeFile(full, content);
  }
  await run('git', ['init', '-q'], { cwd: dir });
  return dir;
}

async function check(files) {
  const dir = await makeProject(files);
  try {
    const { stdout, stderr } = await run(process.execPath, [script, '--root', dir]);
    return { code: 0, output: stdout + stderr };
  } catch (error) {
    return { code: error.code, output: (error.stdout ?? '') + (error.stderr ?? '') };
  } finally {
    await rm(dir, { recursive: true, force: true });
  }
}

const project = (extra = {}) => ({ ...PROJECT_FILES, 'AGENTS.md': VALID_DOC, ...extra });

async function assertFails(files, ...expected) {
  const result = await check(files);
  assert.equal(result.code, 1, result.output);
  for (const text of expected) assert.ok(result.output.includes(text), `falta "${text}" en:\n${result.output}`);
}

describe('check-doc-paths en el proyecto generado', { concurrency: true }, () => {
  it('pasa con links, rutas, placeholders, ignorados, rutas HTTP, links fijados y excepciones declaradas', async () => {
    const result = await check(project());
    assert.equal(result.code, 0, result.output);
  });

  it('falla con un link a un archivo que no existe', async () => {
    await assertFails(project({ 'AGENTS.md': `${VALID_DOC}\nVer [verificación](docs/verificacion.md).\n` }), 'AGENTS.md:16', '"docs/verificacion.md"');
  });

  it('falla con una ruta en código en línea que no existe', async () => {
    await assertFails(project({ 'docs/guia.md': 'El proxy reenvía con `frontend/nginx.conf`.\n' }), 'docs/guia.md:1', '"frontend/nginx.conf"');
  });

  it('no revisa los bloques de código ni el código en línea con espacios: quedan fuera del contrato', async () => {
    const doc = ['Corré `node scripts/no-existe.mjs --rapido`.', '', `${FENCE}sh`, 'node tools/Falta/run.mjs', FENCE, ''].join('\n');
    const result = await check(project({ 'docs/guia.md': doc }));
    assert.equal(result.code, 0, result.output);
  });

  it('resuelve ./ y ../ solo desde la carpeta del doc', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `./check-structure.mjs` en esta carpeta.\n' }), 'docs/guia.md:1', '"./check-structure.mjs"');
    const result = await check(project({ 'docs/guia.md': 'Ver `./conventions.md` y `../dune/gates/check-structure.mjs`.\n' }));
    assert.equal(result.code, 0, result.output);
  });

  it('sigue leyendo después de una cerca de cierre con sangría', async () => {
    await assertFails(project({ 'AGENTS.md': `${VALID_DOC}\nY \`backend/Features/Tasks/\`.\n` }), 'AGENTS.md:16', '"backend/Features/Tasks/"');
  });

  it('falla con una carpeta de la raíz seguida de un segmento que no existe', async () => {
    await assertFails(project({ 'docs/guia.md': 'Los gates viven en `dune/checks`.\n' }), '"dune/checks"');
  });

  it('falla con un link al template que no está fijado a un sha', async () => {
    await assertFails(project({ 'docs/guia.md': `Ver [Tasks](${REPO}/tree/main/backend/Features/Tasks).\n` }), 'docs/guia.md:1', 'no un sha de 40 caracteres');
  });

  it('falla con una excepción que no corresponde a ninguna ruta que falte', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `docs/conventions.md`.<!-- ruta-no-existe: docs/conventions.md (vieja) -->\n' }), 'la excepción de "docs/conventions.md"');
  });

  it('falla con una excepción sin motivo', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `docs/falta.md`.<!-- ruta-no-existe: docs/falta.md () -->\n' }), '"docs/falta.md"');
  });

  it('falla si las dos copias de una skill difieren y pasa si son iguales', async () => {
    const skill = '---\nname: agregar-feature\n---\n';
    const same = await check(project({ '.agents/skills/agregar-feature/SKILL.md': skill, '.claude/skills/agregar-feature/SKILL.md': skill }));
    assert.equal(same.code, 0, same.output);
    await assertFails(
      project({ '.agents/skills/agregar-feature/SKILL.md': skill, '.claude/skills/agregar-feature/SKILL.md': `${skill}Otra.\n` }),
      'la skill "agregar-feature": .agents/skills/agregar-feature/SKILL.md y .claude/skills/agregar-feature/SKILL.md difieren',
    );
    await assertFails(
      project({ '.agents/skills/agregar-feature/SKILL.md': skill, '.agents/skills/agregar-feature/patrones.md': '# P\n', '.claude/skills/agregar-feature/SKILL.md': skill }),
      'falta .claude/skills/agregar-feature/patrones.md',
    );
  });

  it('falla si una skill está en una sola de las dos carpetas', async () => {
    const skill = '---\nname: agregar-feature\n---\n';
    await assertFails(project({ '.agents/skills/agregar-feature/SKILL.md': skill }), 'falta .claude/skills/agregar-feature/SKILL.md');
    await assertFails(project({ '.claude/skills/agregar-feature/SKILL.md': skill }), 'falta .agents/skills/agregar-feature/SKILL.md');
  });

  it('lee lo que CommonMark reconoce en varias líneas y en citas', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver [la guía](\ndocs/ausente-1.md).\n' }), 'docs/guia.md:2: el link nombra "docs/ausente-1.md"');
    await assertFails(project({ 'docs/guia.md': 'Ver [g].\n\n[g]:\n  docs/ausente-2.md\n' }), 'docs/guia.md:4: el link nombra "docs/ausente-2.md"');
    await assertFails(project({ 'docs/guia.md': 'Ver [g].\n\n> [g]: docs/ausente-3.md\n' }), '"docs/ausente-3.md"');
    await assertFails(project({ 'docs/guia.md': '> Ver `docs/ausente-4.md`.\n' }), '"docs/ausente-4.md"');
    await assertFails(project({ 'docs/guia.md': '- Paso:\n\n  Ver `docs/ausente-5.md`.\n' }), '"docs/ausente-5.md"');
  });

  it('lee rutas con + y enlaces automáticos al template', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `docs/guia+ejemplo.md`.\n' }), '"docs/guia+ejemplo.md"');
    await assertFails(project({ 'docs/guia.md': `Ver <${REPO}/tree/main/backend/Features/Projects>.\n` }), 'docs/guia.md:1', 'no un sha de 40 caracteres');
  });

  it('una excepción vale para su ruta en todo el doc y para ninguna otra', async () => {
    const same = 'Ver `docs/ausente.md`.<!-- ruta-no-existe: docs/ausente.md (adrede) -->\n\nY otra vez `./ausente.md` y [el link](ausente.md).\n';
    const excused = await check(project({ 'docs/guia.md': same.replace('[el link](ausente.md)', '[el link](../docs/ausente.md)') }));
    assert.equal(excused.code, 0, excused.output);
    const other = 'Ver `docs/ausente.md`.<!-- ruta-no-existe: docs/ausente.md (adrede) -->\nY `docs/otra-ausente.md`.\n';
    await assertFails(project({ 'docs/guia.md': other }), 'docs/guia.md:2: el texto nombra "docs/otra-ausente.md"');
  });

  it('una excepción se compara con la ruta resuelta de cada mención', async () => {
    const twoPaths = 'Ver `backend/Features/Users/Retirada.cs`.<!-- ruta-no-existe: backend/Features/Users/Retirada.cs (adrede) -->\nY [el link](backend/Features/Users/Retirada.cs).\n';
    await assertFails(project({ 'docs/guia.md': twoPaths }), 'el link nombra "backend/Features/Users/Retirada.cs"', 'FAIL (1)');
    const samePath = 'Ver `docs/Retirada.md`.<!-- ruta-no-existe: docs/Retirada.md (adrede) -->\nY `docs/./Retirada.md`.\n';
    const ok = await check(project({ 'docs/guia.md': samePath }));
    assert.equal(ok.code, 0, ok.output);
    const spaced = 'Ver [la guía](Guía%20retirada.md).<!-- ruta-no-existe: "./Guía retirada.md" (adrede) -->\n';
    const quoted = await check(project({ 'docs/guia.md': spaced }));
    assert.equal(quoted.code, 0, quoted.output);
  });

  it('la excepción que propone el mensaje, pegada tal cual, excusa la mención', async () => {
    for (const doc of ['Ver [la guía vieja](guia-vieja.md).\n', 'Ver [la raíz](/docs/retirada.md).\n', 'Ver [la vieja](Guía%20vieja.md).\n']) {
      const failed = await check(project({ 'docs/guia.md': doc }));
      assert.equal(failed.code, 1, failed.output);
      const suggested = failed.output.match(/<!-- ruta-no-existe: .+? \(motivo\) -->/)[0];
      const fixed = await check(project({ 'docs/guia.md': doc.replace('\n', `${suggested}\n`) }));
      assert.equal(fixed.code, 0, `${suggested}\n${fixed.output}`);
    }
  });

  it('** vale por ninguna carpeta o por varias', async () => {
    const ok = await check(project({ 'docs/guia.md': 'Ver `dune/gates/**/check-structure.mjs` y `backend/**/UsersPermissions.cs`.\n' }));
    assert.equal(ok.code, 0, ok.output);
    await assertFails(project({ 'docs/guia.md': 'Ver `dune/gates/**/falta.mjs`.\n' }), '"dune/gates/**/falta.mjs"');
  });

  it('una carpeta que se llama como un tipo MIME no esconde una ruta de archivo', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `image/logo.png`.\n' }), '"image/logo.png"');
    const ok = await check(project({ 'docs/guia.md': 'Responde `application/vnd.api+json` o `text/plain`.\n' }));
    assert.equal(ok.code, 0, ok.output);
  });

  it('una excepción partida en varias líneas de su comentario vale', async () => {
    const doc = 'Ver `docs/retirada.md`.\n\n<!-- ruta-no-existe: docs/retirada.md\n(se borró a propósito) -->\n';
    const ok = await check(project({ 'docs/guia.md': doc }));
    assert.equal(ok.code, 0, ok.output);
  });

  it('una excepción mostrada como código no cuenta', async () => {
    const ok = await check(project({ 'docs/guia.md': 'La sintaxis es `<!-- ruta-no-existe: <ruta> (motivo) -->`.\n' }));
    assert.equal(ok.code, 0, ok.output);
  });

  it('un link a la raíz del proyecto existe', async () => {
    const ok = await check(project({ 'docs/guia.md': 'Ver [la raíz](../) y [esta carpeta](./).\n' }));
    assert.equal(ok.code, 0, ok.output);
  });

  it('una carpeta nombrada con / final tiene que ser una carpeta', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `backend/Features/Users/Access/UsersPermissions/`.\n' }), '"backend/Features/Users/Access/UsersPermissions/"');
    await assertFails(project({ 'docs/guia.md': 'Ver [c](conventions.md/).\n' }), '"conventions.md/"');
  });

  it('lee un link al template sin esquema', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver [x](//github.com/tobiasesquivel/full-stack-template/blob/main/x.md).\n' }), 'no un sha de 40 caracteres');
  });

  it('ubica cada mención en su línea para el mensaje', async () => {
    await assertFails(project({ 'docs/guia.md': 'Primera línea.\nVer [la vieja](guia%20vieja.md).\n' }), 'docs/guia.md:2: el link nombra "guia vieja.md"');
    await assertFails(project({ 'docs/guia.md': '# Título\n\n[g]:\n  ausente.md\n' }), 'docs/guia.md:4: el link nombra "ausente.md"');
  });

  it('compara el dominio sin mayúsculas y acepta una carpeta ignorada', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver [x](https://GitHub.com/TobiasEsquivel/Full-Stack-Template/blob/main/x.md).\n' }), 'no un sha de 40 caracteres');
    const ignored = await check(project({ '.gitignore': 'otel-export/\nartifacts/\n', 'docs/guia.md': 'La evidencia va en `artifacts/`.\n' }));
    assert.equal(ignored.code, 0, ignored.output);
  });

  it('resuelve desde la raíz una ruta que empieza con una carpeta de la raíz', async () => {
    await assertFails(project({ 'docs/docs/guia.md': '# G\n', 'docs/README.md': 'Ver `docs/guia.md`.\n' }), 'docs/README.md:1', '"docs/guia.md"');
  });

  it('consulta .gitignore con la ruta resuelta', async () => {
    await assertFails(project({ '.gitignore': 'otel-export/\n/guia.md\n', 'docs/README.md': 'Ver [g](./guia.md).\n' }), 'docs/README.md:1', '"./guia.md"');
    const ok = await check(project({ '.gitignore': 'otel-export/\n/docs/guia.md\n', 'docs/README.md': 'Ver [g](./guia.md).\n' }));
    assert.equal(ok.code, 0, ok.output);
  });

  it('una regla de .gitignore anclada a la raíz excusa una ruta que se busca por sufijo', async () => {
    const ok = await check(project({ '.gitignore': '/otel-export/\n', 'docs/operacion/runbook.md': 'La traza queda en `otel-export/traces.json`.\n' }));
    assert.equal(ok.code, 0, ok.output);
  });

  it('decodifica cada segmento del destino, también %23', async () => {
    const ok = await check(project({ 'docs/guia#vigente.md': '# G\n', 'docs/README.md': 'Ver [g](guia%23vigente.md).\n' }));
    assert.equal(ok.code, 0, ok.output);
  });

  it('lee rutas dentro de una tabla', async () => {
    await assertFails(project({ 'docs/guia.md': '| Patrón | Caso |\n|---|---|\n| Comando | `backend/Features/Users/Falta/` |\n' }), 'docs/guia.md:3', '"backend/Features/Users/Falta/"');
  });

  it('lee el destino de un link con paréntesis balanceados, como CommonMark', async () => {
    const files = project({ 'docs/guia-(vigente).md': '# Guía\n', 'docs/indice.md': 'Ver [la guía](guia-(vigente).md) y [la vieja](guia-(vieja).md).\n' });
    await assertFails(files, 'docs/indice.md:1: el link nombra "guia-(vieja).md"');
    const result = await check(project({ 'docs/guia-(vigente).md': '# Guía\n', 'docs/indice.md': 'Ver [la guía](guia-(vigente).md) y [<la otra>](<guia-(vigente).md>).\n' }));
    assert.equal(result.code, 0, result.output);
  });
});

const TEMPLATE_FILES = {
  '.template.config/template.json': JSON.stringify({
    sources: [{ source: './', modifiers: [{ include: ['docs/conventions.md', 'docs/adr/*.md', '.env.example'] }] }],
  }),
  '.template.config/proyecto/fst.json': JSON.stringify({ template: 'fst', origen: ORIGIN, repositorio: REPO }),
  'backend/Features/Tasks/Access/AuthSessionClient.cs': '',
  [`backend/Hosts/Tasks/${RENAMED}.Tasks.csproj`]: '',
  'docs/evolucion/progreso.md': '',
  'docs/adr/0001-x.md': `Pendiente en [progreso.md](${'..'}/evolucion/progreso.md).\n`,
};

const template = (extra = {}) => ({
  ...TEMPLATE_FILES,
  'docs/conventions.md': `Cliente: [AuthSessionClient.cs](${REPO}/tree/main/backend/Features/Tasks/Access/AuthSessionClient.cs).\n`,
  'docs/laboratorio.md': 'Solo del laboratorio: `frontend/no-existe.ts`.\n',
  '.template.config/proyecto/AGENTS.md': `Ver [SKILL.md](.agents/skills/x/SKILL.md) y [Tasks](${REPO}/tree/${ORIGIN}/backend/Hosts/Tasks).\n`,
  ...extra,
});

describe('check-doc-paths en el repo del template', { concurrency: true }, () => {
  it('pasa: revisa solo los docs que el template copia tal cual y los links al template de proyecto/', async () => {
    const result = await check(template());
    assert.equal(result.code, 0, result.output);
    assert.match(result.output, /2 docs/);
  });

  it('no exige usar en el repo las excepciones de proyecto/, que se revisan en el proyecto generado', async () => {
    const result = await check(template({ '.template.config/proyecto/AGENTS.md': 'Ver `docs/retirada.md`.<!-- ruta-no-existe: docs/retirada.md (adrede) -->\n' }));
    assert.equal(result.code, 0, result.output);
  });

  it('falla con una ruta que no existe en un doc que el template copia tal cual', async () => {
    await assertFails(template({ 'docs/adr/0002-y.md': 'Ver `backend/Features/Projects/`.\n' }), 'docs/adr/0002-y.md:1', '"backend/Features/Projects/"');
  });

  it('falla con un link al template que dotnet new no fija', async () => {
    await assertFails(template({ 'docs/conventions.md': `Ver [x](${REPO}/blob/main/backend/Features/Tasks/Access/AuthSessionClient.cs).\n` }), 'docs/conventions.md:1', '"blob/main"');
    await assertFails(template({ 'docs/conventions.md': `Ver [x](${REPO}/tree/0a1b2c3/backend/Features/Tasks).\n` }), 'docs/conventions.md:1', '"tree/0a1b2c3"');
  });

  it('acepta un link a código que ya no está, fijado a un sha de 40 caracteres, salvo que dotnet new lo renombre', async () => {
    const removed = 'a'.repeat(40);
    const result = await check(template({ 'docs/conventions.md': `Ver [x](${REPO}/tree/${removed}/backend/Hosts/Viejo).\n` }));
    assert.equal(result.code, 0, result.output);
    await assertFails(template({ 'docs/conventions.md': `Ver [x](${REPO}/blob/${removed}/backend/Hosts/Viejo/${RENAMED}.Viejo.csproj).\n` }), 'reescribe ese nombre (sourceName)');
  });

  it('falla con un link al template que nombra una ruta inexistente o un archivo que dotnet new renombra', async () => {
    await assertFails(template({ 'docs/conventions.md': `Ver [x](${REPO}/tree/main/backend/Features/Tasks/Falta.cs).\n` }), 'no existe en este commit del template');
    await assertFails(
      template({ '.template.config/proyecto/AGENTS.md': `Ver [x](${REPO}/blob/${ORIGIN}/backend/Hosts/Tasks/${RENAMED}.Tasks.csproj).\n` }),
      '.template.config/proyecto/AGENTS.md:1',
      'reescribe ese nombre (sourceName)',
    );
  });
});
