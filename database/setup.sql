-- V2Go: short codes, the user count and accounts for free WARP. Run once in the SQL Editor of the Supabase project; running it again changes nothing.
-- The key inside the app is public, so it can only call the five functions at the end. The tables can't be reached with it.
begin;
create schema if not exists private;
revoke all on schema private from public, anon, authenticated;

create table if not exists private.codes  (id text primary key, data text not null, ends timestamptz not null);
create table if not exists private.people (person bytea primary key);
create table if not exists private.days   (day date, os text, person bytea, primary key (day, os, person));
create table if not exists private.tries  (who bytea, what text, minute timestamptz, n int not null, primary key (who, what, minute));
create index if not exists codes_ends on private.codes (ends);
create index if not exists tries_minute on private.tries (minute);
alter table private.codes enable row level security;
alter table private.people enable row level security;
alter table private.days enable row level security;
alter table private.tries enable row level security;

-- Counts the requests of an address in this minute. Only a hash of the address is kept, for a few minutes.
create or replace function private.too_many(what text, most int) returns boolean language plpgsql set search_path = '' as $$
declare
  h json := nullif(current_setting('request.headers', true), '')::json;
  who bytea := sha256(convert_to(coalesce(h->>'cf-connecting-ip', h->>'x-forwarded-for', 'unknown'), 'UTF8'));
  count int;
begin
  delete from private.tries t where t.minute < now() - interval '5 minutes';
  insert into private.tries as t values (who, too_many.what, date_trunc('minute', now()), 1)
    on conflict on constraint tries_pkey do update set n = t.n + 1 returning t.n into count;
  return count > most;
end $$;

-- Answers: ok, taken, busy (too many requests, or full), bad.
create or replace function public.save_code(id text, data text) returns text language plpgsql security definer set search_path = '' as $$
begin
  if id is null or data is null or id !~ '^[0-9a-f]{32}$' or length(data) not between 40 and 16000 or data !~ '^[A-Za-z0-9_-]+$' then return 'bad'; end if;
  if private.too_many('code', 20) then return 'busy'; end if;
  delete from private.codes c where c.ends < now();
  if (select count(*) from private.codes) >= 15000 then return 'busy'; end if; -- the free database holds 500 MB
  insert into private.codes values (save_code.id, save_code.data, now() + interval '1 hour') on conflict do nothing;
  return case when found then 'ok' else 'taken' end;
end $$;

-- Answers {"state": "ok", "data": ...}, or the state missing, busy or bad.
create or replace function public.read_code(id text) returns json language plpgsql security definer set search_path = '' as $$
declare found_data text;
begin
  if id is null or id !~ '^[0-9a-f]{32}$' then return json_build_object('state', 'bad'); end if;
  if private.too_many('code', 20) then return json_build_object('state', 'busy'); end if;
  select c.data into found_data from private.codes c where c.id = read_code.id and c.ends > now();
  return case when found_data is null then json_build_object('state', 'missing') else json_build_object('state', 'ok', 'data', found_data) end;
end $$;

-- Once a day from each app: a random number, of which only a hash is kept, and the system.
create or replace function public.ping(id text, os text) returns text language plpgsql security definer set search_path = '' as $$
declare
  today date := (now() at time zone 'utc')::date;
  hash bytea;
begin
  if id is null or os is null or id !~ '^[0-9a-f]{32}$' or os not in ('mac', 'windows', 'android') then return 'bad'; end if;
  if private.too_many('ping', 300) then return 'busy'; end if; -- many users share the address of a VPN server
  hash := sha256(convert_to(id, 'UTF8'));
  insert into private.people values (hash) on conflict do nothing;
  insert into private.days values (today, ping.os, hash) on conflict do nothing;
  delete from private.days d where d.day < today - 30;
  return 'ok';
end $$;

-- The password for the number of users in the app. To choose it: select private.set_password('at least 12 letters');
create table if not exists private.owner (one boolean primary key default true check (one), hash bytea not null);
alter table private.owner enable row level security;
create or replace function private.set_password(password text) returns text language plpgsql set search_path = '' as $$
begin
  if password is null or length(password) < 12 then return 'Too short: at least 12 letters are needed.'; end if;
  insert into private.owner as o values (true, sha256(convert_to(password, 'UTF8'))) on conflict (one) do update set hash = excluded.hash;
  return 'The password is set.';
end $$;

