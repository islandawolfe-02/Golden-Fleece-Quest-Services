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

test('a_real_nuget_advisory_report_is_rejected', () => {
  const result = runScript('check-vulnerabilities.sh', [vulnerabilityFixture('real-high')]);
  assert.equal(result.code, FAIL, result.text);
  assert.match(result.text, /rule=high-or-critical-vulnerability/);
  assert.match(result.text, /Newtonsoft\.Json\s+\[12\.0\.3\]\s+12\.0\.3\s+High/);
  assert.match(result.text, /https:\/\/github\.com\/advisories\/GHSA-5crp-9r3c-p9vr/);
});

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

for (const [name, trailer] of [['coauthor_trailer', 'Co-Authored' + '-By: Someone <someone@example.invalid>'], ['lowercase_coauthor_trailer', 'co-authored' + '-by: someone'], ['generated_line', 'Generated' + ' with a tool']]) {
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

// ---- step 20a: the review of the release files

const readWorkflow = (name) => fs.readFileSync(path.join(workflowFolder, name), 'utf8');

// The text of one job: from its name line to the next job (a line with two spaces and a name) or the end of the file.
function jobText(text, jobName) {
  const start = text.search(new RegExp(`^  ${jobName}:`, 'm'));
  assert.ok(start >= 0, `job ${jobName} not found`);
  const rest = text.slice(start + 1);
  const next = rest.search(/^  [a-z][a-z-]*:\s*$/m);
  return next < 0 ? rest : rest.slice(0, next);
}

test('release_tag_move_checks_all_five_images_before_it_retags_any', () => {
  const job = jobText(readWorkflow('publish.yml'), 'move-release-tag');
  const firstRetag = job.indexOf('imagetools create');
  assert.ok(firstRetag > 0, 'the job retags');
  assert.match(job.slice(0, firstRetag), /\bdone\b/, 'the check loop is closed before the first retag');
  assert.match(job.slice(0, firstRetag), /missing a platform/, 'the platforms are checked before the first retag');
});

test('publish_refuses_a_version_tag_that_already_exists_and_runs_one_at_a_time', () => {
  const text = readWorkflow('publish.yml');
  assert.match(text, /already exists/, 'a version tag is never repointed');
  assert.match(text, /^concurrency:\s*\n\s+group:/m, 'release runs are serialised');
  assert.match(text, /cancel-in-progress:\s*false/);
});

test('rollback_and_release_tag_move_wait_for_the_release_environment_and_share_one_queue', () => {
  const rollback = jobText(readWorkflow('rollback.yml'), 'rollback');
  const move = jobText(readWorkflow('publish.yml'), 'move-release-tag');
  for (const [name, job] of [['rollback', rollback], ['move-release-tag', move]]) {
    assert.match(job, /^    environment:\s*release\s*$/m, `${name} needs environment: release`);
    assert.match(job, /^    concurrency:\s*\n\s+group:\s*release-tag/m, `${name} shares the release-tag queue`);
  }
});

test('the_commit_message_check_also_runs_on_push', () => {
  const text = readWorkflow('ci.yml');
  assert.match(text, /github\.event\.before/);
  assert.doesNotMatch(text, /if:\s*github\.event_name == 'pull_request'\s*\n\s+env:\s*\n\s+BASE_REF/);
});

test('a_sentence_that_only_contains_generated_with_is_not_an_attribution_line', () => {
  const folder = repositoryWith('feat: first', 'feat: second\n\nThe board generated' + ' with a fixed seed is stored.\nNobody co-authored' + '-by hand here.');
  try {
    const result = runScript('check-commit-messages.sh', ['HEAD~1..HEAD'], { env: { ...process.env, GFQ_REPO: folder } });
    assert.equal(result.code, PASS, result.text);
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
});

test('a_generated_with_line_that_starts_with_a_symbol_or_markdown_still_fails', () => {
  const folder = repositoryWith('feat: first', 'feat: second\n\n\u{1F916} Generated' + ' with [a tool](https://example.invalid)');
  try {
    const result = runScript('check-commit-messages.sh', ['HEAD~1..HEAD'], { env: { ...process.env, GFQ_REPO: folder } });
    assert.equal(result.code, FAIL, result.text);
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
});

test('the_readme_tells_the_owner_to_create_the_release_environment_with_himself_as_reviewer', () => {
  const text = fs.readFileSync(path.join(repoRoot, 'README.md'), 'utf8');
  assert.match(text, /`release` environment/);
  assert.match(text, /required reviewer/i);
});

// ---- step 20b: the final audit

const yamlFixture = (name) => path.join(here, 'yaml-fixtures', name, 'workflow.yml');

test('a_yaml_file_that_parses_passes_the_yaml_check', () => {
  const result = runScript('check-yaml.sh', [yamlFixture('good')]);
  assert.equal(result.code, PASS, result.text);
});

test('a_step_name_with_a_colon_and_a_space_fails_the_yaml_check', () => {
  const result = runScript('check-yaml.sh', [yamlFixture('colon-in-name')]);
  assert.equal(result.code, FAIL, result.text);
  assert.match(result.text, /rule=yaml-parse-error/);
});

test('a_missing_yaml_file_fails_it_is_never_skipped', () => {
  const result = runScript('check-yaml.sh', [yamlFixture('no-such-case')]);
  assert.equal(result.code, FAIL, result.text);
});

test('without_pyyaml_the_yaml_check_is_pending_never_passed', () => {
  // python3 -S leaves out the site packages, so PyYAML cannot be imported.
  const wrapper = path.join(here, 'yaml-fixtures', 'python-without-pyyaml.sh');
  const result = runScript('check-yaml.sh', [yamlFixture('good')], { env: { ...process.env, GFQ_PYTHON: wrapper } });
  assert.equal(result.code, PENDING, result.text);
  assert.match(result.text, /PENDING/);
});

test('every_file_under_dot_github_is_valid_yaml', () => {
  const result = runScript('check-yaml.sh', []);
  assert.equal(result.code, PASS, result.text);
  assert.doesNotMatch(result.text, /command not found|unbound variable/);
});

for (const scenario of ['valid', 'invalid', 'empty', 'missing']) {
  test(`default_yaml_discovery_handles_${scenario}_input_on_the_system_bash`, () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'yaml discovery '));
    try {
      const scripts = path.join(folder, 'scripts');
      fs.mkdirSync(scripts);
      for (const file of ['check-yaml.sh', 'check-yaml.py']) {
        fs.copyFileSync(path.join(repoRoot, 'scripts', file), path.join(scripts, file));
      }
      if (scenario !== 'missing') {
        const workflows = path.join(folder, '.github', 'workflows');
        fs.mkdirSync(workflows, { recursive: true });
        if (scenario === 'valid' || scenario === 'invalid') {
          const fixture = yamlFixture(scenario === 'valid' ? 'good' : 'colon-in-name');
          fs.copyFileSync(fixture, path.join(workflows, 'workflow with spaces.yml'));
        }
      }
      // macOS ships Bash 3.2; a newer bash on PATH must not hide a portability regression.
      const result = spawnSync('/bin/bash', [path.join(scripts, 'check-yaml.sh')], { cwd: folder, encoding: 'utf8' });
      const text = `${result.stdout}${result.stderr}`;
      assert.equal(result.status, scenario === 'valid' ? PASS : FAIL, text);
      assert.doesNotMatch(text, /command not found|unbound variable/);
      if (scenario === 'invalid') assert.match(text, /rule=yaml-parse-error/);
    } finally {
      fs.rmSync(folder, { recursive: true, force: true });
    }
  });
}

