// Step 19: the checks that guard the CI and release files. Nothing here touches the network, a registry or a cluster.
// Exit codes of the check scripts: 0 = holds, 1 = a rule is broken, 3 = nothing is broken but a value still has a placeholder
// (PENDING until the network is available; never a pass). Built-in tools only (node:test).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.join(here, '..', '..');
const workflowFolder = path.join(repoRoot, '.github', 'workflows');
const PASS = 0;
const FAIL = 1;
const PENDING = 3;

function runScript(name, args, extra = {}) {
  const run = spawnSync('bash', [path.join(repoRoot, 'scripts', name), ...args], { cwd: repoRoot, encoding: 'utf8', ...extra });
  return { code: run.status, text: `${run.stdout}${run.stderr}` };
}

const workflowFixture = (name) => path.join(here, 'workflow-fixtures', name, 'workflow.yml');
const vulnerabilityFixture = (name) => path.join(here, 'vulnerability-fixtures', `${name}.txt`);
const realWorkflows = () => fs.readdirSync(workflowFolder).filter((name) => name.endsWith('.yml')).map((name) => path.join(workflowFolder, name));

// ---- check-actions-pinned.sh

test('an_action_pinned_to_a_40_character_sha_or_a_local_path_passes', () => {
  const result = runScript('check-actions-pinned.sh', [workflowFixture('good')]);
  assert.equal(result.code, PASS, result.text);
});

for (const [name, what] of [['tag-pinned', '@v4'], ['branch-pinned', '@main'], ['short-sha', 'a short sha']]) {
  test(`an_action_pinned_by_${name.replaceAll('-', '_')}_fails`, () => {
    const result = runScript('check-actions-pinned.sh', [workflowFixture(name)]);
    assert.equal(result.code, FAIL, `${what}: ${result.text}`);
    assert.match(result.text, /rule=action-not-pinned-to-sha/);
  });
}

test('a_placeholder_pin_is_pending_not_passing', () => {
  const result = runScript('check-actions-pinned.sh', [workflowFixture('pending')]);
  assert.equal(result.code, PENDING, result.text);
  assert.match(result.text, /PENDING/);
});

test('one_tag_among_good_pins_still_fails', () => {
  const result = runScript('check-actions-pinned.sh', [workflowFixture('mixed-with-one-tag')]);
  assert.equal(result.code, FAIL, result.text);
});

test('a_missing_workflow_file_fails_it_is_never_skipped', () => {
  const result = runScript('check-actions-pinned.sh', [workflowFixture('no-such-case')]);
  assert.equal(result.code, FAIL, result.text);
});

test('the_real_workflows_break_no_pin_rule', () => {
  const result = runScript('check-actions-pinned.sh', []);
  assert.ok(result.code === PASS || result.code === PENDING, result.text);
});

// ---- check-vulnerabilities.sh (reads a recorded output instead of running dotnet)

test('a_scan_with_no_vulnerable_packages_passes', () => {
  assert.equal(runScript('check-vulnerabilities.sh', [vulnerabilityFixture('clean')]).code, PASS);
});

for (const name of ['high', 'critical', 'transitive-high']) {
  test(`a_scan_with_a_${name.replaceAll('-', '_')}_row_fails`, () => {
    const result = runScript('check-vulnerabilities.sh', [vulnerabilityFixture(name)]);
    assert.equal(result.code, FAIL, result.text);
    assert.match(result.text, /rule=high-or-critical-vulnerability/);
  });
}

test('a_moderate_only_scan_passes_with_a_warning', () => {
  const result = runScript('check-vulnerabilities.sh', [vulnerabilityFixture('moderate-only')]);
  assert.equal(result.code, PASS, result.text);
  assert.match(result.text, /WARN/);
});

test('a_scan_that_could_not_reach_the_sources_is_pending_never_passed', () => {
  const result = runScript('check-vulnerabilities.sh', [vulnerabilityFixture('offline')]);
  assert.equal(result.code, PENDING, result.text);
  assert.match(result.text, /PENDING/);
});

// ---- check-commit-messages.sh (owner rule: no attribution trailer in any commit)

