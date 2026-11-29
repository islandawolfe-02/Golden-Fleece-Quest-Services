// Step 17 (owned change O13): in "validation" mode the simulated model hands its impossible answer ("up") to the caller
// as a model answer, so the C# hint service is the one that rejects it (and falls back with reason "validation").
// Built-in tools only (node:test). Network rule of the work laptop: the server these tests start binds 127.0.0.1.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import net from 'node:net';
import http from 'node:http';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const serverFile = path.join(here, '..', '..', 'model', 'server.mjs');
const WAIT_MS = 10000; // how long a started process may take to print its line
const SHORT_DEADLINE_MS = 50; // the model's own deadline in the timeout test, so the test stays fast

// The 3 by 3 reference board and its start state, written out by hand (expected values come from the course, not from the server).
const referenceRequest = {
  board: {
    id: 'reference', name: 'Reference', width: 3, height: 3,
    start: { x: 0, y: 0 }, walls: [{ x: 1, y: 1 }], treasures: [{ id: 't1', x: 2, y: 0, value: 10 }],
    exit: { x: 2, y: 2 }, initialMoves: 6,
  },
  state: { position: { x: 0, y: 0 }, movesRemaining: 6, score: 0, collected: [], status: 'playing' },
  stateVersion: 0,
};

function freePort() {
  return new Promise((resolve, reject) => {
    const probe = net.createServer();
    probe.once('error', reject);
    probe.listen(0, '127.0.0.1', () => {
      const { port } = probe.address();
      probe.close(() => resolve(port));
    });
  });
}

// Starts the model in this mode and waits until it says it is listening.
async function startModel(mode, extraEnv = {}) {
  const port = await freePort();
  const child = spawn(process.execPath, [serverFile], {
    env: { ...process.env, HINT_PORT: String(port), HINT_MODE: mode, LISTEN_HOST: undefined, ...extraEnv },
    stdio: ['ignore', 'pipe', 'pipe'],
  });
  let printed = '';
  child.stdout.on('data', (chunk) => { printed += chunk; });
  child.stderr.on('data', (chunk) => { printed += chunk; });
  const deadline = Date.now() + WAIT_MS;
  while (!printed.includes(`on http://127.0.0.1:${port}`)) {
    assert.ok(Date.now() < deadline, `the model did not start; output so far: ${printed}`);
    await new Promise((resolve) => setTimeout(resolve, 50));
  }
  return { child, port };
}

function postHint(port, body) {
  return new Promise((resolve, reject) => {
    const request = http.request({ host: '127.0.0.1', port, path: '/api/hint', method: 'POST', headers: { 'Content-Type': 'application/json' } }, (res) => {
      let text = '';
      res.on('data', (chunk) => { text += chunk; });
      res.on('end', () => resolve({ status: res.statusCode, body: JSON.parse(text) }));
    });
    request.on('error', reject);
    request.end(JSON.stringify(body));
  });
}

test('validation_mode_returns_the_impossible_direction_with_source_model', async () => {
  const { child, port } = await startModel('validation');
  try {
    const answer = await postHint(port, referenceRequest);
    assert.equal(answer.status, 200);
    assert.equal(answer.body.source, 'model');
    assert.equal(answer.body.hint.action.type, 'move');
    assert.equal(answer.body.hint.action.direction, 'up');
    assert.equal(answer.body.hint.explanation, 'Simulated invalid answer.');
  } finally {
    child.kill();
  }
});

test('success_mode_is_unchanged', async () => {
  const { child, port } = await startModel('success');
  try {
    const answer = await postHint(port, referenceRequest);
    assert.equal(answer.status, 200);
    assert.equal(answer.body.source, 'model');
    // From (0,0) the next treasure is at (2,0): east is the first direction that gets closer.
    assert.equal(answer.body.hint.action.direction, 'east');
    assert.equal(answer.body.hint.explanation, 'Simulated model: east moves you closer to the treasure.');
  } finally {
    child.kill();
  }
});

test('timeout_mode_still_answers_with_its_own_fallback_after_the_deadline', async () => {
  const { child, port } = await startModel('timeout', { HINT_DEADLINE_MS: String(SHORT_DEADLINE_MS) });
  try {
    const answer = await postHint(port, referenceRequest);
    assert.equal(answer.status, 200);
    assert.equal(answer.body.source, 'fallback');
    // North is off the board, so the first permitted direction in N, E, S, W order is east.
    assert.equal(answer.body.hint.action.direction, 'east');
    assert.match(answer.body.hint.explanation, /simulated model timed out/);
  } finally {
    child.kill();
  }
});

// ---- Step 20b (owned change O13b): a bad body is answered, never a crash; the body has a size cap.

function postRaw(port, text) {
  return new Promise((resolve, reject) => {
    const request = http.request({ host: '127.0.0.1', port, path: '/api/hint', method: 'POST', headers: { 'Content-Type': 'application/json' } }, (res) => {
      let received = '';
      res.on('data', (chunk) => { received += chunk; });
      res.on('end', () => resolve({ status: res.statusCode, body: JSON.parse(received) }));
    });
    request.on('error', reject);
    request.end(text);
  });
}

const stillHealthy = (port) => new Promise((resolve, reject) => {
  http.get({ host: '127.0.0.1', port, path: '/healthz' }, (res) => { res.resume(); resolve(res.statusCode); }).on('error', reject);
});

const badShapes = [
  ['board_is_a_number', { board: 5, state: referenceRequest.state }],
  ['board_has_no_treasures', { board: { ...referenceRequest.board, treasures: undefined }, state: referenceRequest.state }],
  ['state_has_no_collected_list', { board: referenceRequest.board, state: { ...referenceRequest.state, collected: undefined } }],
  ['walls_is_a_string', { board: { ...referenceRequest.board, walls: 'x' }, state: referenceRequest.state }],
];

for (const [name, body] of badShapes) {
  test(`a_body_that_is_${name}_gets_400_and_the_server_keeps_running`, async () => {
    const { child, port } = await startModel('success');
    try {
      const answer = await postHint(port, body);
      assert.equal(answer.status, 400);
      assert.equal(answer.body.code, 'INVALID_REQUEST');
      assert.equal(await stillHealthy(port), 200);
    } finally {
      child.kill();
    }
  });
}

test('a_body_over_16_kilobytes_gets_413_and_the_server_keeps_running', async () => {
  const { child, port } = await startModel('success');
  try {
    const answer = await postRaw(port, JSON.stringify({ ...referenceRequest, padding: 'x'.repeat(16 * 1024) }));
    assert.equal(answer.status, 413);
    assert.equal(answer.body.code, 'PAYLOAD_TOO_LARGE');
    assert.equal(await stillHealthy(port), 200);
  } finally {
    child.kill();
  }
});

test('a_body_just_under_the_cap_is_still_answered', async () => {
  const { child, port } = await startModel('success');
  try {
    const answer = await postRaw(port, JSON.stringify({ ...referenceRequest, padding: 'x'.repeat(8 * 1024) }));
    assert.equal(answer.status, 200);
  } finally {
    child.kill();
  }
});
