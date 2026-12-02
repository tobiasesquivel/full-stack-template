import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import process from 'node:process';
import { after, describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const run = promisify(execFile);

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const ISOLATED = mkdtempSync(path.join(os.tmpdir(), 'dune-props-'));
for (const file of ['Directory.Build.props', 'global.json', 'dune/Dune.props']) {
  mkdirSync(path.dirname(path.join(ISOLATED, file)), { recursive: true });
  copyFileSync(path.join(ROOT, file), path.join(ISOLATED, file));
}

function projectsUnder(folder) {
  const found = [];
  for (const entry of readdirSync(path.join(ROOT, folder), { withFileTypes: true })) {
    const relative = `${folder}/${entry.name}`;
    if (entry.isDirectory() && !['bin', 'obj', 'node_modules'].includes(entry.name.toLowerCase())) found.push(...projectsUnder(relative));
    else if (entry.isFile() && entry.name.endsWith('.csproj')) found.push(relative);
  }
  return found.sort();
}

function probe(folder) {
  const directory = path.join(ISOLATED, folder, 'Probe');
  mkdirSync(directory, { recursive: true });
  writeFileSync(
    path.join(directory, 'Acme.Probe.csproj'),
    '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>\n',
  );
  return { root: ISOLATED, project: `${folder}/Probe/Acme.Probe.csproj` };
}

async function dune({ root, project }) {
  const { stdout } = await run('dotnet', ['msbuild', project, '-nologo', '-getProperty:DuneApplies', '-getProperty:WarningsAsErrors', '-getItem:ProjectReference'], {
    cwd: root,
    encoding: 'utf8',
    shell: process.platform === 'win32',
  });
  const output = JSON.parse(stdout);
  const analyzers = (output.Items?.ProjectReference ?? [])
    .filter((item) => item.OutputItemType === 'Analyzer')
    .map((item) => item.Identity.replaceAll('\\', '/'));
  return {
    applies: output.Properties.DuneApplies === 'true',
    errors: output.Properties.WarningsAsErrors.includes('DUNE0001'),
    analyzer: analyzers.some((reference) => reference.endsWith('Dune.Analyzers/Dune.Analyzers.csproj')),
  };
}

after(() => rmSync(ISOLATED, { recursive: true, force: true }));

describe('Dune.props', { concurrency: true }, () => {
  it('encuentra los proyectos del repo en backend/ y gateway/', () => {
    for (const project of ['backend/Hosts/Monolith/TemplateApp.csproj', 'backend/Platform/TemplateApp.Platform.csproj', 'backend/Tests/TemplateApp.Tests.csproj', 'gateway/TemplateApp.Gateway.csproj']) {
      assert.ok(projectsUnder(project.split('/')[0]).includes(project), project);
    }
  });

  for (const project of [...projectsUnder('backend'), ...projectsUnder('gateway')]) {
    it(`carga Dune en ${project}`, async () => {
      assert.deepEqual(await dune({ root: ROOT, project }), { applies: true, errors: true, analyzer: true });
    });
  }

  for (const project of ['dune/Dune.Analyzers/Dune.Analyzers.csproj', 'dune/Dune.Analyzers.Tests/Dune.Analyzers.Tests.csproj', 'dune/Dune.CommentVerifier/Dune.CommentVerifier.csproj']) {
    it(`no carga Dune en ${project}`, async () => {
      assert.deepEqual(await dune({ root: ROOT, project }), { applies: false, errors: false, analyzer: false });
    });
  }

  for (const folder of ['backend', 'backend/Hosts', 'Backend/Features', 'gateway']) {
    it(`carga Dune en un proyecto con otro nombre dentro de ${folder}/, en un repo aislado`, async () => {
      assert.deepEqual(await dune(probe(folder)), { applies: true, errors: true, analyzer: true });
    });
  }

  for (const folder of ['dune', 'backendx', 'frontend']) {
    it(`no carga Dune en un proyecto dentro de ${folder}/, en un repo aislado`, async () => {
      assert.deepEqual(await dune(probe(folder)), { applies: false, errors: false, analyzer: false });
    });
  }
});
