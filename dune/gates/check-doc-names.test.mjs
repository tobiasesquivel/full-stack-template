import { strict as assert } from 'node:assert';
import { describe, it } from 'node:test';
import { mkdtemp, mkdir, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFile, execFileSync } from 'node:child_process';
import { promisify } from 'node:util';

const run = promisify(execFile);
const script = path.join(path.dirname(fileURLToPath(import.meta.url)), 'check-doc-names.mjs');
const REPO = 'https://github.com/tobiasesquivel/full-stack-template';
const FENCE = '```';

const PROJECT_FILES = {
  'backend/Features/Users/UsersModule.cs': [
    'namespace Acme.Features.Users;',
    '',
    '// Un comentario que nombra ComentarioSolo no cuenta.',
    'internal sealed class UsersModule : IUsersModule',
    '{',
    '    public Task<string> FindDisplayNameAsync(string id) => Task.FromResult("Users.NotFound TablaDeTexto");',
    '    private const char Quote = \'"\';',
    '    private static readonly string Verbatim = @"un ""texto"" VerbatimSolo";',
    '    private static readonly string Raw = """',
    '        RawSolo',
    '        """;',
    '}',
    '',
  ].join('\n'),
  'backend/Hosts/Monolith/appsettings.json': '{ "AccountClosure": { "RemoteParticipants": [] } }\n',
  'backend/Hosts/Monolith/Acme.csproj': '<Project><ItemGroup><PackageReference Include="WolverineFx.RabbitMQ" /></ItemGroup></Project>\n',
  'tools/Molde/Plantillas/feature/Entidad.cs.txt': 'internal sealed class {{Entidad}} { public DateTimeOffset UpdatedAt { get; private set; } }\n',
  'fst.json': JSON.stringify({ template: 'fst', repositorio: REPO }),
  'dune/Dune.Analyzers/Rules.cs': 'internal static class Rules { public const string Text = "SoloEnUnStringDeDune"; }\n',
  'dune/Dune.Analyzers/Interpolated.cs': [
    'internal static class Interpolated',
    '{',
    '    public static string A => $"{M("FantasmaSolo")}";',
    '    public static string B => $"{M("//")}"; public static int HuecoReal => 1;',
    '    public static string C => $@"{{x}} ""{ HuecoVerbatim }"" ";',
    '    private static string M(string s) => s;',
    '}',
    'internal sealed class TipoDespuesDeLaInterpolacion { }',
    '',
  ].join('\n'),
  'dune/Dune.Analyzers.Tests/RulesTests.cs': 'public sealed class RulesTests { private const string FixtureSolo = "x"; }\n',
};

const VALID_DOC = [
  '# Guía',
  '',
  'La puerta es `IUsersModule.FindDisplayNameAsync` y la implementa `UsersModule`; el código de error es `Users.NotFound` y la tabla `TablaDeTexto`.',
  'La configuración vive en `RemoteParticipants`, el bus en `WolverineFx.RabbitMQ` y Molde genera `UpdatedAt`. Los textos `VerbatimSolo` y `RawSolo` cuentan.',
  `El ejemplo del template es [\`LiveOwner\`](${REPO}/tree/${'a'.repeat(40)}/backend/Features/Tasks/Domain/LiveOwner.cs).`,
  'EF Core no deja usar `ApplyConfigurationsFromAssembly`.<!-- nombre-no-existe: ApplyConfigurationsFromAssembly (método de EF Core que la regla prohíbe) -->',
  'Fuera de alcance: `Tasks`, `backend/Features/Tasks/TaskItem.cs`, `IOwnedResource<TaskItem>`, `new TaskItem()` y `DUNE0039`.',
  '',
  `${FENCE}cs`,
  'var x = new InventadoEnUnBloque();',
  FENCE,
  '',
].join('\n');

