import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';

const TEMPLATE_CONFIG = '.template.config/template.json';
const TEMPLATE_PROJECT = '.template.config/proyecto';
const ORIGIN_PLACEHOLDER = ['SHA', 'DEL', 'TEMPLATE'].join('-');
const RENAMED_ON_CREATE = new RegExp(['Template', 'App'].join(''), 'i');
const SKILL_ROOTS = ['.agents/skills', '.claude/skills'];
const SKIPPED_DIRS = new Set(['.git', 'node_modules', 'bin', 'obj']);
const FILE_EXTENSIONS = new Set([
  'cs', 'csproj', 'slnx', 'props', 'targets', 'json', 'yml', 'yaml', 'mjs', 'js', 'ts', 'sh', 'sql',
  'conf', 'toml', 'tsv', 'txt', 'html', 'css', 'md', 'xml', 'ps1', 'example',
]);
const MIME_TYPES = new Set(['application', 'text', 'image', 'audio', 'video', 'multipart', 'font', 'model', 'message']);
const PATH_TOKEN = /^(?:\.{1,2}\/)?[\p{L}\p{N}_.<>{}*()-]+(?:\/[\p{L}\p{N}_.<>{}*()-]+)*\/?$/u;
const ESCAPABLE = /[!-/:-@[-`{-~]/;
const EXCEPTION = /<!--\s*ruta-no-existe:\s*(\S+)\s+\(\s*([^)\s][^)]*)\)\s*-->/g;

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

function git(root, args) {
  return spawnSync('git', args, { cwd: root, encoding: 'utf8' });
}

function projectFiles(root) {
  const listed = git(root, ['ls-files', '-z', '--cached', '--others', '--exclude-standard']);
  if (listed.status === 0) return listed.stdout.split('\0').filter(file => file && existsSync(path.join(root, file)));
  const files = [];
  const walk = rel => {
    for (const entry of readdirSync(path.join(root, rel), { withFileTypes: true })) {
      if (entry.isDirectory() && SKIPPED_DIRS.has(entry.name)) continue;
      const child = rel ? `${rel}/${entry.name}` : entry.name;
      if (entry.isDirectory()) walk(child);
      else files.push(child);
    }
  };
  walk('');
  return files;
}

function withFolders(files) {
  const paths = new Set(files);
  for (const file of files) {
    for (let dir = path.posix.dirname(file); dir !== '.'; dir = path.posix.dirname(dir)) paths.add(dir);
  }
  return paths;
}

function ignoredByGit(root, target) {
  return git(root, ['check-ignore', '--quiet', '--no-index', target]).status === 0;
}

function templateRepository(root, isTemplate) {
  const config = path.join(root, isTemplate ? TEMPLATE_PROJECT : '', 'fst.json');
  if (!existsSync(config)) return null;
  return JSON.parse(readFileSync(config, 'utf8')).repositorio?.replace(/^https?:\/\//, '').replace(/\/+$/, '') ?? null;
}

function sharedDocs(root, files) {
  const template = JSON.parse(readFileSync(path.join(root, TEMPLATE_CONFIG), 'utf8'));
  const patterns = (template.sources ?? [])
    .flatMap(source => (source.modifiers ?? []).flatMap(modifier => modifier.include ?? []))
    .filter(pattern => pattern.endsWith('.md'));
  return files.filter(file => patterns.some(pattern => path.posix.matchesGlob(file, pattern)));
}

const count = (text, char) => text.split(char).length - 1;

function looksLikePath(token) {
  if (!PATH_TOKEN.test(token) || !/\p{L}/u.test(token) || token.includes('</')) return false;
  if (count(token, '(') !== count(token, ')')) return false;
  const segments = token.replace(/\/+$/, '').split('/');
  if (segments.length === 2 && MIME_TYPES.has(segments[0])) return false;
  if (token.includes('/')) return true;
  const [, stem, extension] = token.match(/^(.*)\.([a-z0-9]+)$/) ?? [];
  return extension !== undefined && FILE_EXTENSIONS.has(extension) && /\p{L}/u.test(stem);
}

function unquoted(word) {
  let clean = word.replace(/^["']+|["',;:.]+$/g, '');
  while (clean.startsWith('(') && count(clean, '(') > count(clean, ')')) clean = clean.slice(1);
  while (clean.endsWith(')') && count(clean, ')') > count(clean, '(')) clean = clean.slice(0, -1).replace(/[,;:.]+$/, '');
  return clean;
}

function codePaths(text, line) {
  return text
    .split(/\s+/)
    .map(unquoted)
    .map(word => unquoted(word.match(/^-{1,2}[A-Za-z][\w-]*=(.+)$/)?.[1] ?? word))
    .filter(looksLikePath)
    .map(target => ({ line, kind: 'código', target }));
}

function readDestination(text, from, { inline }) {
  let i = from;
  while (text[i] === ' ' || text[i] === '\t') i += 1;
  if (i >= text.length) return { unreadable: true };
  let destination = '';
  if (text[i] === '<') {
    for (i += 1; i < text.length && text[i] !== '>'; i += 1) {
      if (text[i] === '\\' && ESCAPABLE.test(text[i + 1] ?? '')) i += 1;
      destination += text[i];
    }
    return i < text.length ? { destination } : { unreadable: true };
  }
  for (let depth = 0; i < text.length; i += 1) {
    const char = text[i];
    if (char === '\\' && ESCAPABLE.test(text[i + 1] ?? '')) {
      destination += text[i + 1];
      i += 1;
      continue;
    }
    if (/\s/.test(char) || (inline && char === ')' && depth === 0)) break;
    if (char === '(') depth += 1;
    if (char === ')') depth -= 1;
    destination += char;
  }
  return { destination };
}

function linkDestinations(prose) {
  const found = [];
  for (let start = prose.indexOf(']('); start !== -1; start = prose.indexOf('](', start + 2)) {
    found.push(readDestination(prose, start + 2, { inline: true }));
  }
  const definition = prose.match(/^ {0,3}\[[^\]]+\]:/);
  if (definition) found.push(readDestination(prose, definition[0].length, { inline: false }));
  return found;
}

function linkTarget(destination) {
  const target = destination.trim();
  if (!target || target.startsWith('#')) return null;
  if (/^[A-Za-z][A-Za-z0-9+.-]*:/.test(target) || target.startsWith('//')) return { url: target };
  const local = target.replace(/[#?].*$/, '');
  try {
    return { path: decodeURI(local) };
  } catch {
    return { path: local };
  }
}

export function referencesIn(markdown) {
  const references = [];
  const exceptions = [];
  let fence = null;
  markdown.split(/\r?\n/).forEach((line, index) => {
    const lineNumber = index + 1;
    const fenceMatch = line.match(/^ {0,3}(`{3,}|~{3,})\s*(\S*)/);
    if (fence) {
      if (fenceMatch && fenceMatch[1][0] === fence[0] && fenceMatch[1].length >= fence.length && !fenceMatch[2]) fence = null;
      else references.push(...codePaths(line, lineNumber));
      return;
    }
    if (fenceMatch) {
      fence = fenceMatch[1];
      return;
    }

    for (const match of line.matchAll(EXCEPTION)) exceptions.push({ line: lineNumber, target: match[1] });
    const prose = line
      .replace(/<!--.*?-->/g, ' ')
      .replace(/(`+)(.+?)(?<!`)\1(?!`)/g, (_, _ticks, code) => {
        references.push(...codePaths(code.trim(), lineNumber));
        return ' ';
      });
    for (const { destination, unreadable } of linkDestinations(prose)) {
      if (unreadable) {
        references.push({ line: lineNumber, kind: 'ilegible', target: line.trim() });
        continue;
      }
      const target = linkTarget(destination);
      if (target?.path) references.push({ line: lineNumber, kind: 'link', target: target.path });
      else if (target?.url) references.push({ line: lineNumber, kind: 'url', target: target.url });
    }
  });
  return { references, exceptions };
}

function globToRegExp(glob) {
  let source = '';
  for (let i = 0; i < glob.length; i += 1) {
    const placeholder = glob.slice(i).match(/^(?:<[^>/]*>|\{\{[^}/]*\}\})/);
    if (placeholder) {
      source += '[^/]*';
      i += placeholder[0].length - 1;
    } else if (glob.startsWith('**', i)) {
      source += '.*';
      i += 1;
    } else if (glob[i] === '*') {
      source += '[^/]*';
    } else {
      source += glob[i].replace(/[.+?^${}()|[\]\\]/g, '\\$&');
    }
  }
  return source;
}

function existsInProject(target, doc, { paths, rootEntries }) {
  const clean = target.replace(/\/+$/, '');
  const relative = path.posix.normalize(path.posix.join(path.posix.dirname(doc), clean));
  const fromDoc = /^\.{1,2}\//.test(clean);
  const wanted = fromDoc ? relative : clean;
  if (!/[<>{}*]/.test(wanted) && (paths.has(path.posix.normalize(wanted)) || (!fromDoc && paths.has(relative)))) return true;
  const extension = /\.[a-z0-9]+$/.test(wanted) ? '' : '(?:\\.cs)?';
  const anchored = fromDoc || rootEntries.has(wanted.split('/')[0]);
  const matcher = new RegExp(`${anchored ? '^' : '(?:^|/)'}${globToRegExp(wanted)}${extension}$`, 'u');
  for (const candidate of paths) if (matcher.test(candidate)) return true;
  return false;
}

function linkExists(target, doc, { paths }) {
  const rel = target.startsWith('/') ? target.slice(1) : path.posix.join(path.posix.dirname(doc), target);
  return paths.has(path.posix.normalize(rel).replace(/\/+$/, ''));
}

function templateLink(url, repository) {
  if (!repository) return null;
  const match = url.match(/^https?:\/\/([^?#]+)/)?.[1]?.match(/^(.+?)\/(blob|tree)\/([^/]+)(?:\/(.*))?$/);
  if (!match || match[1] !== repository) return null;
  return { kind: match[2], ref: match[3], path: match[4]?.replace(/\/+$/, '') ?? '' };
}

function templateLinkProblem(link, { isTemplate, paths }) {
  if (!isTemplate) {
    return /^[0-9a-f]{40}$/.test(link.ref) ? null : `el link al template usa "${link.ref}" y no un sha de 40 caracteres: fijalo al origen de fst.json`;
  }
  const pinnedOnCreate = link.ref === ORIGIN_PLACEHOLDER || (link.kind === 'tree' && link.ref === 'main');
  if (!pinnedOnCreate) return `el link al template usa "${link.kind}/${link.ref}", que dotnet new no fija al sha de origen: usá "tree/main/" o "${ORIGIN_PLACEHOLDER}"`;
  if (RENAMED_ON_CREATE.test(link.path)) return `el link al template nombra "${link.path}", y dotnet new reescribe ese nombre (sourceName) al crear el proyecto: enlazá la carpeta que lo contiene`;
  if (link.path && !paths.has(link.path)) return `el link al template nombra "${link.path}", que no existe en este commit del template`;
  return null;
}

function checkDoc(root, doc, context) {
  const { references, exceptions } = referencesIn(readFileSync(path.join(root, doc), 'utf8'));
  const violations = [];
  const used = new Set();
  for (const reference of references) {
    if (reference.kind === 'ilegible') {
      violations.push(`${doc}:${reference.line}: el destino de un link no se puede leer en esta línea (sigue en la siguiente o le falta el ">"): escribilo entero en la misma línea, así el gate lo revisa`);
      continue;
    }
    if (reference.kind === 'url') {
      const link = templateLink(reference.target, context.repository);
      const problem = link && templateLinkProblem(link, context);
      if (problem) violations.push(`${doc}:${reference.line}: ${problem}`);
      continue;
    }
    if (context.onlyTemplateLinks) continue;
    const exists = reference.kind === 'link' ? linkExists(reference.target, doc, context) : existsInProject(reference.target, doc, context);
    if (exists || ignoredByGit(root, reference.target)) continue;
    const exception = exceptions.find(entry => entry.target === reference.target && (entry.line === reference.line || entry.line === reference.line - 1));
    if (exception) {
      used.add(exception);
      continue;
    }
    violations.push(`${doc}:${reference.line}: ${reference.kind === 'link' ? 'el link' : 'el texto'} nombra "${reference.target}", que no existe en este proyecto. Corregí la ruta, sacá la mención o, si falta a propósito, declarala en la línea: <!-- ruta-no-existe: ${reference.target} (motivo) -->`);
  }
  for (const exception of exceptions.filter(entry => !used.has(entry))) {
    violations.push(`${doc}:${exception.line}: la excepción de "${exception.target}" no corresponde a ninguna ruta que falte en esa línea o en la siguiente: borrala`);
  }
  return violations;
}

function skillCopyProblems(root, files) {
  const [agents, claude] = SKILL_ROOTS;
  const filesOf = base => files.filter(file => file.startsWith(`${base}/`)).map(file => file.slice(base.length + 1));
  const agentFiles = filesOf(agents);
  const claudeFiles = filesOf(claude);
  const skillOf = file => file.split('/')[0];
  const problems = [];
  for (const file of new Set([...agentFiles, ...claudeFiles])) {
    const skill = skillOf(file);
    const a = path.join(root, agents, file);
    const b = path.join(root, claude, file);
    const difference = !existsSync(a) ? `falta ${agents}/${file}` : !existsSync(b) ? `falta ${claude}/${file}` : readFileSync(a).equals(readFileSync(b)) ? null : `${agents}/${file} y ${claude}/${file} difieren`;
    if (difference) {
      problems.push(`la skill "${skill}": ${difference}. Codex lee ${agents} y Claude Code lee ${claude}: las dos copias tienen que ser iguales`);
    }
  }
  return problems;
}

function main() {
  const { root } = parseArgs(process.argv.slice(2));
  const isTemplate = existsSync(path.join(root, TEMPLATE_CONFIG));
  const files = projectFiles(root);
  const paths = withFolders(files);
  const context = {
    isTemplate,
    paths,
    rootEntries: new Set([...paths].map(entry => entry.split('/')[0])),
    repository: templateRepository(root, isTemplate),
  };
  const docs = isTemplate ? sharedDocs(root, files) : files.filter(file => file.endsWith('.md'));
  const violations = docs.flatMap(doc => checkDoc(root, doc, context));
  if (isTemplate) {
    const projectDocs = files.filter(file => file.startsWith(`${TEMPLATE_PROJECT}/`) && file.endsWith('.md'));
    violations.push(...projectDocs.flatMap(doc => checkDoc(root, doc, { ...context, onlyTemplateLinks: true })));
  } else {
    violations.push(...skillCopyProblems(root, files));
  }

  if (violations.length) {
    for (const violation of violations) console.error(violation);
    console.error(`check-doc-paths: FAIL (${violations.length})`);
    process.exit(1);
  }
  console.log(`check-doc-paths: OK (${docs.length} docs${isTemplate ? ' que el template copia tal cual' : ''})`);
}

if (path.resolve(process.argv[1] ?? '') === fileURLToPath(import.meta.url)) main();
