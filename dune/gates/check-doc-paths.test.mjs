import { strict as assert } from 'node:assert';
import { describe, it } from 'node:test';
import { mkdtemp, mkdir, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFile, execFileSync } from 'node:child_process';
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
  execFileSync('git', ['init', '-q'], { cwd: dir });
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

describe('check-doc-paths en el proyecto generado', () => {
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

  it('falla con una ruta dentro de un comando en línea y dentro de un bloque cercado', async () => {
    const doc = ['Corré `node scripts/no-existe.mjs --rapido`.', '', `${FENCE}sh`, 'node tools/Falta/run.mjs', FENCE, ''].join('\n');
    await assertFails(project({ 'docs/guia.md': doc }), 'docs/guia.md:1: el texto nombra "scripts/no-existe.mjs"', 'docs/guia.md:4: el texto nombra "tools/Falta/run.mjs"');
  });

  it('falla con un archivo sin carpeta que nombra un comando', async () => {
    await assertFails(project({ 'docs/guia.md': 'Corré `docker compose -f compose.legacy.yaml config`.\n' }), 'docs/guia.md:1', '"compose.legacy.yaml"');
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

  it('lee lo que CommonMark reconoce en varias líneas, en citas y en listas', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver [la guía](\ndocs/ausente-1.md).\n' }), 'docs/guia.md:2: el link nombra "docs/ausente-1.md"');
    await assertFails(project({ 'docs/guia.md': 'Ver [g].\n\n[g]:\n  docs/ausente-2.md\n' }), 'docs/guia.md:4: el link nombra "docs/ausente-2.md"');
    await assertFails(project({ 'docs/guia.md': 'Ver [g].\n\n> [g]: docs/ausente-3.md\n' }), '"docs/ausente-3.md"');
    await assertFails(project({ 'docs/guia.md': `> ${FENCE}sh\n> cat docs/ausente-4.md\n> ${FENCE}\n` }), 'docs/guia.md:2: el texto nombra "docs/ausente-4.md"');
    await assertFails(project({ 'docs/guia.md': '- Paso:\n\n  ```sh\n  cat docs/ausente-5.md\n  ```\n' }), 'docs/guia.md:4: el texto nombra "docs/ausente-5.md"');
    await assertFails(project({ 'docs/guia.md': 'Corré `cat\ndocs/ausente-6.md`.\n' }), 'docs/guia.md:2: el texto nombra "docs/ausente-6.md"');
  });

  it('lee rutas con + o con barras de Windows y enlaces automáticos al template', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `cat docs/guia+ejemplo.md`.\n' }), '"docs/guia+ejemplo.md"');
    await assertFails(project({ 'docs/guia.md': 'Corré `dotnet build .\\backend\\Hosts\\Obsoleto\\Servicio.csproj`.\n' }), '"./backend/Hosts/Obsoleto/Servicio.csproj"');
    await assertFails(project({ 'docs/guia.md': `Ver <${REPO}/tree/main/backend/Features/Projects>.\n` }), 'docs/guia.md:1', 'no un sha de 40 caracteres');
  });

  it('lee escapes dentro de <...> y paréntesis en una ruta de código', async () => {
    const ok = await check(project({ 'docs/guia-(vigente).md': '# G\n', 'docs/indice.md': 'Ver [g](<guia-\\(vigente\\).md>) y `cat docs/guia-(vigente).md`.\n' }));
    assert.equal(ok.code, 0, ok.output);
    await assertFails(project({ 'docs/guia.md': 'Corré `cat docs/guia-(ausente).md`.\n' }), '"docs/guia-(ausente).md"');
    await assertFails(project({ 'docs/guia.md': `${FENCE}sh\ndocker compose --file=docs/compose-(ausente).yaml config\n${FENCE}\n` }), '"docs/compose-(ausente).yaml"');
  });

  it('una excepción vale para su ruta en todo el doc y para ninguna otra', async () => {
    const same = 'Ver `docs/ausente.md`.<!-- ruta-no-existe: docs/ausente.md (adrede) -->\n\nY otra vez `docs\\ausente.md` y [el link](ausente.md).\n';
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
    const spaced = 'Corré `cat "docs/Guía retirada.md"`.<!-- ruta-no-existe: "docs/Guía retirada.md" (adrede) -->\n';
    const quoted = await check(project({ 'docs/guia.md': spaced }));
    assert.equal(quoted.code, 0, quoted.output);
  });

  it('la excepción que propone el mensaje, pegada tal cual, excusa la mención', async () => {
    for (const doc of ['Ver [la guía vieja](guia-vieja.md).\n', 'Ver [la raíz](/docs/retirada.md).\n', 'Ver `cat "docs/Guía retirada.md"`.\n']) {
      const failed = await check(project({ 'docs/guia.md': doc }));
      assert.equal(failed.code, 1, failed.output);
      const suggested = failed.output.match(/<!-- ruta-no-existe: .+? \(motivo\) -->/)[0];
      const fixed = await check(project({ 'docs/guia.md': doc.replace('\n', `${suggested}\n`) }));
      assert.equal(fixed.code, 0, `${suggested}\n${fixed.output}`);
    }
  });

  it('el código se lee como un shell: espacios y operadores separan, y un nombre con espacios va entre comillas', async () => {
    const files = { 'docs/Guía de uso.md': '# G\n', 'tools/resumen.sh': '' };
    const doc = [
      'Ver `"docs/Guía de uso.md"`, `./tools/resumen.sh docs/conventions.md`,',
      '`cat docs/conventions.md>/dev/null` y `ls backend/Features/<Feature>/Access/`.',
      '',
    ].join('\n');
    const ok = await check(project({ ...files, 'docs/guia.md': doc }));
    assert.equal(ok.code, 0, ok.output);
    await assertFails(project({ 'docs/guia.md': 'Ver `"docs/Guía vieja.md"`.\n' }), '"docs/Guía vieja.md"');
    await assertFails(project({ 'docs/guia.md': 'Corré `cat docs/guia-que-no-existe.md|head`.\n' }), '"docs/guia-que-no-existe.md"');
  });

  it('una ruta entre comillas puede tener & y apóstrofos', async () => {
    await assertFails(project({ 'docs/guia.md': 'Corré `cat "docs/Guía de despliegue & operación.md"`.\n' }), '"docs/Guía de despliegue & operación.md"');
    await assertFails(project({ 'docs/guia.md': 'Corré `cat "docs/Guía d\'Artagnan.md"`.\n' }), '"docs/Guía d\'Artagnan.md"');
  });

  it('** vale por ninguna carpeta o por varias', async () => {
    const ok = await check(project({ 'docs/guia.md': 'Corré `node --test dune/gates/**/check-structure.mjs` y `ls backend/**/UsersPermissions.cs`.\n' }));
    assert.equal(ok.code, 0, ok.output);
    await assertFails(project({ 'docs/guia.md': 'Corré `node --test dune/gates/**/falta.mjs`.\n' }), '"dune/gates/**/falta.mjs"');
  });

  it('entre comillas, una ruta puede tener cualquier carácter', async () => {
    await assertFails(project({ 'docs/guia.md': 'Corré `cat "docs/Guía de alertas, trazas y métricas.md"`.\n' }), '"docs/Guía de alertas, trazas y métricas.md"');
    const ok = await check(project({ 'docs/Notas; versión [1], 50%.md': '# N\n', 'docs/guia.md': 'Corré `cat "docs/Notas; versión [1], 50%.md"`.\n' }));
    assert.equal(ok.code, 0, ok.output);
  });

  it('lee un valor entre comillas de una opción y una comilla de otro tipo adentro', async () => {
    await assertFails(project({ 'docs/guia.md': 'Corré `docker compose --file="docs/Compose local, sin proxy.yaml" config`.\n' }), '"docs/Compose local, sin proxy.yaml"');
    await assertFails(project({ 'docs/guia.md': 'Corré `cat "docs/Guía d\'intégration, v2.md"`.\n' }), '"docs/Guía d\'intégration, v2.md"');
  });

  it('un tipo MIME entre comillas no es una ruta', async () => {
    const ok = await check(project({ 'docs/guia.md': 'Corré `Invoke-RestMethod -ContentType "application/json" -Uri $url`.\n' }));
    assert.equal(ok.code, 0, ok.output);
  });

  it('una carpeta que se llama como un tipo MIME no esconde una ruta de archivo', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `"image/Logo de portada.png"` y `image/logo.png`.\n' }), '"image/Logo de portada.png"', '"image/logo.png"');
    const ok = await check(project({ 'docs/guia.md': 'Responde `application/vnd.api+json` o `"text/plain"`.\n' }));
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

  it('una redirección de un comando no es una ruta', async () => {
    const ok = await check(project({ 'docs/guia.md': 'Corré `docker compose config >/dev/null` y `node dune/gates/check-structure.mjs 2>/dev/null`.\n' }));
    assert.equal(ok.code, 0, ok.output);
    await assertFails(project({ 'docs/guia.md': 'Corré `cat docs/conventions.md >docs/salida-que-no-existe.txt`.\n' }), '"docs/salida-que-no-existe.txt"');
  });

  it('una carpeta nombrada con / final tiene que ser una carpeta', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `backend/Features/Users/Access/UsersPermissions/`.\n' }), '"backend/Features/Users/Access/UsersPermissions/"');
    await assertFails(project({ 'docs/guia.md': 'Ver [c](conventions.md/).\n' }), '"conventions.md/"');
  });

  it('lee un espacio escapado y un link al template sin esquema', async () => {
    await assertFails(project({ 'docs/guia.md': 'Corré `cat docs/operacion\\ slos.md`.\n' }), '"docs/operacion slos.md"');
    await assertFails(project({ 'docs/guia.md': 'Ver [x](//github.com/tobiasesquivel/full-stack-template/blob/main/x.md).\n' }), 'no un sha de 40 caracteres');
  });

  it('ubica cada mención en su línea para el mensaje', async () => {
    await assertFails(project({ 'docs/guia.md': 'Primera línea.\nVer [la vieja](guia%20vieja.md).\n' }), 'docs/guia.md:2: el link nombra "guia vieja.md"');
    await assertFails(project({ 'docs/guia.md': '# Título\n\n[g]:\n  ausente.md\n' }), 'docs/guia.md:4: el link nombra "ausente.md"');
  });

  it('lee # y comillas en un comando, el dominio en mayúsculas y una carpeta ignorada', async () => {
    await assertFails(project({ 'docs/guia.md': 'Corré `cat docs/guia#retirada.md`.\n' }), '"docs/guia#retirada.md"');
    const quoted = await check(project({ 'docs/Guía de uso.md': '# G\n', 'docs/guia.md': "Corré `cat \"docs/Guía de uso.md\"` y `cat 'docs/Guía de uso.md'`.\n" }));
    assert.equal(quoted.code, 0, quoted.output);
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

  it('lee barras de Windows mezcladas y rutas dentro de una tabla', async () => {
    await assertFails(project({ 'docs/guia.md': 'Ver `docs\\guias/ausente.md`.\n' }), '"docs/guias/ausente.md"');
    await assertFails(project({ 'docs/guia.md': '| Patrón | Caso |\n|---|---|\n| Comando | `backend/Features/Users/Falta/` |\n' }), 'docs/guia.md:3', '"backend/Features/Users/Falta/"');
  });

  it('lee la ruta de una opción --nombre=valor', async () => {
    await assertFails(project({ 'docs/guia.md': 'Corré `docker compose --file=compose.legacy.yaml config`.\n' }), 'docs/guia.md:1', '"compose.legacy.yaml"');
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

describe('check-doc-paths en el repo del template', () => {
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
