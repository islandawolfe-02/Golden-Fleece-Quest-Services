// Step 20: guards around the mutation-testing setup (ADR 0015). They check files only; the mutation run itself is
// scripts/run-mutation.sh. Built-in tools only (node:test).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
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

for (const [scenario, toolExit, restoreExit, targets] of [
  ['success', 0, 0, ['rules']],
  ['two_targets', 0, 0, ['rules', 'boards']],
  ['tool_failure', 1, 0, ['rules']],
  ['timeout', 124, 0, ['rules']],
  ['restore_failure', 0, 1, ['rules']],
]) {
  test(`the_native_shell_runner_preserves_reports_and_cleans_its_copy_after_${scenario}`, () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'gfq mutation runner '));
    const repo = path.join(folder, 'repository');
    const commands = path.join(folder, 'commands');
    const copies = path.join(folder, 'copies');
    const write = (name, content, executable = false) => {
      fs.mkdirSync(path.dirname(name), { recursive: true });
      fs.writeFileSync(name, content, { mode: executable ? 0o755 : 0o644 });
    };
    try {
      fs.mkdirSync(commands, { recursive: true });
      fs.mkdirSync(copies);
      write(path.join(repo, 'scripts', 'run-mutation.sh'), read('scripts', 'run-mutation.sh'));
      write(path.join(repo, 'working-tree.txt'), 'uncommitted source\n');
      write(path.join(repo, 'global.json'), read('global.json'));
      for (const name of ['Rules.Tests', 'Boards.Tests']) {
        write(path.join(repo, 'tests', name, `${name}.csproj`), '<Project />\n');
      }
      for (const name of ['.git/private', 'evidence/old-report', 'src/Rules/bin/stale', 'src/Nested/Thing/obj/stale', 'tests/Rules.Tests/bin/stale']) {
        write(path.join(repo, name), 'must not reach the copy\n');
      }
      // Reject GNU's -p form even on Linux, and keep all test writes inside this fixture.
      write(path.join(commands, 'mktemp'), `#!/bin/sh
test "$#" -eq 2 && test "$1" = -d || exit 86
case "$2" in /*/gfq-mutation.XXXXXX) ;; *) exit 87 ;; esac
exec /usr/bin/mktemp -d "$GFQ_TEST_COPIES/gfq-mutation.XXXXXX"
`, true);
      write(path.join(commands, 'timeout'), `#!/bin/sh
test "$1" = 45m || exit 88
shift
exec "$@"
`, true);
      write(path.join(commands, 'dotnet'), `#!/bin/sh
if [ "$1" = tool ] && [ "$2" = restore ]; then
  test ! -e .git && test ! -e evidence || exit 90
  test ! -e src/Rules/bin && test ! -e src/Nested/Thing/obj && test ! -e tests/Rules.Tests/bin || exit 91
  test "$(cat working-tree.txt)" = 'uncommitted source' || exit 92
  echo restore >> "$GFQ_TEST_TRACE"
  exit "$GFQ_TEST_RESTORE_EXIT"
fi
test "$1" = dotnet-stryker || exit 93
shift
output=''
while [ "$#" -gt 0 ]; do
  if [ "$1" = --output ]; then output="$2"; fi
  shift
done
test -n "$output" || exit 94
mkdir -p "$output"
printf '{"fixture":true}\\n' > "$output/mutation-report.json"
exit "$GFQ_TEST_TOOL_EXIT"
`, true);
      const run = spawnSync('/bin/bash', [path.join(repo, 'scripts', 'run-mutation.sh'), ...targets], {
        cwd: repo,
        encoding: 'utf8',
        timeout: 10000,
        env: { ...process.env, PATH: `${commands}${path.delimiter}${process.env.PATH}`,
          GFQ_MUTATION_LABEL: 'fixture', GFQ_TEST_COPIES: copies,
          GFQ_TEST_TRACE: path.join(folder, 'trace'),
          GFQ_TEST_TOOL_EXIT: String(toolExit), GFQ_TEST_RESTORE_EXIT: String(restoreExit) },
      });
      const output = run.stdout + run.stderr;
      assert.equal(run.status, toolExit || restoreExit ? 1 : 0, output);
      assert.doesNotMatch(output, /illegal option|unrecognized option|bad substitution|command not found/, output);
      assert.deepEqual(fs.readdirSync(copies), [], 'the temporary copy is always removed');
      assert.equal(fs.readFileSync(path.join(repo, 'global.json'), 'utf8'), read('global.json'));
      assert.equal(fs.readFileSync(path.join(repo, 'evidence', 'old-report'), 'utf8'), 'must not reach the copy\n');
      assert.equal(fs.readFileSync(path.join(folder, 'trace'), 'utf8'), 'restore\n');
      if (restoreExit) {
        assert.equal(fs.existsSync(path.join(repo, 'evidence', 'mutation')), false);
      } else {
        const results = path.join(repo, 'evidence', 'mutation');
        const labels = fs.readdirSync(results);
        assert.equal(labels.length, 1);
        for (const target of targets) {
          assert.equal(fs.readFileSync(path.join(results, labels[0], target, 'mutation-report.json'), 'utf8'), '{"fixture":true}\n');
        }
      }
      if (toolExit === 124) assert.match(output, /STOPPED after 45 minutes/);
    } finally {
      fs.rmSync(folder, { recursive: true, force: true });
    }
  });
}
