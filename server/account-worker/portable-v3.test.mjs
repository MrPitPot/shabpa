import worker from "./worker.js";
import { emptyProgress } from "./progress.js";
import assert from "node:assert/strict";
import { DatabaseSync } from "node:sqlite";
import { readFileSync } from "node:fs";

const sqlite=new DatabaseSync(":memory:");
sqlite.exec(readFileSync(new URL("./schema-v3.sql",import.meta.url),"utf8"));
let rowsWritten=0, queries=0;
const DB={
 prepare(sql){return {bind(...a){return {
  first(){queries++;return sqlite.prepare(sql).get(...a)||null;},
  run(){queries++;const r=sqlite.prepare(sql).run(...a);rowsWritten+=Number(r.changes);return {meta:{changes:Number(r.changes)}};}
 };}}},
 batch(stmts){sqlite.exec("BEGIN IMMEDIATE");try{const values=stmts.map(s=>s.run());sqlite.exec("COMMIT");return values;}catch(e){sqlite.exec("ROLLBACK");throw e;}}
};
const env={PROFILE_V3:DB,PEPPER:"test-synthetic-pepper-12345",WEBHOOK_SECRET:"test-hook",TELEGRAM_V3_WEBHOOK_SECRET:"test-header",BOT_USERNAME:"TestOnlyBot"};
const headers=(token,extra={})=>({"content-type":"application/json","cf-connecting-ip":"192.0.2.50",...token&&{authorization:"Bearer "+token},...extra});
const call=(method,path,b,token,extra)=>worker.fetch(new Request("https://staging.invalid"+path,{method,headers:headers(token,extra),body:b===undefined?undefined:JSON.stringify(b)}),env);
const tg=(code,id=111,type="private")=>({message:{text:"/start login_v3_"+code,from:{id,is_bot:false},chat:{id,type}}});
assert.equal((await call("POST","/v3/login/start")).status,404,"default disabled");
env.PORTABLE_V3_ENABLED="staging";
const login=(await (await call("POST","/v3/login/start")).json());
assert.match(login.url,/start=login_v3_/);
assert.notEqual(login.code,login.pollSecret);
assert.equal((await call("POST","/v3/login/poll",{code:login.code},login.pollSecret)).status,202);
assert.equal((await call("POST","/telegram/test-hook",tg(login.code),null)).status,401,"secret header mandatory");
assert.equal((await call("POST","/telegram/test-hook",tg(login.code,111,"group"),null,{"x-telegram-bot-api-secret-token":"test-header"})).status,400);
assert.equal((await call("POST","/v3/login/poll",{code:login.code},"a".repeat(43))).status,410);
assert.equal((await call("POST","/telegram/test-hook",tg(login.code),null,{"x-telegram-bot-api-secret-token":"test-header"})).status,200);
const polls=await Promise.all([call("POST","/v3/login/poll",{code:login.code},login.pollSecret),call("POST","/v3/login/poll",{code:login.code},login.pollSecret)]);
assert.deepEqual(polls.map(p=>p.status).sort(),[200,410]);
const first=await polls.find(p=>p.status===200).json(),token=first.token;
assert.equal((await call("GET","/v3/status",undefined,"a".repeat(43))).status,401);
assert.equal((await call("GET","/v3/profile",undefined,token)).status,403);
const consent={progress:true,name:true,archive:false,history:true};
assert.equal((await call("PUT","/v3/consent",consent,token)).status,200);
let r=await call("GET","/v3/profile",undefined,token);let p=await r.json();
assert.equal(p.accountId,first.accountId);assert.equal(p.rev,0);assert.equal(p.walletStatus,"unavailable");
const archive={kind:"local-unverified",id:"archive-1",localFeathers:200,earnedXp:400,owned:["hat-abc"],worn:{hat:"hat-abc"},theme:"matrix"};
const session={id:"a".repeat(64),game:"Test Game",startUtc:"2026-12-01T12:00:00Z",seconds:90};
const req=(rev,opId,changes)=>({schema:3,rev,opId,changes});
assert.equal((await call("PUT","/v3/profile",req(0,"arch-required",{archive}),token)).status,400);
assert.equal((await call("PUT","/v3/profile",req(0,"bad-wallet",{feathers:999}),token)).status,400);
assert.equal((await call("PUT","/v3/profile",req(0,"bad-history",{history:[{...session,game:"C:\\secret\\game"}]}),token)).status,400);
assert.equal((await call("PUT","/v3/profile",req(0,"bad-id",{history:[{...session,id:"not-a-hash"}]}),token)).status,400);
assert.equal((await call("PUT","/v3/consent",{...consent,archive:true},token)).status,200);
const firstPut=req(0,"one",{progress:{...emptyProgress(),earnedXp:600},name:"Test",archive,history:[session]});
assert.equal((await call("PUT","/v3/profile",firstPut,token)).status,200);
const writesBefore=rowsWritten;
assert.equal((await (await call("PUT","/v3/profile",firstPut,token)).json()).replayed,true);
assert.equal(rowsWritten,writesBefore,"retry adds no row writes");
assert.equal((await call("PUT","/v3/profile",req(0,"one",{name:"Other"}),token)).status,409);
assert.equal((await call("PUT","/v3/profile",req(1,"bad-edit",{history:[{...session,seconds:180}]}),token)).status,409);
assert.equal((await call("PUT","/v3/profile",req(1,"bad-arch",{archive:{...archive,localFeathers:999}}),token)).status,409);
const pair=await Promise.all([call("PUT","/v3/profile",req(1,"two",{name:"Second"}),token),call("PUT","/v3/profile",req(1,"three",{name:"Third"}),token)]);
assert.deepEqual(pair.map(x=>x.status).sort(),[200,409]);
p=await (await call("GET","/v3/profile",undefined,token)).json();assert.equal(p.rev,2);assert.deepEqual(p.profile.history,[session]);assert.deepEqual(p.profile.archives,[archive]);
const nochange=rowsWritten;
assert.equal((await (await call("PUT","/v3/profile",req(2,"nochange",{name:p.profile.name}),token)).json()).unchanged,true);
assert.equal(rowsWritten,nochange);
async function signIn(id) {
 const l=await (await call("POST","/v3/login/start")).json();
 await call("POST","/telegram/test-hook",tg(l.code,id),null,{"x-telegram-bot-api-secret-token":"test-header"});
 return (await (await call("POST","/v3/login/poll",{code:l.code},l.pollSecret)).json());
}
const second=await signIn(111);assert.equal(second.accountId,first.accountId);
const outsider=await signIn(222);assert.notEqual(outsider.accountId,first.accountId);
await call("PUT","/v3/consent",{...consent,archive:true},second.token);
await call("PUT","/v3/consent",{...consent,archive:true},outsider.token);
assert.equal((await (await call("GET","/v3/profile",undefined,outsider.token)).json()).rev,0);
assert.equal((await (await call("GET","/v3/profile",undefined,second.token)).json()).rev,2);
await call("PUT","/v3/consent",{progress:false,name:false,history:false,archive:false},token);
assert.equal((await call("GET","/v3/profile",undefined,token)).status,403);
assert.equal((await call("PUT","/v3/profile",req(2,"not-consented",{name:"No"}),token)).status,403);
assert.equal((await (await call("GET","/v3/profile",undefined,second.token)).json()).rev,2,"opt out a device retains account copy");
await call("POST","/v3/logout",undefined,second.token);
assert.equal((await call("GET","/v3/profile",undefined,second.token)).status,401);
const reinstall=await signIn(111);assert.equal(reinstall.accountId,first.accountId);
await call("PUT","/v3/consent",{...consent,archive:true},reinstall.token);
const recovered=await (await call("GET","/v3/profile",undefined,reinstall.token)).json();
assert.equal(recovered.rev,2);assert.equal(recovered.profile.progress.earnedXp,600);
assert.deepEqual(recovered.profile.history,[session]);assert.deepEqual(recovered.profile.archives,[archive]);
assert.equal(recovered.walletStatus,"unavailable");
const restoreWrites=rowsWritten;
assert.equal((await (await call("PUT","/v3/profile",req(2,"reimport",{history:[session]}),reinstall.token)).json()).unchanged,true);
assert.equal(rowsWritten,restoreWrites,"restored summary deduped without writes");
// Corruption is never a fresh zero profile.
sqlite.prepare("UPDATE portable_profile_v3 SET blob=? WHERE uid=?").run("{bad",first.accountId);
const third=await signIn(111);await call("PUT","/v3/consent",{...consent,archive:true},third.token);
assert.equal((await call("GET","/v3/profile",undefined,third.token)).status,503);
assert.equal((await call("PUT","/v3/profile",req(2,"bad",{name:"x"}),third.token)).status,503);
assert.equal(sqlite.prepare("SELECT blob FROM portable_profile_v3 WHERE uid=?").get(first.accountId).blob,"{bad");
assert.ok(!JSON.stringify(sqlite.prepare("SELECT * FROM session_v3").all()).includes(token),"bearer never stored");
console.log("portable-v3 integration: all assertions passed; synthetic SQLite", {queries,rowsWritten});

