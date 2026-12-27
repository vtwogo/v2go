const number = new Intl.NumberFormat('en-US');
const date = new Intl.DateTimeFormat('en-US', { day: 'numeric', month: 'short', timeZone: 'UTC' });
const n = v => number.format(v), d = day => date.format(new Date(day));

const shell = (body, title = 'Users') => `<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="robots" content="noindex"><meta name="theme-color" content="#050706"><link rel="icon" href="/icon.png"><title>v2go · ${title}</title>
<style>
@font-face{font-family:Inter;src:url(/fonts/inter.woff2) format("woff2");font-weight:100 900;font-display:swap}
@font-face{font-family:Vazirmatn;src:url(/fonts/vazirmatn.woff2) format("woff2");font-weight:100 900;font-display:swap;unicode-range:U+0600-06FF,U+0750-077F,U+200C-200E,U+FB50-FDFF,U+FE70-FEFC}
:root{color-scheme:dark;--ink:#f3f7f4;--muted:#a3b0a7;--line:#1f2822;--card:#0b0f0ce6;--mark:#4fb86a;--green:#5fdc84}
*{box-sizing:border-box}body{margin:0;min-height:100vh;background:radial-gradient(900px 420px at 50% -160px,#1c5a3480,transparent) no-repeat #050706;color:var(--ink);font:15px/1.7 Inter,Vazirmatn,system-ui,Tahoma,sans-serif}
:focus-visible{outline:2px solid var(--green);outline-offset:3px}button{font:inherit;color:inherit;cursor:pointer}
header{display:flex;align-items:center;gap:12px;margin-bottom:24px}header img{width:38px;height:38px;border-radius:11px}header h1{margin:0;flex:1}header button{height:40px;padding:0 18px;border-radius:20px;border:1px solid #2a4433;background:#0b0f0c}header button:hover{background:#17201a}
/* the page to log in, with the eclipse of the website */
.enter{min-height:100vh;display:flex;flex-direction:column;align-items:center;justify-content:center;padding:24px 20px 48px;overflow:hidden;text-align:center;max-width:none}
.eclipse{position:relative;width:100vw;flex:none;height:330px;-webkit-mask:linear-gradient(transparent,#000 24% 76%,transparent);mask:linear-gradient(transparent,#000 24% 76%,transparent)}
.eclipse i{position:absolute;left:50%;top:50%;width:min(1100px,170vw);height:130%;transform:translate(-50%,-50%);background:radial-gradient(closest-side,#2f9d5380 0,#2c944e78 14%,#26824463 28%,#1e6b374a 42%,#17562c30 57%,#1147231a 72%,#0d3a1c0a 87%,transparent);animation:pass 40s ease-in-out infinite alternate}
.eclipse b{position:absolute;left:50%;top:50%;width:210px;height:210px;transform:translate(-50%,-50%);border-radius:50%;background:#050706;box-shadow:0 0 9px -1px #f3fff6,0 0 44px #7be39c,inset 0 0 10px #d6ffe2;display:grid;place-items:center}
.eclipse img{width:74px;height:74px;border-radius:21px}@keyframes pass{from{transform:translate(-56%,-50%)}to{transform:translate(-44%,-50%)}}
.enter form{width:min(380px,100%);margin-top:16px;display:grid;gap:12px}.enter label{position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%)}
.enter input[type=password]{height:56px;width:100%;border-radius:28px;border:1px solid #2a4433;background:#0b110dcc;color:var(--ink);font:inherit;font-size:17px;text-align:center;padding:0 24px;outline:0;transition:border-color .2s,box-shadow .2s}
.enter input::placeholder{color:#7d8a81}.enter input[type=password]:focus{border-color:var(--green);box-shadow:0 0 0 4px #5fdc8426}
.enter button{height:56px;border:0;border-radius:28px;background:#fff;color:#060a07;font-weight:650;font-size:17px;transition:transform .12s ease-out,background .3s,box-shadow .3s}.enter button:hover{background:var(--green);box-shadow:0 0 0 5px #5fdc8426,0 8px 34px #5fdc8459}.enter button:active{transform:scale(.97)}
.enter .wrong{color:#ff8f85;font-size:14px}.enter a{margin-top:26px;color:var(--muted);text-decoration:none}.enter a:hover{color:var(--ink)}
@media(prefers-reduced-motion:reduce){*{animation:none!important;transition:none!important}}@media(max-height:680px){.eclipse{height:230px}.eclipse b{width:150px;height:150px}.eclipse img{width:56px;height:56px;border-radius:16px}}
main{max-width:860px;margin:auto;padding:36px 20px}h1{font-size:20px;margin:0 0 20px}h2{font-size:15px;font-weight:600;margin:0}
section,.tile{background:var(--card);border:1px solid var(--line);border-radius:18px;padding:18px 20px}section{margin-top:14px}
.tiles{display:grid;grid-template-columns:repeat(auto-fit,minmax(160px,1fr));gap:14px}.tile b{display:block;font-size:32px;line-height:1.4;font-weight:600}
.note,.tile span,summary,.axis{color:var(--muted);font-size:13px}
.plot{position:relative;display:flex;height:190px;margin-top:34px;border-bottom:1px solid var(--line);direction:ltr}
.top{position:absolute;inset:0 0 auto;border-top:1px dashed var(--line);color:var(--muted);font-size:12px}.top i{position:absolute;bottom:0;right:0;font-style:normal}
.day{flex:1;position:relative;display:flex;align-items:flex-end;padding:0 1px;outline-offset:-1px}.day i{flex:1;max-width:24px;margin:auto auto 0;border-radius:4px 4px 0 0;background:var(--mark)}
.day:hover i,.day:focus i{background:#8ce0a1}.tip{display:none;position:absolute;bottom:100%;left:50%;transform:translate(-50%,-6px);background:#222924;border:1px solid #39423c;border-radius:9px;padding:3px 10px;white-space:nowrap;font-size:13px;z-index:1;}
.day:nth-child(-n+5) .tip{left:0;transform:translateY(-6px)}.day:nth-last-child(-n+4) .tip{left:auto;right:0;transform:translateY(-6px)}.day:hover .tip,.day:focus .tip{display:block}
.axis{display:flex;justify-content:space-between;direction:ltr;margin-top:6px}
.share{display:grid;grid-template-columns:auto 1fr auto;gap:10px 14px;align-items:center;margin-top:12px}.track{height:10px;border-radius:5px;background:#1b201d;overflow:hidden}.track i{display:block;height:100%;border-radius:5px;background:var(--mark)}
details{margin-top:14px}summary{cursor:pointer}table{border-collapse:collapse;margin-top:8px}td,th{text-align:start;padding:2px 0 2px 32px;font-weight:400}th{color:var(--muted)}
</style></head><body>${body.startsWith('<main') ? body : `<main>${body}</main>`}</body></html>`;

