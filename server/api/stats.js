import { createHash, createHmac, timingSafeEqual } from 'node:crypto';
import { read } from '../lib/counts.js';
import { tooMany } from '../lib/redis.js';
import { page, login, message } from '../lib/page.js';

export const DAYS = 30, TRIES = 10;
const COOKIE = '__Host-stats';
const hash = text => createHash('sha256').update(text).digest();
const same = (a, b) => timingSafeEqual(hash(a), hash(b));
const html = (body, status = 200) => new Response(body, { status, headers: {
  'content-type': 'text/html; charset=utf-8', 'cache-control': 'no-store', 'referrer-policy': 'same-origin',
  'content-security-policy': "default-src 'none'; style-src 'unsafe-inline'; font-src 'self'; img-src 'self'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'" } });
const go = (value, seconds) => new Response(null, { status: 303, headers: { location: '/stats', 'cache-control': 'no-store', 'set-cookie': `${COOKIE}=${value}; Path=/; Max-Age=${seconds}; HttpOnly; Secure; SameSite=Strict` } });

/** Until when a login counts, signed with the password: a new password ends all logins. */
export const ticket = (until, password) => `${until}.${createHmac('sha256', password).update(`stats login ${until}`).digest('hex')}`;
function entered(request, password) {
  const value = (request.headers.get('cookie') ?? '').split(/; */).find(c => c.startsWith(COOKIE + '='))?.slice(COOKIE.length + 1) ?? '';
  const until = Number(value.split('.')[0]);
  return until > Date.now() && same(value, ticket(until, password));
}

const missing = () => html(message('STATS_PASSWORD is not set in Vercel.'), 500);
const down = e => { console.error(e.message); return html(message('The database is not connected or does not answer. See the project’s Logs in Vercel.'), 503); };

/** The numbers, or the page to enter STATS_PASSWORD. */
export async function GET(request) {
  const password = process.env.STATS_PASSWORD;
  if (!password) return missing();
  if (!entered(request, password)) return html(login(), 401);
  try { return html(page(await read())); } catch (e) { return down(e); }
}

/** Logs in, or out. */
export async function POST(request) {
  const password = process.env.STATS_PASSWORD;
  if (!password) return missing();
  const form = new URLSearchParams((await request.text()).slice(0, 1000));
  if (form.has('leave')) return go('', 0);
  try { if (await tooMany(request, 'login', TRIES, 600)) return html(login('Too many tries. Please wait 10 minutes.'), 429); } catch (e) { return down(e); }
  if (!same((form.get('password') ?? '').trim(), password)) return html(login('Wrong password. Please try again.'), 401);
  return go(ticket(Date.now() + DAYS * 86_400_000, password), DAYS * 86_400);
}
