import worker from "./worker.js";
import assert from "node:assert/strict";

const store = new Map();
const sent = [];
const rows = new Map();
const PROGRESS = { prepare(sql) { return { bind(...a) { return {
  async first() { assert.match(sql,/^SELECT/); return rows.get(a[0]) || null; },
  async run() {
    let n = 0;
    if (sql.startsWith("INSERT")) { if (!rows.has(a[0])) { rows.set(a[0],{rev:a[1],blob:a[2]}); n=1; } }
    else if (sql.startsWith("UPDATE")) { if (rows.get(a[2])?.rev === a[3]) { rows.set(a[2],{rev:a[0],blob:a[1]}); n=1; } }
    else if (sql.startsWith("DELETE")) n = rows.delete(a[0]) ? 1 : 0;
    else throw new Error(sql);
    return {meta:{changes:n}};
  }
}; } }; } };
globalThis.fetch = async (url, init) => { sent.push({ url: String(url), body: JSON.parse(init.body) }); return new Response("{}"); };
const env = { PROGRESS,
  BOT_USERNAME: "ShabPa_Bot", TELEGRAM_BOT_TOKEN: "123:test", WEBHOOK_SECRET: "hook-secret", PEPPER: "pepper-secret",
  ACCOUNTS: {
    async get(key, type) { const v = store.get(key); return v === undefined ? null : type === "json" ? JSON.parse(v) : v; },
    async put(key, value) { store.set(key, value); },
    async delete(key) { store.delete(key); },
  },
};
const call = (method, path, body, headers = {}) =>
  worker.fetch(new Request("https://x.test" + path, { method, headers: { "content-type": "application/json", "cf-connecting-ip": "1.2.3.4", ...headers }, body: body ? JSON.stringify(body) : undefined }), env);

// 1. start a login, nothing is confirmed yet
let r = await call("POST", "/v1/login/start");
assert.equal(r.status, 200);
const { code, url } = await r.json();
assert.match(url, /^https:\/\/t\.me\/ShabPa_Bot\?start=login_/);
r = await call("GET", "/v1/login/poll?code=" + code);
assert.equal(r.status, 202);
assert.equal((await call("GET", "/v1/login/poll?code=short")).status, 400);

// 2. only a call with the webhook secret in the path counts
const tg = (id) => ({ message: { text: "/start login_" + code, from: { id }, chat: { id } } });
assert.equal((await call("POST", "/telegram/wrong", tg(777))).status, 401);
r = await call("GET", "/v1/login/poll?code=" + code);
assert.equal(r.status, 202, "a wrong secret confirms nothing");
assert.equal((await call("POST", "/telegram/hook-secret", tg(777))).status, 200);
assert.ok(sent.some((s) => s.body.chat_id === 777), "the person gets a confirmation in Telegram");

// 3. the app collects its token once
r = await call("GET", "/v1/login/poll?code=" + code);
assert.equal(r.status, 200);
const { token } = await r.json();
assert.ok(token.length >= 32);
assert.equal((await call("GET", "/v1/login/poll?code=" + code)).status, 410, "a login code works once");
assert.ok(![...store.keys()].some((k) => k.includes(token)), "the token itself is never stored, only its hash");
assert.ok(![...store.values()].some((v) => v.includes("777")), "the Telegram id is not stored in the clear");

// 4. Legacy snapshots are never wallet authority; writes are disabled.
const auth = { authorization: "Bearer " + token };
assert.equal((await call("GET", "/v2/progress")).status, 401);
r = await call("GET", "/v2/progress", null, auth);
const empty = await r.json(); assert.equal(empty.rev,0); assert.equal(empty.progress,null);
const uid = empty.accountId;
const legacy = JSON.stringify({Feathers:120,TotalFeathers:900,Owned:["hat-cap"],Birthday:"1990-01-01",Medals:{hello:"2026-01-02",birthday:"2026-01-01"}});
store.set("save:"+uid,JSON.stringify({rev:1,blob:legacy}));
assert.equal((await call("PUT","/v1/save",{rev:1,blob:"{}"},auth)).status,426);
r = await call("GET","/v2/progress",null,auth);
const restored = await r.json();
assert.equal(restored.walletStatus,"unavailable"); assert.equal(restored.legacyBackup,true);
assert.equal(restored.progress.earnedXp,900); assert.deepEqual(restored.progress.medals,{hello:"2026-01-02"});
assert.ok(!JSON.stringify(restored).includes("hat-cap"));
const p = {...restored.progress,earnedXp:100};
assert.equal((await call("PUT","/v2/progress",{schema:2,rev:0,progress:{...p,feathers:99999}},auth)).status,400);
assert.equal((await call("PUT","/v2/progress",{schema:2,rev:0,progress:p},auth)).status,200);
const pair = await Promise.all([call("PUT","/v2/progress",{schema:2,rev:1,progress:{...p,earnedXp:1000}},auth), call("PUT","/v2/progress",{schema:2,rev:1,progress:{...p,earnedXp:1100}},auth)]);
assert.deepEqual(pair.map(r=>r.status).sort(),[200,409]);
r=await call("GET","/v2/progress",null,auth); const final = await r.json();
assert.equal(final.rev,2); assert.ok(final.progress.earnedXp >= 1000);
assert.equal(JSON.parse(store.get("save:"+uid)).blob,legacy);
delete env.PROGRESS;
assert.equal((await call("GET","/v2/progress",null,auth)).status,503);
env.PROGRESS=PROGRESS;

// 5. a second login of the same Telegram account reaches the same save
r = await call("POST", "/v1/login/start"); const second = await r.json();
await call("POST", "/telegram/hook-secret", { message: { text: "/start login_" + second.code, from: { id: 777 }, chat: { id: 777 } } });
const t2 = (await (await call("GET", "/v1/login/poll?code=" + second.code)).json()).token;
r = await call("GET", "/v2/progress", null, { authorization: "Bearer " + t2 });
assert.equal((await r.json()).rev, 2);
// and another person does not
r = await call("POST", "/v1/login/start"); const third = await r.json();
await call("POST", "/telegram/hook-secret", { message: { text: "/start login_" + third.code, from: { id: 888 }, chat: { id: 888 } } });
const t3 = (await (await call("GET", "/v1/login/poll?code=" + third.code)).json()).token;
assert.equal((await (await call("GET", "/v2/progress", null, { authorization: "Bearer " + t3 })).json()).progress, null);

// 6. logout kills one token; deleting the account removes everything
assert.equal((await call("POST", "/v1/logout", null, { authorization: "Bearer " + t2 })).status, 200);
assert.equal((await call("GET", "/v2/progress", null, { authorization: "Bearer " + t2 })).status, 401);
assert.equal((await call("DELETE", "/v1/account", null, auth)).status, 200);
assert.equal((await call("GET", "/v1/save", null, auth)).status, 401);
assert.ok(![...store.keys()].some((k) => k.startsWith("save:") && JSON.parse(store.get(k)).blob.includes("120")), "the save is gone");

// 7. the login start is rate limited
let last;
for (let i = 0; i < 25; i++) last = await call("POST", "/v1/login/start");
assert.equal(last.status, 429);
assert.equal(rows.size,0);
console.log("account worker: all good");
