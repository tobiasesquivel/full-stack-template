import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import process from 'node:process';

const api = new URL(process.env.API_BASE_URL ?? 'http://localhost:8080/api/v1/');
if (!api.pathname.endsWith('/')) api.pathname += '/';
const cookies = new Map();

function remember(response) {
  for (const raw of response.headers.getSetCookie()) {
    const [pair] = raw.split(';');
    const equals = pair.indexOf('=');
    const name = pair.slice(0, equals).trim();
    const value = pair.slice(equals + 1).trim();
    if (value) cookies.set(name, value);
    else cookies.delete(name);
  }
}

async function send(method, route, { body, expected, origin = api } = {}) {
  const headers = { accept: 'application/json' };
  if (cookies.size > 0) headers.cookie = [...cookies].map(([name, value]) => `${name}=${value}`).join('; ');
  if (method !== 'GET' && cookies.has('XSRF-TOKEN')) headers['X-XSRF-TOKEN'] = decodeURIComponent(cookies.get('XSRF-TOKEN'));
  if (body !== undefined) headers['content-type'] = 'application/json';
  const response = await fetch(new URL(route, origin), {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
    redirect: 'manual',
    signal: AbortSignal.timeout(15000),
  });
  remember(response);
  const text = await response.text();
  console.log(JSON.stringify({ method, route: new URL(route, origin).pathname, status: response.status }));
  assert.equal(response.status, expected, `${method} ${route} respondió ${response.status}, se esperaba ${expected}: ${text}`);
  return text ? JSON.parse(text) : undefined;
}

async function waitForApi() {
  const deadline = Date.now() + 60000;
  while (Date.now() < deadline) {
    try {
      const response = await fetch(new URL('health/ready', api), { signal: AbortSignal.timeout(3000) });
      if (response.status === 200) return;
    } catch {}
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
  throw new Error(`la API no respondió 200 en ${new URL('health/ready', api)} en 60 segundos`);
}

await waitForApi();
const ready = await send('GET', 'health/ready', { expected: 200 });
assert.ok(Object.keys(ready.checks).length > 0, 'readiness nombra sus dependencias');
for (const [check, status] of Object.entries(ready.checks)) assert.equal(status, 'healthy', `la dependencia ${check} está sana`);

const userName = `smoke${crypto.randomUUID().replaceAll('-', '').slice(0, 12)}`;
await send('GET', 'auth/csrf', { expected: 200 });
assert.ok(cookies.has('XSRF-TOKEN'), 'auth/csrf entrega la cookie XSRF-TOKEN');
const registered = await send('POST', 'auth/register', {
  body: { userName, email: `${userName}@example.test`, password: `Smoke!${crypto.randomUUID()}Aa9`, displayName: userName },
  expected: 201,
});
assert.equal(registered.userName, userName);
assert.ok(cookies.has('__Host-session'), 'el registro abre la sesión con la cookie __Host-session');
const me = await send('GET', 'users/me', { expected: 200 });
assert.equal(me.displayName, userName);
const internal = await fetch(new URL('/internal/v1/session-checks', api), { method: 'POST', signal: AbortSignal.timeout(15000) });
assert.equal(internal.status, 404, 'la API no publica sus rutas internas');
console.log(JSON.stringify({ smoke: 'api', ok: true, api: api.origin }));
