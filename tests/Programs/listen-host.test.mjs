// Step 11b (owned change O19): the simulated model's LISTEN_HOST setting. Built-in tools only (node:test).
// Network rule of the work laptop: every server these tests start binds 127.0.0.1. The value 0.0.0.0 is only ever
// passed to the pure function below, never to a started process.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import net from 'node:net';
import http from 'node:http';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { readListenHost } from '../../hint-server/listen-host.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const serverFile = path.join(here, '..', '..', 'hint-server', 'server.mjs');
const WAIT_MS = 10000; // how long a started process may take to print its line or exit

// A free port above the usual ranges (the operating system picks it), so the tests never meet the dev servers on 5055-5057.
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

// Starts server.mjs with this extra environment. Resolves with the child and everything it has printed so far.
function startServer(extraEnv, port) {
  const child = spawn(process.execPath, [serverFile], {
    env: { ...process.env, HINT_PORT: String(port), HINT_MODE: 'success', LISTEN_HOST: undefined, ...extraEnv },
    stdio: ['ignore', 'pipe', 'pipe'],
  });
  const output = { out: '', err: '' };
  child.stdout.on('data', (chunk) => { output.out += chunk; });
  child.stderr.on('data', (chunk) => { output.err += chunk; });
  return { child, output };
}

// Waits until the child has printed the text, or fails after WAIT_MS.
async function waitForOutput(output, text) {
  const deadline = Date.now() + WAIT_MS;
  while (!output.out.includes(text)) {
    assert.ok(Date.now() < deadline, `no "${text}" within ${WAIT_MS} ms; output so far: ${output.out} ${output.err}`);
    await new Promise((resolve) => setTimeout(resolve, 50));
  }
}

// Waits for the child to exit and returns its exit code; kills it and fails after WAIT_MS.
function waitForExit(child) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => {
      child.kill();
      reject(new Error(`the process was still running after ${WAIT_MS} ms (it should have refused to start)`));
    }, WAIT_MS);
    child.once('exit', (code) => { clearTimeout(timer); resolve(code); });
  });
}

function getText(port, urlPath) {
  return new Promise((resolve, reject) => {
    http.get({ host: '127.0.0.1', port, path: urlPath }, (res) => {
      let body = '';
      res.on('data', (chunk) => { body += chunk; });
      res.on('end', () => resolve({ status: res.statusCode, body }));
    }).on('error', reject);
  });
}

test('model_listen_host_defaults_to_127_0_0_1', () => {
  assert.equal(readListenHost({}), '127.0.0.1');
  assert.equal(readListenHost({ LISTEN_HOST: '' }), '127.0.0.1');
  assert.equal(readListenHost({ LISTEN_HOST: '   ' }), '127.0.0.1');
});

test('model_uses_LISTEN_HOST_when_set', () => {
  assert.equal(readListenHost({ LISTEN_HOST: '127.0.0.1' }), '127.0.0.1');
  // The pod value: only the pure function sees it here, no server is started with it.
  assert.equal(readListenHost({ LISTEN_HOST: '0.0.0.0' }), '0.0.0.0');
  assert.equal(readListenHost({ LISTEN_HOST: ' 10.1.2.3 ' }), '10.1.2.3');
});

test('model_refuses_an_invalid_listen_host_in_the_function', () => {
  for (const bad of ['localhost', 'not-an-ip', '999.1.1.1', '1.2.3', '127.0.0.1:5056', '127.0.0.1; rm -rf', '::1', '*', '127.0.0.01', '010.0.0.1', '0127.0.0.1', '127.1', '0x7f.0.0.1', '2130706433']) {
    assert.throws(() => readListenHost({ LISTEN_HOST: bad }), /LISTEN_HOST/, `"${bad}" must be refused`);
  }
});

test('model_refuses_an_invalid_listen_host_at_startup', async () => {
  const port = await freePort();
  const { child, output } = startServer({ LISTEN_HOST: 'not-an-ip' }, port);
  const code = await waitForExit(child);
  assert.equal(code, 2);
  assert.match(output.err, /LISTEN_HOST/);
  assert.match(output.err, /not-an-ip/);
});

test('model_without_LISTEN_HOST_listens_on_127_0_0_1', async () => {
  const port = await freePort();
  const { child, output } = startServer({}, port);
  try {
    await waitForOutput(output, `on http://127.0.0.1:${port}`);
    const health = await getText(port, '/healthz');
    assert.equal(health.status, 200);
    assert.equal(health.body, 'Healthy');
  } finally {
    child.kill();
  }
});

test('model_with_LISTEN_HOST_127_0_0_1_listens_there', async () => {
  const port = await freePort();
  const { child, output } = startServer({ LISTEN_HOST: '127.0.0.1' }, port);
  try {
    await waitForOutput(output, `on http://127.0.0.1:${port}`);
    const health = await getText(port, '/healthz');
    assert.equal(health.status, 200);
  } finally {
    child.kill();
  }
});