-- Answers {"state": "ok", ...} with the numbers, or the state wrong or busy.
create or replace function public.user_count(password text) returns json language plpgsql security definer set search_path = '' as $$
declare utc date := (now() at time zone 'utc')::date;
begin
  if private.too_many('password', 10) then return json_build_object('state', 'busy'); end if;
  if not exists (select from private.owner o where o.hash = sha256(convert_to(coalesce(password, ''), 'UTF8'))) then return json_build_object('state', 'wrong'); end if;
  return (select json_build_object('state', 'ok', 'all', s.all_users, 'month', s.month, 'week', s.week, 'today', s.today, 'mac', s.mac, 'windows', s.windows, 'android', s.android,
      'days', (select json_agg((select count(distinct d.person) from private.days d where d.day = utc - n) order by n desc) from generate_series(0, 29) n))
    from private.stats s);
end $$;

-- For the owner, also here: select * from private.stats;
create or replace view private.stats as
  with t as (select (now() at time zone 'utc')::date as today)
  select (select count(*) from private.people) as all_users,
         count(distinct person) filter (where day > today - 30) as month,
         count(distinct person) filter (where day > today - 7) as week,
         count(distinct person) filter (where day = today) as today,
         count(distinct person) filter (where day > today - 30 and os = 'mac') as mac,
         count(distinct person) filter (where day > today - 30 and os = 'windows') as windows,
         count(distinct person) filter (where day > today - 30 and os = 'android') as android
  from t left join private.days on true;

-- An anonymous WARP account, for networks where Cloudflare's own address for this is blocked. The user has agreed to Cloudflare's terms in the app.
-- Only the public key of the device passes through here, and nothing is kept: not the key, not the account, and not its token, which is not even handed on.
-- Answers {"state": "ok", "config": ...}, or the state bad, busy or failed.
create extension if not exists http with schema extensions;
create table if not exists private.accounts (day date primary key, n int not null);
alter table private.accounts enable row level security;
create or replace function public.warp_account(key text) returns json language plpgsql security definer set search_path = 'extensions' set statement_timeout = '20s' as $$
declare
  api constant text := 'https://api.cloudflareclient.com/v0a2158/reg';
  today int;
  answer record;
  made json;
begin
  -- A public key on the curve P-256, always 91 bytes that begin in the same way
  if key is null or key !~ '^MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE[A-Za-z0-9+/]{86}==$' then return json_build_object('state', 'bad'); end if;
  if private.too_many('warp', 3) then return json_build_object('state', 'busy'); end if;
  delete from private.accounts a where a.day < current_date;
  insert into private.accounts as a values (current_date, 1) on conflict (day) do update set n = a.n + 1 returning a.n into today;
  if today > 1000 then return json_build_object('state', 'busy'); end if; -- so that nobody uses this project to make accounts in masses
  begin -- a block of its own, as a failure takes back what was done in it, and the counting above has to stay
    perform http_set_curlopt('CURLOPT_TIMEOUT_MS', '8000');
    -- Every account begins with a key for WireGuard, here one that nobody has the other half of.
    select r.status, r.content into answer from http(('POST', api, array[http_header('User-Agent', 'V2Go')], 'application/json', json_build_object(
      'key', encode(sha256(convert_to(gen_random_uuid()::text || gen_random_uuid()::text, 'UTF8')), 'base64'), 'tos', to_char(now() at time zone 'utc', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'),
      'type', 'Android', 'model', 'PC', 'locale', 'en_US', 'install_id', '', 'fcm_token', '')::text)::http_request) r;
    if answer.status <> 200 then return json_build_object('state', 'failed'); end if;
    made := answer.content::json;
    if made->>'id' !~ '^[A-Za-z0-9.-]+$' or made->>'token' !~ '^[A-Za-z0-9._-]+$' then return json_build_object('state', 'failed'); end if;
    select r.status, r.content into answer from http(('PATCH', api || '/' || (made->>'id'), array[http_header('User-Agent', 'V2Go'), http_header('Authorization', 'Bearer ' || (made->>'token'))], 'application/json',
      json_build_object('key', key, 'key_type', 'secp256r1', 'tunnel_type', 'masque')::text)::http_request) r;
    if answer.status <> 200 then return json_build_object('state', 'failed'); end if;
    made := answer.content::json->'config';
    return json_build_object('state', 'ok', 'config', json_build_object('peers', json_build_array(json_build_object('public_key', made->'peers'->0->>'public_key')), 'interface', made->'interface'));
  exception when others then return json_build_object('state', 'failed'); -- not reached, too slow, or an unknown answer
  end;
end $$;

revoke all on all tables in schema private from public, anon, authenticated;
revoke all on all functions in schema private from public, anon, authenticated;
revoke all on function public.save_code(text, text), public.read_code(text), public.ping(text, text), public.user_count(text), public.warp_account(text) from public, anon, authenticated;
grant execute on function public.save_code(text, text), public.read_code(text), public.ping(text, text), public.user_count(text), public.warp_account(text) to anon;
commit;