// Makes a throwaway repository in the temp folder with these commit messages and returns its path.
function repositoryWith(...messages) {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'gfq-commits-'));
  const git = (...args) => {
    const run = spawnSync('git', ['-c', 'user.name=fixture', '-c', 'user.email=fixture@example.invalid', '-c', 'commit.gpgsign=false', ...args], { cwd: folder, encoding: 'utf8' });
    assert.equal(run.status, 0, run.stderr);
  };
  git('init', '-q');
  for (const message of messages) {
    git('commit', '-q', '--allow-empty', '-m', message);
  }
  return folder;
}

test('clean_commit_messages_pass', () => {
  const folder = repositoryWith('feat: one thing', 'fix: another thing\n\nA longer explanation.');
  try {
    assert.equal(runScript('check-commit-messages.sh', ['HEAD~1..HEAD'], { cwd: folder, env: { ...process.env, GFQ_REPO: folder } }).code, PASS);
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
});

for (const [name, trailer] of [['coauthor_trailer', 'Co-Authored-By: Someone <someone@example.invalid>'], ['lowercase_coauthor_trailer', 'co-authored-by: someone'], ['generated_line', 'Generated with a tool']]) {
  test(`a_commit_with_a_${name}_fails`, () => {
    const folder = repositoryWith('feat: first', `feat: second\n\n${trailer}`);
    try {
      const result = runScript('check-commit-messages.sh', ['HEAD~1..HEAD'], { env: { ...process.env, GFQ_REPO: folder } });
      assert.equal(result.code, FAIL, result.text);
      assert.match(result.text, /rule=attribution-in-commit-message/);
    } finally {
      fs.rmSync(folder, { recursive: true, force: true });
    }
  });
}

// ---- the real workflow files

test('every_workflow_starts_with_read_only_permissions_and_never_deploys', () => {
  const files = realWorkflows();
  assert.ok(files.length >= 3, `expected ci, publish and rollback, found ${files.length}`);
  for (const file of files) {
    const text = fs.readFileSync(file, 'utf8');
    assert.match(text, /^permissions:\s*\n\s+contents:\s*read\s*$/m, `${file}: top-level permissions: contents: read`);
    // CI never touches a cluster and holds no deploy credential (ADR 0001).
    assert.doesNotMatch(text, /kubectl|argocd|helm |KUBECONFIG|secrets\.(?!GITHUB_TOKEN)/i, `${file}: no deploy command or secret`);
  }
});

test('the_three_workflows_exist_and_publish_only_after_the_gate', () => {
  for (const name of ['ci.yml', 'publish.yml', 'rollback.yml']) {
    assert.ok(fs.existsSync(path.join(workflowFolder, name)), `${name} is missing`);
  }
  const publish = fs.readFileSync(path.join(workflowFolder, 'publish.yml'), 'utf8');
  assert.match(publish, /uses:\s*\.\/\.github\/workflows\/ci\.yml/, 'publish.yml calls ci.yml first');
  assert.match(publish, /needs:\s*\[?\s*ci/, 'the push job needs the ci job');
  const rollback = fs.readFileSync(path.join(workflowFolder, 'rollback.yml'), 'utf8');
  assert.match(rollback, /workflow_dispatch/);
  assert.match(rollback, /\^v\[0-9\]\+\\\.\[0-9\]\+\\\.\[0-9\]\+\$/, 'the version input is checked against the release pattern');
});

test('dependabot_covers_nuget_actions_and_docker_and_has_no_npm', () => {
  const text = fs.readFileSync(path.join(repoRoot, '.github', 'dependabot.yml'), 'utf8');
  assert.match(text, /package-ecosystem:\s*"?nuget"?/);
  assert.match(text, /package-ecosystem:\s*"?github-actions"?/);
  assert.match(text, /package-ecosystem:\s*"?docker"?/);
  assert.doesNotMatch(text, /package-ecosystem:\s*"?npm"?/);
});

test('the_pull_request_template_asks_for_the_evidence', () => {
  const text = fs.readFileSync(path.join(repoRoot, '.github', 'pull_request_template.md'), 'utf8');
  assert.match(text, /failing test/i);
  assert.match(text, /evidence/i);
});
