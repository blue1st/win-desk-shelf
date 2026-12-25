#!/usr/bin/env node
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rootDir = path.resolve(__dirname, '..');
const packageJsonPath = path.join(rootDir, 'package.json');
const csprojPath = path.join(rootDir, 'DeskShelf.csproj');

const args = process.argv.slice(2);
const checkOnly = args.includes('--check');
const explicitVersion = args.find((a) => !a.startsWith('-'));

const pkg = JSON.parse(fs.readFileSync(packageJsonPath, 'utf8'));
const targetVersion = (explicitVersion ?? pkg.version ?? '').replace(/^[vV]/, '').trim();

if (!/^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$/.test(targetVersion)) {
  console.error(`Invalid semver version: "${targetVersion}"`);
  process.exit(1);
}

const numericCore = targetVersion.split(/[-+]/)[0];
const assemblyVersion = `${numericCore}.0`;

const originalCsproj = fs.readFileSync(csprojPath, 'utf8');

function replaceTag(xml, tag, value) {
  const regex = new RegExp(`(<${tag}>)([^<]*)(</${tag}>)`);
  if (!regex.test(xml)) {
    throw new Error(`Missing <${tag}> element in DeskShelf.csproj`);
  }
  return xml.replace(regex, `$1${value}$3`);
}

let updatedCsproj = originalCsproj;
updatedCsproj = replaceTag(updatedCsproj, 'Version', targetVersion);
updatedCsproj = replaceTag(updatedCsproj, 'AssemblyVersion', assemblyVersion);
updatedCsproj = replaceTag(updatedCsproj, 'FileVersion', assemblyVersion);
updatedCsproj = replaceTag(updatedCsproj, 'InformationalVersion', targetVersion);

if (checkOnly) {
  if (updatedCsproj !== originalCsproj) {
    console.error(
      `Version mismatch between package.json (${targetVersion}) and DeskShelf.csproj. Run "npm run sync-version" to sync.`
    );
    process.exit(1);
  }
  console.log(`Version check passed: package.json and DeskShelf.csproj match (${targetVersion}).`);
  process.exit(0);
}

if (updatedCsproj !== originalCsproj) {
  fs.writeFileSync(csprojPath, updatedCsproj, 'utf8');
  console.log(`Synced DeskShelf.csproj to version ${targetVersion} (assembly ${assemblyVersion}).`);
} else {
  console.log(`DeskShelf.csproj is already at version ${targetVersion}.`);
}
