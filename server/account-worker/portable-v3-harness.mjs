// Synthetic local protocol fixture only. No network listener, no real Telegram request or credentials.
import worker from "./worker.js";
import {DatabaseSync} from "node:sqlite";
import {readFileSync} from "node:fs";
import {createInterface} from "node:readline";
import {pathToFileURL} from "node:url";
import path from "node:path";
const sqlite=new DatabaseSync(":memory:");
sqlite.exec(readFileSync(new URL("./schema-v3.sql",import.meta.url),"utf8"));
const DB={
 prepare(sql){return {bind(...a){return {first(){return sqlite.prepare(sql).get(...a)||null;},run(){return {meta:{changes:Number(sqlite.prepare(sql).run(...a).changes)}};}};}}},
 batch(stmts){sqlite.exec("BEGIN IMMEDIATE");try{const results=stmts.map(s=>s.run());sqlite.exec("COMMIT");return results;}catch(e){sqlite.exec("ROLLBACK");throw e;}}
};
const env={PORTABLE_V3_ENABLED:"staging",PROFILE_V3:DB,PEPPER:"synthetic-integration-pepper",WEBHOOK_SECRET:"test-hook",TELEGRAM_V3_WEBHOOK_SECRET:"test-header",BOT_USERNAME:"TestOnlyBot"};
const relayRoot=process.env.PORTABLE_RELAY_TEST_ROOT;
console.log=(...args)=>console.error(...args); // stdout reserved for the local JSON-line protocol
let relayWorker,relayEnv,updateId=0;
if(relayRoot){
 const url=p=>pathToFileURL(path.join(relayRoot,p)).href;
 relayWorker=(await import(url("src/worker.js"))).default;
 const {hubWorld}=await import(url("test/helpers.mjs"));
 const linked=hubWorld({PORTABLE_V3_ENABLED:"staging",WALLET_V2_ENABLED:"staging",PEPPER:env.PEPPER,
  PORTABLE_LINK_SECRET:"synthetic-linked-service-secret-32-characters",
  PORTABLE_ACCOUNT:{fetch:req=>worker.fetch(req,env)}});
 relayEnv=linked.env;
 await linked.parts.store.updateChat(777,c=>{c.feathers.balance=10000;c.accountWallet={version:2,id:"a".repeat(32),owned:[],receipts:{}};});
 await linked.parts.store.updateChat(888,c=>{c.feathers.balance=123;c.accountWallet={version:2,id:"b".repeat(32),owned:[],receipts:{}};});
 env.PORTABLE_WALLET_ENABLED="staging";env.PORTABLE_LINK_SECRET=relayEnv.PORTABLE_LINK_SECRET;
 env.WALLET_RELAY={fetch:req=>relayWorker.fetch(req,relayEnv)};
}
for await (const line of createInterface({input:process.stdin,crlfDelay:Infinity})){
 try{
  const r=JSON.parse(line),headers={"content-type":"application/json","cf-connecting-ip":"192.0.2.50"};
  if(r.bearer)headers.authorization="Bearer "+r.bearer;
  if(r.webhook===true)headers["x-telegram-bot-api-secret-token"]="test-header";
  const response=relayWorker&&r.webhook===true
   ?await relayWorker.fetch(new Request("https://relay.invalid/telegram",{method:"POST",headers:{"x-telegram-bot-api-secret-token":"hook-secret"},body:JSON.stringify({...JSON.parse(r.body),update_id:++updateId})}),relayEnv)
   :await worker.fetch(new Request("https://staging.invalid"+r.path,{method:r.method,headers,body:r.body??undefined}),env);
  process.stdout.write(JSON.stringify({status:response.status,body:await response.text()})+"\n");
 }catch(e){process.stdout.write(JSON.stringify({status:500,body:"{}"})+"\n");}
}
sqlite.close();
