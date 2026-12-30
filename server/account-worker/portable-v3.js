import { validProgress, emptyProgress, mergeProgress, readProgress } from "./progress.js";

const enc = new TextEncoder();
const now = () => Date.now();
const MAX_BYTES = 192 * 1024, MAX_HISTORY = 1000, MAX_ARCHIVES = 3;
const TTL = 5 * 60 * 1000, SESSION_TTL = 90 * 86400000;
const exact = (p, fields) => obj(p) && Object.keys(p).length === fields.length && fields.every(k => Object.hasOwn(p,k));
const obj = p => p !== null && typeof p === "object" && !Array.isArray(p);
const int = (x,max) => Number.isSafeInteger(x) && x >= 0 && x <= max;
const id = (s, max=100) => typeof s === "string" && s.length > 0 && s.length <= max && /^[a-zA-Z0-9_-]+$/.test(s);
const text = (s,max) => typeof s === "string" && s.length <= max && !/[\p{Cc}\p{Cf}<>\\/]/u.test(s.replaceAll("\u200c",""));
const day = s => typeof s === "string" && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$/.test(s) &&
 Number.isFinite(Date.parse(s)) && new Date(s).toISOString().replace(".000Z","Z") === s && +s.slice(0,4) >= 2000 && +s.slice(0,4) <= 2200;
