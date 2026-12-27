import { redis } from './redis.js';
// Counts people with Redis HyperLogLogs: they tell how many different ids were added (about 1% off), but the ids can't be read back.
export const SYSTEMS = ['mac', 'windows', 'android'];
const DAY = 86_400_000;
const key = (day, os) => `users:${day}:${os}`;

/** The last n days in UTC, oldest first, as yyyy-mm-dd. */
export const lastDays = (n, now = Date.now()) => Array.from({ length: n }, (_, i) => new Date(now - (n - 1 - i) * DAY).toISOString().slice(0, 10));

export const add = (id, os, now) => redis([['PFADD', key(lastDays(1, now)[0], os), id], ['PFADD', 'users:all', id]]);

export async function read(now) {
  const days = lastDays(30, now);
  const keys = (list, systems = SYSTEMS) => list.flatMap(d => systems.map(os => key(d, os)));
  const [all, month, week, mac, windows, android, ...daily] = await redis([
    ['PFCOUNT', 'users:all'], ['PFCOUNT', ...keys(days)], ['PFCOUNT', ...keys(days.slice(-7))],
    ...SYSTEMS.map(os => ['PFCOUNT', ...keys(days, [os])]), ...days.map(d => ['PFCOUNT', ...keys([d])]),
  ]);
  return { all, month, week, mac, windows, android, daily: days.map((day, i) => ({ day, count: daily[i] })) };
}
