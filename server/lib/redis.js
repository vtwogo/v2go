export async function redis(commands) {
  // The first pair is what Vercel's Upstash integration sets, the second what Upstash itself calls them.
  const url = process.env.KV_REST_API_URL ?? process.env.UPSTASH_REDIS_REST_URL;
  const token = process.env.KV_REST_API_TOKEN ?? process.env.UPSTASH_REDIS_REST_TOKEN;
  if (!url || !token) throw new Error('No database is connected to this project.');
  const reply = await fetch(`${url}/pipeline`, { method: 'POST', headers: { authorization: `Bearer ${token}` }, body: JSON.stringify(commands), signal: AbortSignal.timeout(8000) });
  if (!reply.ok) throw new Error(`The database answered ${reply.status}.`);
  return (await reply.json()).map(r => { if (r.error) throw new Error(r.error); return r.result; });
}

/** Counts requests of an address, against guessing and filling the database. The address is kept only for that time. */
export async function tooMany(request, what, limit, seconds) {
  const key = `rate:${what}:${request.headers.get('x-real-ip') ?? 'unknown'}:${Math.floor(Date.now() / 1000 / seconds)}`;
  const [count] = await redis([['INCR', key], ['EXPIRE', key, seconds]]);
  return count > limit;
}
