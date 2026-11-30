import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import path from 'node:path';
import process from 'node:process';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';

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
const PATH_TOKEN = /^(?:\.{1,2}\/)?[\p{L}\p{N}_.+<>{}*()#&' -]+(?:\/[\p{L}\p{N}_.+<>{}*()#&' -]+)*\/?$/u;
const MarkdownIt = createRequire(fileURLToPath(new URL('../package.json', import.meta.url)))('markdown-it');
const markdownParser = new MarkdownIt({ html: true });
const EXCEPTION = /<!--\s*ruta-no-existe:\s*(?:"([^"]+)"|(\S+))\s+\(\s*([^)\s][^)]*)\)\s*-->/g;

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

function folderSet(files) {
  const folders = new Set();
  for (const file of files) {
    for (let dir = path.posix.dirname(file); dir !== '.'; dir = path.posix.dirname(dir)) folders.add(dir);
  }
  return folders;
}

function ignoredByGit(root, target) {
  return [target, `${target}/`].some(candidate => git(root, ['check-ignore', '--quiet', '--no-index', candidate]).status === 0);
}

function templateRepository(root, isTemplate) {
  const config = path.join(root, isTemplate ? TEMPLATE_PROJECT : '', 'fst.json');
  if (!existsSync(config)) return null;
  return JSON.parse(readFileSync(config, 'utf8')).repositorio?.replace(/^https?:\/\//i, '').replace(/\/+$/, '').toLowerCase() ?? null;
}

function sharedDocs(root, files) {
  const template = JSON.parse(readFileSync(path.join(root, TEMPLATE_CONFIG), 'utf8'));
  const patterns = (template.sources ?? [])
    .flatMap(source => (source.modifiers ?? []).flatMap(modifier => modifier.include ?? []))
    .filter(pattern => pattern.endsWith('.md'));
  return files.filter(file => patterns.some(pattern => path.posix.matchesGlob(file, pattern)));
}

const count = (text, char) => text.split(char).length - 1;

function isMediaType(token) {
  const [type, subtype, ...rest] = token.split('/');
  if (rest.length || !MIME_TYPES.has(type) || !/^[a-z0-9][a-z0-9.+-]*$/.test(subtype ?? '')) return false;
  const extension = subtype.match(/\.([a-z0-9]+)$/)?.[1];
  return extension === undefined || !FILE_EXTENSIONS.has(extension);
}

function looksLikePath(token) {
  if (!PATH_TOKEN.test(token) || !/\p{L}/u.test(token) || token.includes('</')) return false;
  if (count(token, '(') !== count(token, ')')) return false;
  if (token.split('/').some(segment => segment !== segment.trim())) return false;
  if (isMediaType(token)) return false;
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

function shellWords(text) {
  const words = [];
  let word = '';
  let raw = '';
  let quoted = '';
  let quote = null;
  const close = () => {
    if (word) words.push({ text: word, quoted: /^(?:-{1,2}[A-Za-z][\w-]*=)?(["'])(?:(?!\1).)*\1[,;:.)]*$/su.test(raw) ? quoted : null });
    word = '';
    raw = '';
    quoted = '';
  };
  for (let i = 0; i < text.length; i += 1) {
    const char = text[i];
    const placeholder = quote ? null : text.slice(i).match(/^<\p{L}[\p{L}\p{N}_.-]*>/u)?.[0];
    if (quote) {
      raw += char;
      if (char === quote) {
        quote = null;
      } else {
        word += char;
        quoted += char;
      }
    } else if (char === '\\' && /\s/.test(text[i + 1] ?? '')) {
      word += text[i + 1];
      raw += char + text[i + 1];
      i += 1;
    } else if (char === '"' || char === "'") {
      quote = char;
      raw += char;
    } else if (placeholder) {
      word += placeholder;
      raw += placeholder;
      i += placeholder.length - 1;
    } else if (/[\s|;&<>]/.test(char)) {
      close();
    } else {
      word += char;
      raw += char;
    }
  }
  close();
  return words;
}

function looksLikeQuotedPath(text) {
  if (!/\p{L}/u.test(text) || /[\r\n]/.test(text) || /^(?:[/-]|[A-Za-z][A-Za-z0-9+.-]*:)/.test(text)) return false;
  if (isMediaType(text)) return false;
  if (text.includes('/')) return true;
  const extension = text.match(/\.([a-z0-9]+)$/)?.[1];
  return extension !== undefined && FILE_EXTENSIONS.has(extension);
}

function codePaths(text) {
  const paths = [];
  for (const { text: word, quoted } of shellWords(text)) {
    if (quoted !== null) {
      const candidate = quoted.replaceAll('\\', '/');
      if (looksLikeQuotedPath(candidate)) paths.push(candidate);
      continue;
    }
    const value = unquoted(unquoted(word).match(/^-{1,2}[A-Za-z][\w-]*=(.+)$/)?.[1] ?? unquoted(word)).replaceAll('\\', '/');
    if (looksLikePath(value)) paths.push(value);
  }
  return paths;
}

function decodedPath(local) {
  return local
    .split('/')
    .map(segment => {
      try {
        return decodeURIComponent(segment);
      } catch {
        return segment;
      }
    })
    .join('/');
}

function linkTarget(href) {
  const target = href.trim();
  if (!target || target.startsWith('#')) return null;
  if (/^[A-Za-z][A-Za-z0-9+.-]*:/.test(target) || target.startsWith('//')) return { kind: 'url', target };
  return { kind: 'link', target: decodedPath(target.replace(/[?#].*$/, '')) };
}

export function referencesIn(markdown) {
  const lines = markdown.split(/\r?\n/);
  const exceptions = [];
  const addExceptions = (html, line) => {
    for (const match of html.matchAll(EXCEPTION)) exceptions.push({ line, target: match[1] ?? match[2] });
  };
  const references = [];
  const lastLine = new Map();
  const lineOf = (key, map, needles) => {
    const [from, to] = map ?? [0, lines.length];
    const start = Math.max(from, (lastLine.get(key) ?? -1) + 1);
    const search = (a, b) => {
      for (let i = a; i < b; i += 1) if (needles.some(needle => lines[i].includes(needle))) return i;
      return -1;
    };
    let found = search(start, to);
    if (found === -1) found = search(start, lines.length);
    if (found === -1) return from + 1;
    lastLine.set(key, found);
    return found + 1;
  };
  const addLink = (href, map, origin) => {
    const link = linkTarget(href);
    if (link) references.push({ ...link, line: lineOf(`${origin}:${href}`, map, [href, link.target]) });
  };
  const env = {};
  for (const token of markdownParser.parse(markdown, env)) {
    if (token.type === 'html_block') {
      for (const match of token.content.matchAll(EXCEPTION)) {
        const offset = token.content.slice(0, match.index).split('\n').length - 1;
        exceptions.push({ line: token.map[0] + offset + 1, target: match[1] ?? match[2] });
      }
      continue;
    }
    if (token.type === 'fence' || token.type === 'code_block') {
      const first = token.map[0] + (token.type === 'fence' ? 1 : 0);
      token.content.split('\n').forEach((text, i) => {
        for (const target of codePaths(text)) references.push({ kind: 'código', target, line: first + i + 1 });
      });
      continue;
    }
    for (const child of token.type === 'inline' ? token.children : []) {
      if (child.type === 'code_inline') {
        for (const target of codePaths(child.content)) references.push({ kind: 'código', target, line: lineOf(`código:${target}`, token.map, [target, target.replaceAll('/', '\\')]) });
      } else if (child.type === 'html_inline') {
        addExceptions(child.content, lineOf(`html:${child.content}`, token.map, [child.content]));
      } else if (child.type === 'link_open' || child.type === 'image') {
        addLink(child.attrGet(child.type === 'image' ? 'src' : 'href'), token.map, 'link');
      }
    }
  }
  for (const { href } of Object.values(env.references ?? {})) {
    addLink(href, null, 'definición');
  }
  return { references, exceptions };
}

function globToRegExp(glob) {
  let source = '';
  for (let i = 0; i < glob.length; i += 1) {
    const placeholder = glob.slice(i).match(/^(?:<[^>/]*>|\{\{[^}/]*\}\})/);
    if (placeholder) {
      source += '[^/]*';
      i += placeholder[0].length - 1;
    } else if (glob.startsWith('**/', i)) {
      source += '(?:.*/)?';
      i += 2;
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

function matches(pattern, paths, anchored) {
  const extension = /\.[a-z0-9]+$/.test(pattern) ? '' : '(?:\\.cs)?';
  const matcher = new RegExp(`${anchored ? '^' : '(?:^|/)'}${globToRegExp(pattern)}${extension}$`, 'u');
  for (const candidate of paths) if (matcher.test(candidate)) return true;
  return false;
}

function resolveCode(target, doc, { paths, folders, rootEntries }) {
  const candidates = target.endsWith('/') ? folders : paths;
  const clean = path.posix.normalize(target).replace(/\/+$/, '');
  const relative = path.posix.normalize(path.posix.join(path.posix.dirname(doc), clean));
  if (/^\.{1,2}(\/|$)/.test(target)) {
    const fromRoot = !clean.startsWith('..') && matches(clean, candidates, true);
    return { resolved: relative, exists: matches(relative, candidates, true) || fromRoot, ignoreAs: [relative, clean] };
  }
  if (rootEntries.has(clean.split('/')[0])) return { resolved: clean, exists: matches(clean, candidates, true), ignoreAs: [clean] };
  return { resolved: `*/${clean}`, exists: matches(relative, candidates, true) || matches(clean, candidates, false), ignoreAs: [clean, relative] };
}

function resolveLink(target, doc, { paths, folders }) {
  const rel = target.startsWith('/') ? target.slice(1) : path.posix.join(path.posix.dirname(doc), target);
  const resolved = path.posix.normalize(rel).replace(/\/+$/, '');
  if (resolved === '.') return { resolved, exists: true, ignoreAs: [] };
  return { resolved, exists: target.endsWith('/') ? folders.has(resolved) : paths.has(resolved), ignoreAs: [resolved] };
}

function templateLink(url, repository) {
  if (!repository) return null;
  const match = url.match(/^(?:https?:)?\/\/([^?#]+)/i)?.[1]?.match(/^(.+?)\/(blob|tree)\/([^/]+)(?:\/(.*))?$/i);
  if (!match || match[1].toLowerCase() !== repository) return null;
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

function exceptionText(reference, resolved, doc) {
  let text = reference.target;
  if (reference.kind === 'link') {
    const relative = path.posix.relative(path.posix.dirname(doc), resolved);
    text = relative.startsWith('..') ? relative : `./${relative}`;
  }
  return /\s/.test(text) ? `"${text}"` : text;
}

function checkDoc(root, doc, context) {
  const { references, exceptions } = referencesIn(readFileSync(path.join(root, doc), 'utf8'));
  const violations = [];
  const used = new Set();
  for (const reference of references) {
    if (reference.kind === 'url') {
      const link = templateLink(reference.target, context.repository);
      const problem = link && templateLinkProblem(link, context);
      if (problem) violations.push(`${doc}:${reference.line}: ${problem}`);
      continue;
    }
    if (context.onlyTemplateLinks) continue;
    const { resolved, exists, ignoreAs } = reference.kind === 'link' ? resolveLink(reference.target, doc, context) : resolveCode(reference.target, doc, context);
    if (exists || ignoreAs.some(candidate => !candidate.startsWith('..') && ignoredByGit(root, candidate))) continue;
    const excused = exceptions.filter(entry => resolveCode(entry.target.replaceAll('\\', '/'), doc, context).resolved === resolved);
    if (excused.length) {
      for (const exception of excused) used.add(exception);
      continue;
    }
    violations.push(`${doc}:${reference.line}: ${reference.kind === 'link' ? 'el link' : 'el texto'} nombra "${reference.target}", que no existe en este proyecto. Corregí la ruta, sacá la mención o, si falta a propósito, declarala una vez en este doc, junto a su primera mención: <!-- ruta-no-existe: ${exceptionText(reference, resolved, doc)} (motivo) -->`);
  }
  for (const exception of context.onlyTemplateLinks ? [] : exceptions.filter(entry => !used.has(entry))) {
    violations.push(`${doc}:${exception.line}: la excepción de "${exception.target}" no corresponde a ninguna ruta que falte en este doc: borrala`);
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
  const folders = folderSet(files);
  const paths = new Set([...files, ...folders]);
  const context = {
    isTemplate,
    paths,
    folders,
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
