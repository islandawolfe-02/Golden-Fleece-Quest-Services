// Step 20: guards around the mutation-testing setup (ADR 0015). They check files only; the mutation run itself is
// scripts/run-mutation.sh. Built-in tools only (node:test).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.join(here, '..', '..');
const read = (...parts) => fs.readFileSync(path.join(repoRoot, ...parts), 'utf8');

test('stryker_is_a_local_tool_pinned_to_one_exact_version', () => {
  const manifest = JSON.parse(read('.config', 'dotnet-tools.json'));
  const stryker = manifest.tools['dotnet-stryker'];
  assert.ok(stryker, 'dotnet-stryker is in the tool manifest');
  assert.match(stryker.version, /^\d+\.\d+\.\d+$/, 'an exact version, never a range');
});

test('the_break_threshold_is_70_and_the_colours_are_90_and_80', () => {
  const config = JSON.parse(read('stryker-config.json'))['stryker-config'];
  assert.equal(config.thresholds.break, 70);
  assert.equal(config.thresholds.high, 90);
  assert.equal(config.thresholds.low, 80);
});

test('no_project_package_or_containerfile_mentions_stryker', () => {
  // The tool is a dev and CI tool: never a package reference, never copied into an image.
  const files = ['Directory.Packages.props', 'src/GameApi/Containerfile', 'src/SessionStore/Containerfile', 'src/Hint/Containerfile', 'model/Containerfile', 'collector/Containerfile',
    'src/GameApi/GameApi.csproj', 'src/SessionStore/SessionStore.csproj', 'src/Hint/Hint.csproj', 'src/Shared/Shared.csproj', 'src/Boards/Boards.csproj', 'src/Rules/Rules.csproj'];
  for (const file of files) {
    assert.doesNotMatch(read(...file.split('/')), /stryker/i, `${file} must not mention Stryker`);
  }
});

test('the_mutation_workflow_filters_paths_keeps_reports_on_failure_and_checks_the_published_folders', () => {
  const text = read('.github', 'workflows', 'mutation.yml');
  assert.match(text, /paths:/);
  assert.match(text, /if:\s*always\(\)/);
  assert.match(text, /-iname '\*stryker\*'/);
  assert.match(text, /^permissions:\s*\n\s+contents:\s*read\s*$/m);
});

test('the_script_refuses_an_unknown_target_with_exit_2_and_never_lowers_the_threshold_by_itself', () => {
  const run = spawnSync('bash', [path.join(repoRoot, 'scripts', 'run-mutation.sh'), 'no-such-target'], { cwd: repoRoot, encoding: 'utf8' });
  assert.equal(run.status, 2, run.stdout + run.stderr);
  assert.match(run.stdout, /usage/);
  // The only way to change the number is the explicit --break-at option; the script has no default of its own.
  assert.doesNotMatch(read('scripts', 'run-mutation.sh'), /break_at="[0-9]/);
});
