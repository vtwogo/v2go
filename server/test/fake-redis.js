// Stands in for Upstash: PFADD and PFCOUNT over exact sets, and simple keys that do not expire.
import { createServer } from 'node:http';
export async function fakeRedis() {
  const sets = new Map();
  const values = new Map();
  const run = ([name, ...a]) => name === 'SET' ? (values.has(a[0]) ? null : (values.set(a[0], a), 'OK')) : name === 'GET' ? values.get(a[0])?.[1] ?? null
    : name === 'INCR' ? (values.set(a[0], [a[0], (values.get(a[0])?.[1] ?? 0) + 1]), values.get(a[0])[1]) : name === 'EXPIRE' ? 1
    : name === 'PFADD' ? (sets.set(a[0], (sets.get(a[0]) ?? new Set()).add(a[1])), 1)
    : name === 'PFCOUNT' ? new Set(a.flatMap(k => [...sets.get(k) ?? []])).size : (() => { throw new Error(name); })();
  const server = createServer(async (q, r) => {
    let text = ''; for await (const c of q) text += c;
    if (q.headers.authorization !== 'Bearer secret' || q.url !== '/pipeline') return r.writeHead(401).end();
    r.end(JSON.stringify(JSON.parse(text).map(c => ({ result: run(c) }))));
  });
  await new Promise(done => server.listen(0, '127.0.0.1', done));
  process.env.KV_REST_API_URL = `http://127.0.0.1:${server.address().port}`;
  process.env.KV_REST_API_TOKEN = 'secret';
  return { sets, values, close: () => { server.closeAllConnections(); server.close(); } };
}
