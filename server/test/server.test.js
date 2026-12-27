import { test, before, after, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { fakeRedis } from './fake-redis.js';
import { POST } from '../api/ping.js';
import { GET, POST as enter, ticket, TRIES } from '../api/stats.js';
import { POST as put, GET as take, PER_MINUTE } from '../api/code.js';
import { add, read, lastDays } from '../lib/counts.js';

let db;
before(async () => { db = await fakeRedis(); process.env.STATS_PASSWORD = 'pass:word'; });
after(() => db.close());
beforeEach(() => { db.sets.clear(); db.values.clear(); });
const id = i => i.toString(16).padStart(32, '0');
const ping = body => POST(new Request('http://x/api/ping', { method: 'POST', body: typeof body === 'string' ? body : JSON.stringify(body) }));
const stats = cookie => GET(new Request('http://x/stats', { headers: cookie ? { cookie } : {} }));
const log = (form, ip = '3.3.3.3') => enter(new Request('http://x/stats', { method: 'POST', headers: { 'x-real-ip': ip }, body: new URLSearchParams(form).toString() }));

test('a person counts once a day', async () => {
  for (const os of ['mac', 'mac']) assert.equal((await ping({ id: id(1), os })).status, 204);
  await ping({ id: id(2), os: 'windows' });
  await ping({ id: id(3), os: 'android' });
  const r = await read();
  assert.deepEqual([r.all, r.month, r.week, r.mac, r.windows, r.android, r.daily.at(-1).count, r.daily.length], [3, 3, 3, 1, 1, 1, 3, 30]);
});
test('days, weeks and months', async () => {
  const now = Date.UTC(2026, 11, 24, 12), day = 86_400_000;
  await add(id(1), 'mac', now); await add(id(1), 'mac', now - day); await add(id(2), 'mac', now - 10 * day); await add(id(3), 'mac', now - 40 * day);
  const r = await read(now);
  assert.deepEqual([r.all, r.month, r.week, r.daily.at(-1).count, r.daily.at(-2).count], [3, 2, 1, 1, 1]);
  assert.deepEqual(lastDays(2, now), ['2026-12-23', '2026-12-24']);
});
test('anything else is refused', async () => {
  for (const body of ['', '{', 'null', '[]', { id: 'x', os: 'mac' }, { id: id(1), os: 'linux' }, { id: id(1), os: 'ios' }, { id: [id(1)], os: ['mac'] }, { id: id(1) + '\n', os: 'mac' }, 'x'.repeat(9999)])
    assert.equal((await ping(body)).status, 400, JSON.stringify(body).slice(0, 50));
  assert.equal(db.sets.size, 0);
});
test('the numbers need the password', async () => {
  const soon = Date.now() + 60_000;
  for (const cookie of [null, 'a=b', '__Host-stats=', '__Host-stats=x', `__Host-stats=${soon}.00`, '__Host-stats=' + ticket(soon, 'other'), '__Host-stats=' + ticket(Date.now() - 1, 'pass:word'), `__Host-stats=${ticket(soon, 'pass:word').replace(/^\d/, '9')}`]) {
    const reply = await stats(cookie);
    assert.equal(reply.status, 401, cookie);
    assert.doesNotMatch(await reply.text(), /Users per day/);
  }
  for (const password of ['', 'word', 'pass:word2']) { const reply = await log({ password }); assert.equal(reply.status, 401); assert.equal(reply.headers.get('set-cookie'), null); assert.match(await reply.text(), /Wrong password/); }
  const reply = await log({ password: 'pass:word' }), cookie = reply.headers.get('set-cookie');
  assert.deepEqual([reply.status, reply.headers.get('location')], [303, '/stats']);
  assert.match(cookie, /HttpOnly; Secure; SameSite=Strict/);
  const inside = await stats('x=1; ' + cookie.split(';')[0]);
  assert.equal(inside.status, 200);
  assert.match(await inside.text(), /Users per day/);
  assert.match((await log({ leave: '1' })).headers.get('set-cookie'), /Max-Age=0/);
  const saved = process.env.STATS_PASSWORD; delete process.env.STATS_PASSWORD;
  assert.equal((await stats()).status, 500);
  process.env.STATS_PASSWORD = saved;
});
test('nobody can try many passwords', async () => {
  for (let i = 0; i < TRIES; i++) assert.equal((await log({ password: 'x' })).status, 401);
  assert.equal((await log({ password: 'pass:word' })).status, 429);
  assert.equal((await log({ password: 'pass:word' }, '4.4.4.4')).status, 303);
});
test('without a database', async () => {
  const saved = process.env.KV_REST_API_URL; delete process.env.KV_REST_API_URL;
  assert.equal((await ping({ id: id(1), os: 'mac' })).status, 503);
  assert.equal((await log({ password: 'pass:word' })).status, 503);
  assert.equal((await stats('__Host-stats=' + ticket(Date.now() + 60_000, 'pass:word'))).status, 503);
  process.env.KV_REST_API_URL = saved;
});

const code = (body, ip = '1.1.1.1') => put(new Request('http://x/api/code', { method: 'POST', headers: { 'x-real-ip': ip }, body: JSON.stringify(body) }));
const open = (i, ip = '1.1.1.1') => take(new Request('http://x/api/code?id=' + i, { headers: { 'x-real-ip': ip } }));
const data = 'aB3_-'.repeat(20);
test('a shared config waits for an hour', async () => {
  assert.equal((await open(id(1))).status, 404);
  assert.equal((await code({ id: id(1), data })).status, 204);
  assert.deepEqual(db.values.get('code:' + id(1)), ['code:' + id(1), data, 'EX', 3600, 'NX']);
  assert.equal((await code({ id: id(1), data: data + 'x' })).status, 409); // not replaced
  const reply = await open(id(1));
  assert.deepEqual([reply.status, await reply.text(), reply.headers.get('cache-control')], [200, data, 'no-store']);
});
test('only packed configs are taken', async () => {
  for (const body of [null, {}, { id: 'x', data }, { id: id(1) }, { id: id(1), data: 'short' }, { id: id(1), data: data + ' ' }, { id: id(1), data: [data] }, { id: id(1), data: 'a'.repeat(16001) }, { id: id(1), data: 'a'.repeat(99999) }])
    assert.equal((await code(body)).status, 400);
  assert.equal((await open('*')).status, 400);
  assert.equal(db.values.size, 0);
});
test('nobody can try many codes', async () => {
  for (let i = 0; i < PER_MINUTE; i++) assert.equal((await open(id(i))).status, 404);
  assert.equal((await open(id(1))).status, 429);
  assert.equal((await open(id(1), '2.2.2.2')).status, 404);
});
