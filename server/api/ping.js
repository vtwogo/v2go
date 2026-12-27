import { add, SYSTEMS } from '../lib/counts.js';

/** The app sends {"id": 32 hex digits, "os": "mac" | "windows" | "android"} once a day. Nothing else is accepted or kept. */
export async function POST(request) {
  let body;
  try { body = JSON.parse((await request.text()).slice(0, 300)); } catch { }
  if (!/^[0-9a-f]{32}$/.test(body?.id) || !SYSTEMS.includes(body.os)) return new Response(null, { status: 400 });
  try { await add(body.id, body.os); }
  catch (e) { console.error(e.message); return new Response(null, { status: 503 }); } // the app tries again later
  return new Response(null, { status: 204 });
}
