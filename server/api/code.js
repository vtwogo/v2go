import { redis, tooMany } from '../lib/redis.js';

/** Configs shared with a short code. The app encrypts them with a key made from the code, which never comes here: only an id made from it does. */
export const KEEP = 3600, LARGEST = 16_000, PER_MINUTE = 20;
const ID = /^[0-9a-f]{32}$/, DATA = /^[A-Za-z0-9_-]{40,16000}$/;
const answer = (status, body = null) => new Response(body, { status, headers: { 'cache-control': 'no-store', 'content-type': 'text/plain' } });

async function guarded(request, work) {
  try { return await tooMany(request, 'code', PER_MINUTE, 60) ? answer(429) : await work(); }
  catch (e) { console.error(e.message); return answer(503); }
}

export async function POST(request) {
  let body;
  try { const text = await request.text(); if (text.length <= LARGEST + 200) body = JSON.parse(text); } catch { }
  if (typeof body?.id !== 'string' || typeof body.data !== 'string' || !ID.test(body.id) || !DATA.test(body.data)) return answer(400);
  return guarded(request, async () => {
    const [saved] = await redis([['SET', `code:${body.id}`, body.data, 'EX', KEEP, 'NX']]);
    return answer(saved ? 204 : 409);
  });
}

export async function GET(request) {
  const id = new URL(request.url).searchParams.get('id') ?? '';
  if (!ID.test(id)) return answer(400);
  return guarded(request, async () => {
    const [data] = await redis([['GET', `code:${id}`]]);
    return data ? answer(200, data) : answer(404);
  });
}
