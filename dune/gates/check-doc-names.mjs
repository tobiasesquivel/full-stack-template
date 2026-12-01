import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';
import { TEMPLATE_CONFIG, TEMPLATE_PROJECT, codePath, projectFiles, sharedDocs, templateLink, templateRepository } from './check-doc-paths.mjs';

const MarkdownIt = createRequire(fileURLToPath(new URL('../package.json', import.meta.url)))('markdown-it');
const markdownParser = new MarkdownIt({ html: true });
const NAME = /^[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*(?:\([^\s()]*\))?$/;
const TYPE_SHAPED = /^I?[A-Z][a-z0-9]+(?:[A-Z][a-z0-9]*)+$/;
const IDENTIFIER = /[A-Za-z_][A-Za-z0-9_]*/g;
const CONFIG_FILE = /(?:\.(?:csproj|props|targets|slnx|ya?ml)|(?:^|\/)appsettings[^/]*\.json)$/;
const CSHARP = /\.cs(?:\.txt)?$/;
const TOOL_TESTS = /^(?:dune\/Dune\.Analyzers\.Tests|tools\/Molde\.Tests)\//;
const ABSENT = /<!--\s*nombre-no-existe:\s*([^()]*?)\s*\(\s*([^)\s][^)]*)\)\s*-->/g;
const LABORATORY_BLOCK = /<!--#if \(LABORATORIO\) -->[\s\S]*?<!--#endif -->/g;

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

function csharpCode(source, { keepStrings }) {
  return scanCode(source, 0, { keepStrings, untilBrace: false }).code;
}