const b64 = b => btoa(String.fromCharCode(...new Uint8Array(b))).replace(/\+/g,"-").replace(/\//g,"_").replace(/=+$/,"");
const random = n => b64(crypto.getRandomValues(new Uint8Array(n)));
const hash = async s => b64(await crypto.subtle.digest("SHA-256",enc.encode(s)));
async function hmac(pepper,s) {
 const key=await crypto.subtle.importKey("raw",enc.encode(pepper),{name:"HMAC",hash:"SHA-256"},false,["sign"]);
 return b64(await crypto.subtle.sign("HMAC",key,enc.encode(s)));
}
const eq = (a,b) => JSON.stringify(a)===JSON.stringify(b);
const json=(data,status=200)=>new Response(JSON.stringify(data),{status,headers:{"content-type":"application/json","cache-control":"no-store"}});
const err=(error,status)=>json({error},status);
const db = env => env.PROFILE_V3;
const stmt=(env,sql,...args)=>db(env).prepare(sql).bind(...args);
const enabled=env=>env.PORTABLE_V3_ENABLED==="staging" && !!db(env) && typeof env.PEPPER==="string" && env.PEPPER.length>=16;
const tokenFrom=r=>/^Bearer ([A-Za-z0-9_-]{43})$/.exec(r.headers.get("authorization")||"")?.[1];
async function body(request) {
 const size=request.headers.get("content-length");
 if (size && Number(size)>MAX_BYTES) return null;
 // Bound actual bytes instead of trusting content-length.
 const reader=request.body?.getReader();
 if (!reader) return null;
 let n=0, parts=[];
 try { for (;;) { const {value,done}=await reader.read(); if(done)break; n+=value.byteLength; if(n>MAX_BYTES){await reader.cancel();return null;}parts.push(value); } }
 finally {reader.releaseLock();}
 const all=new Uint8Array(n); let p=0; for(const part of parts){all.set(part,p);p+=part.byteLength;}
 try{return {value:JSON.parse(new TextDecoder("utf-8",{fatal:true}).decode(all)),raw:new TextDecoder().decode(all)};}catch{return null;}
}
const PROFILE_CONSENT=["progress","name","archive","history"];
const CONSENT=[...PROFILE_CONSENT,"wallet"];
const validConsent=c=>(exact(c,CONSENT)||exact(c,PROFILE_CONSENT))&&PROFILE_CONSENT.every(k=>typeof c[k]==="boolean")&&
 (!Object.hasOwn(c,"wallet")||typeof c.wallet==="boolean")&&(c.progress||!c.name&&!c.archive&&!c.history);
const normalizeConsent=c=>Object.fromEntries(CONSENT.map(k=>[k,c[k]===true]));
const noConsent=()=>normalizeConsent({});
const linkEnabled=env=>enabled(env)&&env.PORTABLE_WALLET_ENABLED==="staging"&&env.WALLET_RELAY&&
 typeof env.PORTABLE_LINK_SECRET==="string"&&env.PORTABLE_LINK_SECRET.length>=32;
const sameSecret=(a,b)=>{if(typeof a!=="string"||a.length!==b.length)return false;let d=0;for(let i=0;i<a.length;i++)d|=a.charCodeAt(i)^b.charCodeAt(i);return d===0;};
const internalAuthorized=(request,env)=>linkEnabled(env)&&sameSecret(request.headers.get("authorization"),"Bearer "+env.PORTABLE_LINK_SECRET);
const walletId=s=>typeof s==="string"&&/^[0-9a-f]{32}$/.test(s);
const walletVersion=s=>typeof s==="string"&&/^[A-Za-z0-9_.-]{1,64}$/.test(s);
const walletItem=s=>typeof s==="string"&&/^[a-zA-Z0-9_:-]{1,100}$/.test(s);
const uidValid=s=>typeof s==="string"&&/^[A-Za-z0-9_-]{43}$/.test(s);
const validWallet=w=>obj(w)&&w.managed===true&&walletId(w.walletId)&&int(w.balance,2147483647)&&
 Array.isArray(w.owned)&&w.owned.length<=300&&w.owned.every(walletItem)&&new Set(w.owned).size===w.owned.length&&walletVersion(w.catalogVersion);
const validCatalog=c=>Array.isArray(c)&&c.length<=300&&c.every(x=>exact(x,["item","price"])&&walletItem(x.item)&&int(x.price,10000000)&&x.price>0)&&new Set(c.map(x=>x.item)).size===c.length;
async function proxyWallet(env,uid,action,purchase){
 const payload=action==="buy"?{uid,action,...purchase}:{uid,action};
 const response=await env.WALLET_RELAY.fetch(new Request("https://wallet.internal/internal/v3/wallet",{
  method:"POST",headers:{"authorization":"Bearer "+env.PORTABLE_LINK_SECRET,"content-type":"application/json"},body:JSON.stringify(payload)}));
 if(action==="read"&&[403,404,409].includes(response.status))return json({status:"unavailable"});
 if(!response.ok)return err(response.status===409?"wallet-conflict":response.status===402?"insufficient-feathers":"wallet-unavailable",
  [402,403,409,429].includes(response.status)?response.status:503);
 const b=await body(response); // response also implements body and headers
 const r=b?.value;
 if(r?.status==="unavailable")return json({status:"unavailable"});
 if(r?.status!=="ok"||!validWallet(r.wallet))return err("wallet-unavailable",503);
 const wallet={managed:true,walletId:r.wallet.walletId,balance:r.wallet.balance,owned:r.wallet.owned,catalogVersion:r.wallet.catalogVersion};
 if(action==="read"){if(!validCatalog(r.catalog))return err("wallet-unavailable",503);return json({status:"ok",wallet,catalog:r.catalog});}
 if(typeof r.already!=="boolean"||!int(r.charged,10000000)||!wallet.owned.includes(purchase.item))return err("wallet-unavailable",503);
 return json({status:"ok",wallet,charged:r.charged,already:r.already});
}
const slotPrefixes={hat:"hat-",glasses:"gl-",neck:"nk-",watch:"wt-",lantern:"ln-",fur:"fu-"};
function validLook(look,wallet){
 return exact(look,["worn","theme"])&&obj(look.worn)&&Object.keys(look.worn).length<=6&&
 Object.entries(look.worn).every(([slot,item])=>Object.hasOwn(slotPrefixes,slot)&&walletItem(item)&&item.startsWith(slotPrefixes[slot])&&wallet.owned.includes(item))&&
 (look.theme===null||walletItem(look.theme)&&look.theme.startsWith("theme:")&&wallet.owned.includes(look.theme));
}
async function accountLook(request,env,a){
 if(!linkEnabled(env))return err("disabled",404);
 if(!a.consent.wallet)return err("consent-required",403);
 const response=await proxyWallet(env,a.uid,"read");
 if(!response.ok)return response;
 const snapshot=await response.json(),wallet=snapshot.wallet;
 if(!validWallet(wallet))return err("wallet-unavailable",409);
 const cur=await auth(request,env);
 if(!cur||cur.uid!==a.uid||!cur.consent.wallet)return err("consent-changed",403);
 const old=await stmt(env,"SELECT wallet_id,rev,blob,last_op,last_hash FROM portable_look_v3 WHERE uid=?",a.uid).first();
 let look={worn:{},theme:null};
 if(old){
  if(old.wallet_id!==wallet.walletId||!int(old.rev,2147483646)||old.rev<1)return err("look-review-required",409);
  try{look=JSON.parse(old.blob);}catch{return err("look-review-required",409);}
  if(!validLook(look,wallet))return err("look-review-required",409);
 }
 const rev=old?.rev??0;
 if(request.method==="GET")return json({walletId:wallet.walletId,rev,look});
 const b=await body(request),p=b?.value;
 if(!exact(p,["rev","opId","look"])||!int(p.rev,2147483645)||!walletId(p.opId)||!validLook(p.look,wallet))return err("bad-look",400);
 const digest=await hash(b.raw);
 if(old?.last_op===p.opId)return old.last_hash===digest?json({walletId:wallet.walletId,rev,look}):err("operation-conflict",409);
 if(rev!==p.rev)return err("conflict",409);
 if(eq(look,p.look))return json({walletId:wallet.walletId,rev,look});
 const sessionCheck="EXISTS(SELECT 1 FROM session_v3 WHERE token_hash=? AND uid=? AND consent=? AND expires>?)";
 const blob=JSON.stringify(p.look),next=rev+1;
 const result=old?await stmt(env,"UPDATE portable_look_v3 SET rev=?,blob=?,last_op=?,last_hash=? WHERE uid=? AND wallet_id=? AND rev=? AND "+sessionCheck,next,blob,p.opId,digest,a.uid,wallet.walletId,rev,cur.hash,cur.uid,cur.consentRaw,now()).run():
 await stmt(env,"INSERT INTO portable_look_v3(uid,wallet_id,rev,blob,last_op,last_hash) SELECT ?,?,?,?,?,? WHERE "+sessionCheck+" ON CONFLICT(uid) DO NOTHING",a.uid,wallet.walletId,next,blob,p.opId,digest,cur.hash,cur.uid,cur.consentRaw,now()).run();
 return result.meta.changes===1?json({walletId:wallet.walletId,rev:next,look:p.look}):err("conflict",409);
}
async function auth(request,env) {
 const token=tokenFrom(request);if(!token)return null;
 const tokenHash=await hash(token);
 const r=await stmt(env,"SELECT uid,expires,consent FROM session_v3 WHERE token_hash=?",tokenHash).first();
 if(!r||r.expires<=now()||!id(r.uid,43)||r.uid.length!==43)return null;
 let consent;
 try {consent=JSON.parse(r.consent);}catch{return null;}
 if(eq(consent,{}))consent=noConsent();
 return validConsent(consent)?{uid:r.uid,hash:tokenHash,consent:normalizeConsent(consent),consentRaw:r.consent}:null;
}
function validSession(s) {return exact(s,["id","game","startUtc","seconds"])&&typeof s.id==="string"&&/^[0-9a-f]{64}$/.test(s.id)&&text(s.game,80)&&s.game.length>0&&day(s.startUtc)&&int(s.seconds,86400*7)&&s.seconds>0;}
function validArchive(a) {
 return exact(a,["kind","id","localFeathers","earnedXp","owned","worn","theme"])&&a.kind==="local-unverified"&&id(a.id,64)&&
  int(a.localFeathers,10000000)&&int(a.earnedXp,10000000)&&Array.isArray(a.owned)&&a.owned.length<=300&&
  a.owned.every(x=>id(x)||typeof x==="string"&&x.startsWith("theme:")&&id(x.slice(6),94))&&new Set(a.owned).size===a.owned.length&&obj(a.worn)&&Object.keys(a.worn).length<=8&&
  Object.entries(a.worn).every(([k,v])=>["hat","glasses","neck","watch","lantern","fur"].includes(k)&&id(v)&&a.owned.includes(v))&&
  (a.theme===null||id(a.theme));
}
function validProfile(p) {
 return exact(p,["progress","name","archives","history"])&&validProgress(p.progress)&&(p.name===null||text(p.name,60))&&
  Array.isArray(p.archives)&&p.archives.length<=MAX_ARCHIVES&&p.archives.every(validArchive)&&new Set(p.archives.map(a=>a.id)).size===p.archives.length&&
  Array.isArray(p.history)&&p.history.length<=MAX_HISTORY&&p.history.every(validSession)&&new Set(p.history.map(h=>h.id)).size===p.history.length;
}
function validChanges(c,consent) {
 return obj(c)&&Object.keys(c).length>=1&&Object.keys(c).every(k=>PROFILE_CONSENT.includes(k)&&consent[k])&&
  (!Object.hasOwn(c,"progress")||validProgress(c.progress))&&(!Object.hasOwn(c,"name")||c.name===null||text(c.name,60))&&
  (!Object.hasOwn(c,"archive")||validArchive(c.archive))&&
  (!Object.hasOwn(c,"history")||Array.isArray(c.history)&&c.history.length<=MAX_HISTORY&&c.history.every(validSession)&&new Set(c.history.map(h=>h.id)).size===c.history.length);
}
function addImmutable(existing, incoming, max) {
 const map=new Map(existing.map(x=>[x.id,x]));
 for(const item of incoming){const old=map.get(item.id);if(old&&!eq(old,item))return null;map.set(item.id,item);}
 return map.size<=max?[...map.values()].sort((a,b)=>a.id.localeCompare(b.id)):null;
}
function apply(old,changes) {
 const p={...old};
 if(changes.progress)p.progress=mergeProgress(old.progress,changes.progress);
 if(Object.hasOwn(changes,"name"))p.name=changes.name;
 if(changes.archive){p.archives=addImmutable(old.archives,[changes.archive],MAX_ARCHIVES);if(!p.archives)return null;}
 if(changes.history){p.history=addImmutable(old.history,changes.history,MAX_HISTORY);if(!p.history)return null;}
 return validProfile(p)&&enc.encode(JSON.stringify(p)).length<=MAX_BYTES?p:null;
}
async function row(env,uid) {
 const r=await stmt(env,"SELECT rev,blob,prev_blob,last_op,last_hash FROM portable_profile_v3 WHERE uid=?",uid).first();
 if(r){const profile=JSON.parse(r.blob);if(!int(r.rev,2147483646)||r.rev<1||!validProfile(profile))throw new Error("corrupt profile");return {...r,profile};}
 // Existing v2 or recognized legacy XP is metadata only, never wallet authority.
 let progress=emptyProgress();
 if(env.PROGRESS){const old=await readProgress(env,uid);if(old.progress)progress=old.progress;}
 return {rev:0,profile:{progress,name:null,archives:[],history:[]},blob:null};
}
const view=(r,c)=>({progress:r.profile.progress,name:c.name?r.profile.name:null,archives:c.archive?r.profile.archives:[],history:c.history?r.profile.history:[]});
export async function confirmPortableTelegram(request,env,update) {
 if(!enabled(env))return err("disabled",404);
 // Only a verified Telegram webhook may call this; private conversation only.
 if(!env.TELEGRAM_V3_WEBHOOK_SECRET||request.headers.get("x-telegram-bot-api-secret-token")!==env.TELEGRAM_V3_WEBHOOK_SECRET)return err("unauthorized",401);
 const m=update?.message;
 const code=/^\/start login_v3_([A-Za-z0-9_-]{24})$/.exec(typeof m?.text==="string"?m.text.trim():"")?.[1];
 if(!code||m.chat?.type!=="private"||m.from?.is_bot===true||!Number.isSafeInteger(m.from?.id)||m.from.id<=0||m.chat.id!==m.from.id)return err("bad-confirmation",400);
 // When wallet linking is active, only the existing relay's verified private dispatch may confirm.
 if(linkEnabled(env))return err("use-relay",409);
 const uid=await hmac(env.PEPPER,"tg:"+m.from.id);
 return await confirmUid(env,code,uid);
}
async function confirmUid(env,code,uid){
 const result=await stmt(env,"UPDATE login_v3 SET uid=? WHERE code_hash=? AND uid IS NULL AND consumed=0 AND expires>?",uid,await hash(code),now()).run();
 // Repeat confirmation for exactly the same opaque UID is safe, including a lost response.
 if(result.meta.changes===1)return json({ok:true});
 const row=await stmt(env,"SELECT uid,consumed,expires FROM login_v3 WHERE code_hash=?",await hash(code)).first();
 return json({ok:row?.uid===uid&&!row.consumed&&row.expires>now()});
}
export async function portableFetch(request,env) {
 if(!enabled(env))return err("disabled",404);
 const path=new URL(request.url).pathname, method=request.method;
 try {
  if(path==="/internal/v3/verify"&&method==="POST"){
   if(!internalAuthorized(request,env))return err("unauthorized",401);
   const b=await body(request);
   if(!exact(b?.value,["code","uid"])||typeof b.value.code!=="string"||! /^[A-Za-z0-9_-]{24}$/.test(b.value.code)||!uidValid(b.value.uid))return err("bad-confirmation",400);
   return await confirmUid(env,b.value.code,b.value.uid);
  }
  if(path==="/v3/login/start"&&method==="POST"){
   if(!env.BOT_USERNAME||!/^[a-zA-Z0-9_]{5,32}$/.test(env.BOT_USERNAME))return err("unconfigured",503);
   const bucket=await hmac(env.PEPPER,"rate:"+ (request.headers.get("cf-connecting-ip")||"unknown")+":"+Math.floor(now()/3600000));
   const limit=await stmt(env,"INSERT INTO login_rate_v3(bucket,count,expires) VALUES(?,1,?) ON CONFLICT(bucket) DO UPDATE SET count=count+1 WHERE count<10",bucket,now()+7200000).run();
   if(limit.meta.changes!==1)return err("slow-down",429);
   const code=random(18),pollSecret=random(32);
   await stmt(env,"INSERT INTO login_v3(code_hash,poll_hash,expires) VALUES(?,?,?)",await hash(code),await hash(pollSecret),now()+TTL).run();
   return json({code,pollSecret,url:"https://t.me/"+env.BOT_USERNAME+"?start=login_v3_"+code,expiresIn:TTL/1000,pollAfter:5});
  }
  if(path==="/v3/login/poll"&&method==="POST"){
   const b=await body(request), secret=tokenFrom(request);
   if(!secret||!exact(b?.value,["code"])||!id(b.value.code,24)||b.value.code.length!==24)return err("bad-login",400);
   const codeHash=await hash(b.value.code),pollHash=await hash(secret),at=now();
   const l=await stmt(env,"SELECT uid, consumed, expires FROM login_v3 WHERE code_hash=? AND poll_hash=?",codeHash,pollHash).first();
   if(!l||l.expires<=at||l.consumed)return err("expired",410);
   if(!l.uid)return json({status:"pending"},202);
   const token=random(32),tokenHash=await hash(token);
   // Atomic D1 batch: exactly one poll can create a bearer; loser cannot consume newer state.
   const results=await db(env).batch([
    stmt(env,"INSERT INTO session_v3(token_hash,uid,expires,consent) SELECT ?,uid,?,'{}' FROM login_v3 WHERE code_hash=? AND poll_hash=? AND uid IS NOT NULL AND consumed=0 AND expires>?",tokenHash,at+SESSION_TTL,codeHash,pollHash,at),
    stmt(env,"UPDATE login_v3 SET consumed=1 WHERE code_hash=? AND poll_hash=? AND consumed=0 AND EXISTS(SELECT 1 FROM session_v3 WHERE token_hash=?)",codeHash,pollHash,tokenHash)
   ]);
   if(results[0].meta.changes!==1||results[1].meta.changes!==1)return err("expired",410);
   return json({status:"ok",token,accountId:l.uid});
  }
  const a=await auth(request,env);if(!a)return err("unauthorized",401);
  if(path==="/v3/status"&&method==="GET")return json({schema:3,accountId:a.uid,consent:a.consent,walletStatus:"unavailable"});
  if(path==="/v3/consent"&&method==="PUT"){
   const b=await body(request);if(!validConsent(b?.value))return err("bad-consent",400);
   const canonical=normalizeConsent(b.value);
   const result=await stmt(env,"UPDATE session_v3 SET consent=? WHERE token_hash=? AND expires>?",JSON.stringify(canonical),a.hash,now()).run();
   return result.meta.changes===1?json({ok:true}):err("unauthorized",401);
  }
  if(path==="/v3/wallet/look"&&(method==="GET"||method==="PUT"))return await accountLook(request,env,a);
  if(path==="/v3/wallet"&&(method==="GET"||method==="POST")){
   if(!linkEnabled(env))return err("disabled",404);
   if(!a.consent.wallet)return err("consent-required",403);
   let purchase;
   if(method==="POST"){
    const b=await body(request);purchase=b?.value;
    if(!exact(purchase,["item","requestId","expectedPrice","catalogVersion"])||!walletItem(purchase.item)||
       !walletId(purchase.requestId)||!int(purchase.expectedPrice,10000000)||purchase.expectedPrice===0||!walletVersion(purchase.catalogVersion))return err("bad-purchase",400);
   }
   const current=await auth(request,env);
   if(!current||!current.consent.wallet||current.uid!==a.uid)return err("consent-changed",403);
   return await proxyWallet(env,a.uid,method==="POST"?"buy":"read",purchase);
  }
  if(path==="/v3/profile/revision"&&method==="GET"){
   const r=await stmt(env,"SELECT rev FROM portable_profile_v3 WHERE uid=?",a.uid).first();
   return json({accountId:a.uid,rev:r?.rev??0});
  }
  if(path==="/v3/profile"&&method==="DELETE"){
   const b=await body(request);
   if(!exact(b?.value,["schema","rev","confirm"])||b.value.schema!==3||!int(b.value.rev,2147483646)||b.value.confirm!=="delete-portable-profile")return err("bad-delete",400);
   // Do not resurrect an independently stored legacy profile after deletion.
   if(env.PROGRESS)return err("legacy-review-required",409);
   const rev=b.value.rev, op=random(18);
   const guard="EXISTS(SELECT 1 FROM portable_delete_v3 WHERE op=? AND uid=?)";
   const results=await db(env).batch([
    stmt(env,"INSERT INTO portable_delete_v3(op,uid) SELECT ?,? WHERE EXISTS(SELECT 1 FROM session_v3 WHERE token_hash=? AND uid=? AND expires>?) AND (EXISTS(SELECT 1 FROM portable_profile_v3 WHERE uid=? AND rev=?) OR (?=0 AND NOT EXISTS(SELECT 1 FROM portable_profile_v3 WHERE uid=?)))",op,a.uid,a.hash,a.uid,now(),a.uid,rev,rev,a.uid),
    stmt(env,"DELETE FROM portable_profile_v3 WHERE uid=? AND "+guard,a.uid,op,a.uid),
    stmt(env,"DELETE FROM portable_look_v3 WHERE uid=? AND "+guard,a.uid,op,a.uid),
    stmt(env,"DELETE FROM login_v3 WHERE uid=? AND "+guard,a.uid,op,a.uid),
    stmt(env,"DELETE FROM session_v3 WHERE uid=? AND "+guard,a.uid,op,a.uid),
    stmt(env,"DELETE FROM portable_delete_v3 WHERE op=? AND uid=?",op,a.uid)
   ]);
   return results[0].meta.changes===1?json({ok:true,walletUnchanged:true}):err("conflict",409);
  }
  if(path==="/v3/logout"&&method==="POST"){await stmt(env,"DELETE FROM session_v3 WHERE token_hash=?",a.hash).run();return json({ok:true});}
  if(path==="/v3/profile"&&(method==="GET"||method==="PUT")){
   if(!a.consent.progress)return err("consent-required",403);
   if(method==="GET"){
    const r=await row(env,a.uid);
    const current=await auth(request,env);
    if(!current||!eq(current.consent,a.consent))return err("consent-changed",403);
    return json({schema:3,accountId:a.uid,rev:r.rev,profile:view(r,a.consent),walletStatus:"unavailable"});
   }
   const b=await body(request);
   if(!exact(b?.value,["schema","rev","opId","changes"])||b.value.schema!==3||!int(b.value.rev,2147483645)||!id(b.value.opId,64)||!validChanges(b.value.changes,a.consent))return err("bad-profile",400);
   const input=b.value,r=await row(env,a.uid),digest=await hash(b.raw);
   if(r.last_op===input.opId)return r.last_hash===digest?json({rev:r.rev,replayed:true}):err("operation-conflict",409);
   if(r.rev!==input.rev)return err("conflict",409);
   const next=apply(r.profile,input.changes);if(!next)return err("archive-or-history-conflict-or-limit",409);
   if(eq(next,r.profile))return json({rev:r.rev,unchanged:true});
   const blob=JSON.stringify(next),rev=r.rev+1;
   // Recheck current session consent/expiry at the atomic write. No stale/revoked session can write.
   const sessionCheck="EXISTS(SELECT 1 FROM session_v3 WHERE token_hash=? AND uid=? AND consent=? AND expires>?)";
   const consentRaw=a.consentRaw;
   const result=r.rev===0?
    await stmt(env,"INSERT INTO portable_profile_v3(uid,rev,blob,prev_blob,last_op,last_hash) SELECT ?,?,?,?,?,? WHERE "+sessionCheck+" ON CONFLICT(uid) DO NOTHING",a.uid,rev,blob,JSON.stringify(r.profile),input.opId,digest,a.hash,a.uid,consentRaw,now()).run():
    await stmt(env,"UPDATE portable_profile_v3 SET rev=?,blob=?,prev_blob=?,last_op=?,last_hash=? WHERE uid=? AND rev=? AND "+sessionCheck,rev,blob,r.blob,input.opId,digest,a.uid,r.rev,a.hash,a.uid,consentRaw,now()).run();
   return result.meta.changes===1?json({rev}):err("conflict",409);
  }
  return err("not-found",404);
 }catch{return err("portable-unavailable",503);} // storage corruption/quota fails closed, no empty overwrite
}

// Explicit staging cron only; deletes expired short-lived tokens/codes, not saved profiles.
export async function cleanupPortable(env) {
 if(!enabled(env))return;
 const at=now();
 await db(env).batch([
  stmt(env,"DELETE FROM login_v3 WHERE code_hash IN(SELECT code_hash FROM login_v3 WHERE expires<=? LIMIT 5000)",at),
  stmt(env,"DELETE FROM session_v3 WHERE token_hash IN(SELECT token_hash FROM session_v3 WHERE expires<=? LIMIT 5000)",at),
  stmt(env,"DELETE FROM login_rate_v3 WHERE bucket IN(SELECT bucket FROM login_rate_v3 WHERE expires<=? LIMIT 5000)",at)
 ]);
}