export const message = text => shell(`<h1>V2Go</h1><p>${text}</p>`);

export const login = wrong => shell(`<main class="enter"><div class="eclipse" aria-hidden="true"><i></i><b><img src="/icon.png" alt=""></b></div>
<form method="post" action="/stats"><input type="text" name="user" value="v2go" autocomplete="username" hidden><label for="password">Password</label><input id="password" type="password" name="password" placeholder="Password" autocomplete="current-password" required autofocus${wrong ? ' aria-describedby="wrong" aria-invalid="true"' : ''}>${wrong ? `<span class="wrong" id="wrong" role="alert">${wrong}</span>` : ''}<button>Sign in</button></form>
<a href="/">Back to website</a></main>`, 'Sign in');

export function page({ all, month, week, mac, windows, android, daily }) {
  const sum = mac + windows + android;
  const top = Math.max(1, ...daily.map(x => x.count));
  const tile = (label, value, note) => `<div class="tile"><span>${label}</span><b>${n(value)}</b><span>${note}</span></div>`;
  const share = (name, value) => `<span>${name}</span><div class="track"><i style="width:${sum ? value / (sum) * 100 : 0}%"></i></div><span>${n(value)} · ${n(sum ? Math.round(value / (sum) * 100) : 0)}%</span>`;
  return shell(`<header><img src="/icon.png" alt=""><h1>V2Go users</h1><form method="post" action="/stats"><button name="leave" value="1">Sign out</button></form></header>
<div class="tiles">${tile('Today', daily.at(-1).count, `Yesterday: ${n(daily.at(-2).count)}`)}${tile('Last 7 days', week, 'different users')}${tile('Last 30 days', month, 'different users')}${tile('All time', all, 'different users')}</div>
<section><h2>Users per day</h2>
<div class="plot"><div class="top"><i>${n(top)}</i></div>${daily.map(x => `<div class="day" tabindex="0" aria-label="${d(x.day)}: ${n(x.count)}"><i style="height:${x.count / top * 100}%"></i><span class="tip">${d(x.day)}: ${n(x.count)} ${x.count === 1 ? 'user' : 'users'}</span></div>`).join('')}</div>
<div class="axis"><span>${d(daily[0].day)}</span><span>Today</span></div>
<details><summary>Table</summary><table><tr><th>Day</th><th>Users</th></tr>${daily.toReversed().map(x => `<tr><td>${d(x.day)}</td><td>${n(x.count)}</td></tr>`).join('')}</table></details></section>
<section><h2>Systems, last 30 days</h2><div class="share">${share('Mac', mac)}${share('Windows', windows)}${share('Android', android)}</div></section>
<p class="note">Counts people who connected that day and did not turn counting off. Days are in UTC and numbers can be about 1% off. Each installation counts as one user.</p>`);
}