function scanCode(source, from, { keepStrings, untilBrace }) {
  let code = '';
  let depth = 0;
  let i = from;
  while (i < source.length) {
    const rest = source.slice(i, i + 2);
    if (untilBrace && source[i] === '}' && depth === 0) return { code, end: i };
    if (untilBrace && (source[i] === '{' || source[i] === '}')) depth += source[i] === '{' ? 1 : -1;
    if (rest === '//') {
      while (i < source.length && source[i] !== '\n') i += 1;
      continue;
    }
    if (rest === '/*') {
      const end = source.indexOf('*/', i + 2);
      i = end === -1 ? source.length : end + 2;
      code += ' ';
      continue;
    }
    const literal = /^[$@"']/.test(source[i]) ? source.slice(i).match(/^\$*@?\$*("{3,}|"|')/) : null;
    if (!literal) {
      code += source[i];
      i += 1;
      continue;
    }
    const skipped = skipLiteral(source, i, literal, keepStrings);
    code += skipped.code;
    i = skipped.end;
  }
  return { code, end: i };
}

function skipLiteral(source, start, literal, keepStrings) {
  const quote = literal[1];
  const verbatim = literal[0].includes('@');
  const interpolated = literal[0].includes('$');
  let holes = '';
  let i = start + literal[0].length;
  if (quote.length >= 3) {
    const end = source.indexOf(quote, i);
    i = end === -1 ? source.length : end + quote.length;
  } else {
    while (i < source.length) {
      const char = source[i];
      if (interpolated && char === '{' && source[i + 1] !== '{') {
        const hole = scanCode(source, i + 1, { keepStrings, untilBrace: true });
        holes += ` ${hole.code}`;
        i = hole.end + 1;
      } else if (interpolated && (char === '{' || char === '}') && source[i + 1] === char) {
        i += 2;
      } else if (verbatim && char === '"' && source[i + 1] === '"') {
        i += 2;
      } else if (verbatim && char === '"') {
        i += 1;
        break;
      } else if (!verbatim && char === '\\') {
        i += 2;
      } else {
        i += 1;
        if (!verbatim && (char === quote || char === '\n')) break;
      }
    }
  }
  return { code: ` ${keepStrings ? source.slice(start, i) : ''} ${holes} `, end: i };
}

function travelledFiles(root, files) {
  const { sources = [] } = JSON.parse(readFileSync(path.join(root, TEMPLATE_CONFIG), 'utf8'));
  return files.filter(file =>
    sources.some(({ source = './', exclude = [] }) => {
      const base = source.replace(/^\.\/?/, '').replace(/\/+$/, '');
      if (base && !file.startsWith(`${base}/`)) return false;
      const relative = base ? file.slice(base.length + 1) : file;
      return !exclude.some(glob => path.posix.matchesGlob(relative, glob));
    }));
}

function declaredTypes(files) {
  return new Set(files
    .filter(file => file.endsWith('.cs'))
    .map(file => path.posix.basename(file, '.cs').replace(/\.Designer$/, '').replace(/^\d+_/, '')));
}

function templateOnlyTypes(files, travelled) {
  const travelledTypes = declaredTypes(travelled);
  return new Set([...declaredTypes(files)].filter(type => !travelledTypes.has(type)));
}

function codeIdentifiers(root, files) {
  const identifiers = new Set();
  for (const file of files) {
    const csharp = CSHARP.test(file);
    if ((!csharp && !CONFIG_FILE.test(file)) || TOOL_TESTS.test(file)) continue;
    const text = readFileSync(path.join(root, file), 'utf8');
    const code = csharp ? csharpCode(text, { keepStrings: !file.startsWith('dune/') }) : text;
    for (const match of code.matchAll(IDENTIFIER)) identifiers.add(match[0]);
  }
  return identifiers;
}

function codeMentions(markdown, repository) {
  const lines = markdown.split(/\r?\n/);
  const names = [];
  const declared = [];
  const lastLine = new Map();
  const addDeclarations = (html, firstLine) => {
    for (const match of html.matchAll(ABSENT)) {
      declared.push({ names: match[1].split(/\s+/).filter(Boolean), line: firstLine + html.slice(0, match.index).split('\n').length });
    }
  };
  for (const block of markdownParser.parse(markdown, {})) {
    if (block.type === 'html_block') addDeclarations(block.content, block.map[0]);
    if (block.type !== 'inline') continue;
    const links = [];
    for (const child of block.children) {
      if (child.type === 'html_inline') addDeclarations(child.content, lines.findIndex((line, index) => index >= (block.map?.[0] ?? 0) && line.includes(child.content)));
      else if (child.type === 'link_open') links.push(templateLink(child.attrGet('href') ?? '', repository) !== null);
      else if (child.type === 'link_close') links.pop();
      else if (child.type === 'code_inline') {
        const text = child.content.trim();
        if (!NAME.test(text) || codePath(text)) continue;
        const parts = text.replace(/\(.*\)$/, '').split('.').filter(part => TYPE_SHAPED.test(part));
        if (!parts.length) continue;
        const from = Math.max(block.map?.[0] ?? 0, (lastLine.get(text) ?? -1) + 1);
        const at = lines.findIndex((line, index) => index >= from && line.includes(child.content));
        const line = at === -1 ? from : at;
        lastLine.set(text, line);
        names.push({ text, parts, linked: links.includes(true), line: line + 1 });
      }
    }
  }
  return { names, declared };
}

function checkDoc(doc, markdown, { identifiers, templateOnly, pinned, exact, repository }) {
  const { names, declared } = codeMentions(markdown, repository);
  const used = new Set();
  const violations = [];
  for (const name of names) {
    if (name.linked) continue;
    for (const part of name.parts.filter(entry => templateOnly.has(entry) || !identifiers.has(entry))) {
      const declaration = templateOnly.has(part) ? null : declared.find(entry => entry.names.includes(part));
      if (declaration) {
        used.add(`${declaration.line}:${part}`);
      } else if (templateOnly.has(part)) {
        violations.push(`${doc}:${name.line}: el texto nombra \`${name.text}\`, y "${part}" es código del template que no viaja al proyecto. Hacé de la mención un link a ese archivo en el template (${pinned}) y decí que es un ejemplo del template, o describí el código que sí viaja.`);
      } else {
        violations.push(`${doc}:${name.line}: el texto nombra \`${name.text}\`, y "${part}" no aparece en el código de este proyecto. Corregí el nombre o sacá la mención. Si es código del template que no viaja, hacé de la mención un link a ese archivo en el template (${pinned}). Si falta a propósito (es de una librería o del framework, o el doc cuenta su historia), declaralo una vez en este doc: <!-- nombre-no-existe: ${part} (motivo) -->`);
      }
    }
  }
  for (const { names, line } of exact ? declared : []) {
    for (const name of names.filter(entry => !used.has(`${line}:${entry}`))) {
      violations.push(`${doc}:${line}: la excepción de "${name}" no corresponde a ningún nombre que falte en este doc: borrala`);
    }
  }
  return violations;
}

function main() {
  const { root } = parseArgs(process.argv.slice(2));
  const isTemplate = existsSync(path.join(root, TEMPLATE_CONFIG));
  const files = projectFiles(root);
  const travelled = isTemplate ? travelledFiles(root, files) : files;
  const identifiers = codeIdentifiers(root, travelled);
  const templateOnly = isTemplate ? templateOnlyTypes(files, travelled) : new Set();
  const docs = isTemplate
    ? [...sharedDocs(root, files), ...files.filter(file => file.startsWith(`${TEMPLATE_PROJECT}/`) && file.endsWith('.md'))]
    : files.filter(file => file.endsWith('.md'));
  const repository = templateRepository(root, isTemplate);
  const pinned = isTemplate ? 'tree/main/<ruta>, que dotnet new fija al sha de origen' : 'tree/<sha de origen de fst.json>/<ruta>';
  const violations = docs.flatMap(doc => {
    const markdown = readFileSync(path.join(root, doc), 'utf8');
    return checkDoc(doc, isTemplate ? markdown.replace(LABORATORY_BLOCK, block => block.replace(/[^\n]/g, '')) : markdown, { identifiers, templateOnly, pinned, exact: !isTemplate, repository });
  });

  if (violations.length) {
    for (const violation of violations) console.error(violation);
    console.error(`check-doc-names: FAIL (${violations.length}). Revisa el código en línea de una sola palabra con forma de nombre de C# (identificadores separados por puntos, con "(...)" opcional al final) que tiene una parte en PascalCase de dos palabras o más. Esa parte tiene que aparecer en el código del proyecto (C# y plantillas .cs.txt de Molde fuera de los comentarios, con los strings salvo en dune/ y sin los tests de Dune y Molde; .csproj, .props, .targets, .slnx, .yml y appsettings*.json), ser el texto de un link al template (el repositorio de fst.json) o estar declarada con <!-- nombre-no-existe: ... (motivo) -->. En el repo del template, un nombre que existe en el laboratorio y no viaja solo se acepta como link.`);
    process.exit(1);
  }
  console.log(`check-doc-names: OK (${docs.length} docs${isTemplate ? ' que viajan, contra el código que viaja' : ''})`);
}

if (path.resolve(process.argv[1] ?? '') === fileURLToPath(import.meta.url)) main();
