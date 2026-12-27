// The whole service on this computer with made-up numbers: npm run preview, then http://localhost:3000 and /stats (password: demo)
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { fakeRedis } from './fake-redis.js';
import { POST } from '../api/ping.js';
import { GET, POST as enter } from '../api/stats.js';
import { add } from '../lib/counts.js';

const db = await fakeRedis();
process.env.STATS_PASSWORD = 'demo';
if (!process.argv.includes('--empty'))
  for (let day = 29; day >= 0; day--)
    for (let i = 0; i < 40 + (29 - day) * 4 + (day * 7) % 23; i++) { const who = (i * 7 + day * 3) % 260; await add(who.toString(16).padStart(32, '0'), ['windows', 'mac', 'android'][who % 3], Date.now() - day * 86_400_000); }
createServer(async (q, r) => {
  let body = ''; for await (const c of q) body += c;
  const request = new Request('http://localhost' + q.url, { method: q.method, headers: q.headers, body: q.method === 'POST' ? body : undefined });
  const reply = q.url === '/api/ping' && q.method === 'POST' ? await POST(request) : q.url === '/stats' ? await (q.method === 'POST' ? enter : GET)(request)
    : await readFile(new URL('../../website' + (q.url === '/' ? '/index.html' : q.url.replace(/[?].*|\.\./g, '')), import.meta.url)).then(f => new Response(f, { headers: { 'content-type': { html: 'text/html', css: 'text/css', js: 'text/javascript', png: 'image/png', woff2: 'font/woff2' }[q.url.split(/[.?]/)[1] ?? 'html'] ?? 'text/html' } }), () => new Response(null, { status: 404 }));
  r.writeHead(reply.status, Object.fromEntries(reply.headers)).end(Buffer.from(await reply.arrayBuffer()));
}).listen(process.env.PORT ?? 3000, '127.0.0.1');