async function makeProject(files) {
  const dir = await mkdtemp(path.join(tmpdir(), 'dune-doc-names-'));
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

async function assertFails(files, ...expected) {
  const result = await check(files);
  assert.equal(result.code, 1, result.output);
  for (const text of expected) assert.ok(result.output.includes(text), `falta "${text}" en:\n${result.output}`);
}

const project = (extra = {}) => ({ ...PROJECT_FILES, 'AGENTS.md': VALID_DOC, ...extra });

describe('check-doc-names en el proyecto generado', () => {
  it('pasa con nombres del código, de la configuración y de Molde, un link al template, una excepción declarada y lo que queda fuera de alcance', async () => {
    const result = await check(project());
    assert.equal(result.code, 0, result.output);
    assert.match(result.output, /check-doc-names: OK \(1 docs\)/);
  });

  it('falla con un tipo inventado, con su línea', async () => {
    await assertFails(project({ 'docs/conventions.md': '# C\n\nLa prueba es `ListaInventadaTests`.\n' }), 'docs/conventions.md:3', '"ListaInventadaTests" no aparece en el código de este proyecto', '<!-- nombre-no-existe: ListaInventadaTests (motivo) -->');
  });

  it('marca cada parte que falta de un nombre con puntos y argumentos', async () => {
    await assertFails(project({ 'docs/c.md': 'El endpoint usa `TaskAccess.CallerOf(user)`.\n' }), '"TaskAccess" no aparece', '"CallerOf" no aparece');
  });

  it('no cuenta un nombre que solo está en un comentario, en un string de dune/ o en los tests de Dune', async () => {
    for (const name of ['ComentarioSolo', 'SoloEnUnStringDeDune', 'FixtureSolo']) {
      await assertFails(project({ 'docs/c.md': `Ver \`${name}\`.\n` }), `"${name}" no aparece`);
    }
  });

  it('no toma como excepción la que el doc muestra como código, y sí la de un bloque HTML', async () => {
    await assertFails(project({ 'docs/c.md': 'Se escribe `<!-- nombre-no-existe: TipoX (motivo) -->`. Ver `TipoX`.\n' }), '"TipoX" no aparece');
    const result = await check(project({ 'docs/c.md': 'Ver `TipoX`.\n\n<!-- nombre-no-existe: TipoX (de una librería) -->\n' }));
    assert.equal(result.code, 0, result.output);
  });

  it('lee como código los huecos de una interpolación, con comillas y // adentro, y no sus strings', async () => {
    const result = await check(project({ 'docs/c.md': 'Ver `HuecoReal`, `HuecoVerbatim` y `TipoDespuesDeLaInterpolacion`.\n' }));
    assert.equal(result.code, 0, result.output);
    await assertFails(project({ 'docs/c.md': 'Ver `FantasmaSolo`.\n' }), '"FantasmaSolo" no aparece');
  });

  it('solo excusa un link al repositorio del template, no a otro sitio', async () => {
    for (const href of ['https://example.com/LiveOwner.cs', 'mailto:alguien@example.com', 'https://github.com/otro/repo/tree/main/LiveOwner.cs']) {
      await assertFails(project({ 'docs/c.md': `Ver [\`LiveOwner\`](${href}).\n` }), '"LiveOwner" no aparece');
    }
  });

  it('falla con una excepción que no corresponde a ningún nombre que falte', async () => {
    await assertFails(project({ 'docs/c.md': 'Ver `UsersModule`.<!-- nombre-no-existe: UsersModule (de más) -->\n' }), 'docs/c.md:1', 'la excepción de "UsersModule" no corresponde');
  });
});

const TEMPLATE_JSON = JSON.stringify({
  sources: [
    {
      source: './',
      target: './',
      exclude: ['.template.config/**/*', 'docs/**', 'backend/Features/Tasks/**', 'backend/Tests/Support/HandlerCalls.cs'],
      modifiers: [{ include: ['docs/conventions.md'] }],
    },
    { source: '.template.config/proyecto/', target: './' },
  ],
});

const TEMPLATE_FILES = {
  '.template.config/proyecto/fst.json': JSON.stringify({ template: 'fst', origen: 'SHA-DEL-TEMPLATE', repositorio: REPO }),
  '.template.config/template.json': TEMPLATE_JSON,
  'backend/Features/Users/UsersModule.cs': 'internal sealed class UsersModule { }\n',
  'backend/Features/Tasks/Domain/LiveOwner.cs': 'internal readonly record struct LiveOwner(string Id);\n',
  'backend/Tests/Support/HandlerCalls.cs': 'internal static class HandlerCalls { }\n',
  'backend/Infrastructure/Messaging/Policy.cs': 'internal sealed class Policy { void M(Chain chain) => chain.HandlerCalls(); }\n',
  'docs/laboratorio.md': 'Solo del laboratorio: `InventadoDelLaboratorio`.\n',
};

const template = (extra = {}) => ({
  ...TEMPLATE_FILES,
  'docs/conventions.md': [
    '# Convenciones',
    '',
    `La puerta es \`UsersModule\`; el ejemplo de Tasks es [\`LiveOwner\`](${REPO}/tree/main/backend/Features/Tasks/Domain/LiveOwner.cs), en el template.`,
    '<!--#if (LABORATORIO) -->',
    '- En el laboratorio, `HandlerCalls` llama a un handler sin HTTP.',
    '<!--#endif -->',
    '',
  ].join('\n'),
  '.template.config/proyecto/AGENTS.md': 'La puerta es `UsersModule`.\n',
  ...extra,
});

describe('check-doc-names en el repo del template', () => {
  it('pasa: revisa solo los docs que viajan, sin los bloques LABORATORIO, contra el código que viaja', async () => {
    const result = await check(template());
    assert.equal(result.code, 0, result.output);
    assert.match(result.output, /2 docs que viajan/);
  });

  it('falla con un tipo que existe en el laboratorio y no viaja, aunque su nombre aparezca en el código que viaja, y no acepta la excepción declarada', async () => {
    await assertFails(template({ 'docs/conventions.md': 'Los tests usan `HandlerCalls`.\n' }), 'docs/conventions.md:1', '"HandlerCalls" es código del template que no viaja al proyecto');
    await assertFails(
      template({ 'docs/conventions.md': 'La entidad pide un `LiveOwner`.<!-- nombre-no-existe: LiveOwner (no corresponde) -->\n' }),
      '"LiveOwner" es código del template que no viaja al proyecto',
    );
  });

  it('no avisa de una excepción que sobra: el código que viaja es una cota, y eso se revisa en el proyecto generado', async () => {
    const result = await check(template({ '.template.config/proyecto/AGENTS.md': 'La puerta es `UsersModule`.<!-- nombre-no-existe: UsersModule (inicializar la regenera) -->\n' }));
    assert.equal(result.code, 0, result.output);
  });

  it('falla con un tipo inventado en un doc que viaja y en uno de proyecto/', async () => {
    await assertFails(template({ 'docs/conventions.md': 'Ver `TipoInventado`.\n' }), 'docs/conventions.md:1', '"TipoInventado" no aparece');
    await assertFails(template({ '.template.config/proyecto/AGENTS.md': 'Ver `LiveOwner`.\n' }), '.template.config/proyecto/AGENTS.md:1', '"LiveOwner" es código del template');
  });
});