// Service-binding integration contract; real relay implementation tested separately.
// No production endpoint. The synthetic relay never receives raw Telegram ID from portable.
const wallet={managed:true,walletId:"b".repeat(32),balance:100,owned:[],catalogVersion:"catalog-v1"};
const catalog=[{item:"hat-test",price:30}];
let calls=0, receipts=new Map();
env.PORTABLE_WALLET_ENABLED="staging";env.PORTABLE_LINK_SECRET="synthetic-link-secret-32-characters";
env.WALLET_RELAY={async fetch(req){
 assert.equal(new URL(req.url).pathname,"/internal/v3/wallet");
 assert.equal(req.headers.get("authorization"),"Bearer "+env.PORTABLE_LINK_SECRET);
 calls++;const x=await req.json();
 if(x.uid!==first.accountId)return Response.json({status:"unavailable"});
 if(x.action==="read")return Response.json({status:"ok",wallet,catalog});
 if(x.action==="buy"){
  if(receipts.has(x.requestId))return Response.json({status:"ok",wallet,charged:0,already:true});
  assert.equal(x.item,"hat-test");assert.equal(x.expectedPrice,30);assert.equal(x.catalogVersion,"catalog-v1");
  wallet.balance-=30;wallet.owned.push(x.item);receipts.set(x.requestId,x.item);
  return Response.json({status:"ok",wallet,charged:30,already:false});
 }
 return Response.json({status:"unavailable"});
}};
const l=await (await call("POST","/v3/login/start")).json();
assert.equal((await call("POST","/internal/v3/verify",{code:l.code,uid:first.accountId})).status,401);
assert.equal((await call("POST","/telegram/test-hook",tg(l.code,111),null,{"x-telegram-bot-api-secret-token":"test-header"})).status,409);
const verify={authorization:"Bearer "+env.PORTABLE_LINK_SECRET};
assert.equal((await (await call("POST","/internal/v3/verify",{code:l.code,uid:first.accountId},null,verify)).json()).ok,true);
assert.equal((await (await call("POST","/internal/v3/verify",{code:l.code,uid:first.accountId},null,verify)).json()).ok,true);
const linked=await (await call("POST","/v3/login/poll",{code:l.code},l.pollSecret)).json();
assert.equal(linked.accountId,first.accountId);
assert.equal((await call("GET","/v3/wallet",undefined,linked.token)).status,403);
assert.equal(calls,0);
await call("PUT","/v3/consent",{progress:false,name:false,history:false,archive:false,wallet:true},linked.token);
assert.equal((await (await call("GET","/v3/wallet",undefined,linked.token)).json()).wallet.balance,100);
const buy={item:"hat-test",requestId:"d".repeat(32),expectedPrice:30,catalogVersion:"catalog-v1"};
assert.equal((await call("POST","/v3/wallet",{...buy,uid:outsider.accountId},linked.token)).status,400);
assert.equal((await (await call("POST","/v3/wallet",buy,linked.token)).json()).charged,30);
assert.equal((await (await call("POST","/v3/wallet",buy,linked.token)).json()).charged,0);
await call("PUT","/v3/consent",{progress:true,name:true,history:false,archive:false,wallet:true},reinstall.token);
assert.equal((await (await call("GET","/v3/wallet",undefined,reinstall.token)).json()).wallet.balance,70);
assert.equal((await (await call("GET","/v3/wallet",undefined,reinstall.token)).json()).wallet.owned[0],"hat-test");
const look={rev:0,opId:"e".repeat(32),look:{worn:{hat:"hat-test"},theme:null}};
assert.equal((await call("PUT","/v3/wallet/look",{...look,look:{worn:{hat:"hat-unowned"},theme:null}},linked.token)).status,400);
assert.equal((await call("PUT","/v3/wallet/look",{...look,look:{worn:{glasses:"hat-test"},theme:null}},linked.token)).status,400);
assert.equal((await call("PUT","/v3/wallet/look",look,linked.token)).status,200);
assert.equal((await (await call("PUT","/v3/wallet/look",look,linked.token)).json()).rev,1);
assert.deepEqual((await (await call("GET","/v3/wallet/look",undefined,reinstall.token)).json()).look,look.look);
assert.equal((await call("PUT","/v3/wallet/look",{...look,opId:"f".repeat(32),look:{worn:{},theme:null}},reinstall.token)).status,409);
await call("PUT","/v3/consent",{progress:false,name:false,history:false,archive:false,wallet:true},outsider.token);
assert.equal((await (await call("GET","/v3/wallet",undefined,outsider.token)).json()).status,"unavailable");
// Explicit privacy deletion removes all portable profile copies and sessions, never wallet.
assert.equal((await (await call("GET","/v3/profile/revision",undefined,linked.token)).json()).rev,2,"revision available without profile consent/corrupt blob");
assert.equal((await call("DELETE","/v3/profile",{schema:3,rev:1,confirm:"delete-portable-profile"},linked.token)).status,409);
assert.equal((await call("DELETE","/v3/profile",{schema:3,rev:2,confirm:"delete-portable-profile"},linked.token)).status,200);
assert.equal(sqlite.prepare("SELECT COUNT(*) n FROM portable_profile_v3 WHERE uid=?").get(first.accountId).n,0);
assert.equal(sqlite.prepare("SELECT COUNT(*) n FROM session_v3 WHERE uid=?").get(first.accountId).n,0);
assert.equal(sqlite.prepare("SELECT COUNT(*) n FROM portable_delete_v3").get().n,0);
assert.equal(sqlite.prepare("SELECT COUNT(*) n FROM portable_look_v3 WHERE uid=?").get(first.accountId).n,0);
assert.equal((await call("GET","/v3/wallet",undefined,reinstall.token)).status,401);
assert.equal(wallet.balance,70);assert.deepEqual(wallet.owned,["hat-test"]);
console.log("wallet service binding + opt-in + cross-device + privacy delete assertions passed");
