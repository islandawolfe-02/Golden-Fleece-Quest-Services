// Step 18: the static check of the five Containerfiles (scripts/check-containerfiles.sh). Nothing is built or run here:
// the work laptop never builds an image, so the images themselves are proved by scripts/smoke-containers.sh in CI or on the Mac.
// Exit codes of the script: 0 = every rule holds, 1 = a rule is broken, 3 = no rule is broken but a base image still has a
// placeholder (PENDING until the network is available). Built-in tools only (node:test).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.join(here, '..', '..');
const script = path.join(repoRoot, 'scripts', 'check-containerfiles.sh');
const fixtures = path.join(here, 'containerfile-fixtures');

const PASS = 0;
const FAIL = 1;
const PENDING = 3;

// Runs the script on these files (or on the five real Containerfiles when none are given).
function check(...files) {
  const run = spawnSync('bash', [script, ...files], { cwd: repoRoot, encoding: 'utf8' });
  return { code: run.status, text: `${run.stdout}${run.stderr}` };
}

const gameApi = (name) => path.join(fixtures, name, 'GameApi', 'Containerfile');

test('a_containerfile_with_digests_a_numeric_user_and_the_right_healthcheck_passes', () => {
  const result = check(gameApi('good'), path.join(fixtures, 'good', 'SessionStore', 'Containerfile'));
  assert.equal(result.code, PASS, result.text);
});

test('placeholder_digests_are_pending_not_passing', () => {
  const result = check(gameApi('pending'));
  assert.equal(result.code, PENDING, result.text);
  assert.match(result.text, /PENDING/);
});

const brokenCases = [
  ['tag-only', 'base-not-pinned-by-digest'],
  ['bad-digest', 'base-digest-invalid'],
  ['no-user', 'user-missing'],
  ['root-user', 'user-is-root'],
  ['name-user', 'user-not-numeric'],
  ['no-healthcheck', 'healthcheck-missing'],
  ['wrong-health-path', 'healthcheck-path'],
  ['game-api-keeps-store', 'game-api-has-supplied-store-settings'],
];

for (const [name, rule] of brokenCases) {
  test(`${name.replaceAll('-', '_')}_fails_with_rule_${rule.replaceAll('-', '_')}`, () => {
    const result = check(gameApi(name));
    assert.equal(result.code, FAIL, result.text);
    assert.match(result.text, new RegExp(`rule=${rule}`));
  });
}

test('a_missing_file_fails_it_is_never_skipped', () => {
  const result = check(path.join(fixtures, 'no-such-case', 'GameApi', 'Containerfile'));
  assert.equal(result.code, FAIL, result.text);
  assert.match(result.text, /rule=file-missing/);
});

test('the_five_real_containerfiles_break_no_rule', () => {
  // 0 once every digest is real, 3 while they are placeholders; never 1.
  const result = check();
  assert.notEqual(result.code, FAIL, result.text);
  assert.ok(result.code === PASS || result.code === PENDING, result.text);
});

test('the_smoke_script_refuses_to_run_without_the_explicit_allow_flag_and_has_valid_syntax', () => {
  // The refusal happens before any docker command, so this is safe on the work laptop.
  const smoke = path.join(repoRoot, 'scripts', 'smoke-containers.sh');
  const syntax = spawnSync('bash', ['-n', smoke], { encoding: 'utf8' });
  assert.equal(syntax.status, 0, syntax.stderr);
  const env = { ...process.env };
  delete env.GFQ_SMOKE_ALLOWED;
  const run = spawnSync('bash', [smoke], { cwd: repoRoot, encoding: 'utf8', env });
  assert.equal(run.status, 2, run.stdout + run.stderr);
  assert.match(run.stdout, /refusing/);
});
