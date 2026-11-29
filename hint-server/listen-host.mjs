// >>> P5 owned: O19, a new file (not supplied): the optional LISTEN_HOST setting of the simulated model.
// Why: a pod that listens on 127.0.0.1 cannot be reached by its Service, so the pod's environment (and only that) sets
// LISTEN_HOST=0.0.0.0, inside the pod's private network. Everywhere else, for example on a laptop, the default stays
// 127.0.0.1. It lives in its own file so a test can check it without starting a server.
import net from 'node:net';

export const DEFAULT_LISTEN_HOST = '127.0.0.1';

/**
 * The address the server listens on: LISTEN_HOST from the environment, or 127.0.0.1 when it is unset or blank.
 * Only an IPv4 address in its canonical form is accepted (a host name, a typo or a leading zero would otherwise be bound without a clear error).
 * Throws an Error that names LISTEN_HOST and the bad value.
 * shortcut: IPv6 addresses are refused; allow them if the cluster is ever IPv6-only.
 */
export function readListenHost(env) {
  const raw = env.LISTEN_HOST;
  if (raw === undefined || raw.trim() === '') return DEFAULT_LISTEN_HOST;
  const host = raw.trim();
  // Only the canonical form is accepted: every part must print as the number it parsed to ("127.0.0.1", not "127.0.0.01"),
  // so the same text can never mean two addresses (some systems read a leading zero as octal).
  const canonical = host.split('.').map((part) => String(Number(part))).join('.');
  if (!net.isIPv4(host) || canonical !== host) {
    throw new Error(`Invalid LISTEN_HOST '${raw}'. Use an IPv4 address such as 127.0.0.1 (the default) or 0.0.0.0 (inside a container only).`);
  }
  return host;
}
// <<< P5 owned