test('the_python_yaml_checker_rejects_an_empty_file_list', () => {
  const result = spawnSync('python3', ['-I', path.join(repoRoot, 'scripts', 'check-yaml.py')], { encoding: 'utf8' });
  assert.equal(result.status, FAIL, `${result.stdout}${result.stderr}`);
  assert.match(result.stdout, /rule=yaml-input-missing/);
});

test('a_digest_placeholder_inside_a_run_line_is_pending', () => {
  const result = runScript('check-actions-pinned.sh', [workflowFixture('digest-placeholder-in-run')]);
  assert.equal(result.code, PENDING, result.text);
  assert.match(result.text, /rule=digest-pin-placeholder/);
});

test('the_release_tag_move_and_the_rollback_first_check_the_release_environment_is_ready', () => {
  for (const [file, jobName] of [['publish.yml', 'move-release-tag'], ['rollback.yml', 'rollback']]) {
    const job = jobText(readWorkflow(file), jobName);
    const stepsAt = job.search(/^    steps:\s*$/m);
    const firstStep = job.slice(stepsAt).split(/^      - /m)[1];
    assert.match(firstStep, /vars\.RELEASE_ENVIRONMENT_READY/, `${file}: the first step reads the variable`);
    assert.match(firstStep, /exit 1/, `${file}: the first step fails when the variable is not true`);
  }
});

test('the_readme_tells_the_owner_to_set_release_environment_ready_after_creating_the_environment', () => {
  const text = fs.readFileSync(path.join(repoRoot, 'README.md'), 'utf8');
  assert.match(text, /RELEASE_ENVIRONMENT_READY/);
});

test('the_commit_message_check_has_a_range_for_the_release_event_and_never_prints_pending', () => {
  const text = readWorkflow('ci.yml');
  assert.doesNotMatch(text, /PENDING: no commit range/);
  assert.match(text, /GITHUB_SHA\^!|PUSH_SHA\^!/);
});
