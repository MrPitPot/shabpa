// Optional installation statistics. Deliberately independent of ticket KV,
// Telegram, account IDs and any device fingerprint. Never log request contents.
// Each client generates a secret on opt-in, sent only over HTTPS. D1 stores
// its SHA-256 digest, app version and server UTC day; no IP or personal data.
const json = (data, status = 200) => new Response(JSON.stringify(data), {
  status, headers: { "content-type":"application/json; charset=utf-8","cache-control":"no-store" }
});
const enabled = env => env.INSTALL_METRICS_ENABLED === "1" && !!env.INSTALL_METRICS;
const validToken = t => typeof t === "string" && /^[0-9a-f]{64}$/.test(t);
const validVersion = v => typeof v === "string" && /^\d{1,5}\.\d{1,5}\.\d{1,5}$/.test(v);
const date = ms => new Date(ms).toISOString().slice(0,10);
const DAY = 86400000;
async function digest(token) {
  const raw = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(token));
  return Array.from(new Uint8Array(raw), x=>x.toString(16).padStart(2,"0")).join("");
}
async function boundedJson(request) {
  if (request.headers.get("content-type")?.split(";")[0].trim().toLowerCase() !== "application/json") return null;
  const size=request.headers.get("content-length");
  if (size !== null && (!/^\d+$/.test(size) || Number(size)>512)) return null;
  if (!request.body) return null;
  const read=request.body.getReader(), buffer=new Uint8Array(512);
  let length=0;
  try {
    for (;;) {
      const {value,done}=await read.read();
      if(done)break;
      if(length+value.byteLength>buffer.byteLength){await read.cancel();return null;}
      buffer.set(value,length);length+=value.byteLength;
    }
    const value=JSON.parse(new TextDecoder("utf-8",{fatal:true}).decode(buffer.subarray(0,length)));
    return value && typeof value==="object" && !Array.isArray(value) ? value:null;
  }catch{return null;}
  finally{read.releaseLock();}
}

export async function installationReport(request,env,revoke,now=Date.now()) {
  if (!env.INSTALL_METRICS || (!revoke && !enabled(env))) return json({error:"metrics-unavailable"},503);
  if(request.method!=="POST")return json({error:"method-not-allowed"},405);
  const input=await boundedJson(request);
  if(!input || !validToken(input.token) || Object.keys(input).some(k=>k!=="token" && (revoke || k!=="version"))
    || (revoke ? Object.keys(input).length!==1 : !validVersion(input.version) || Object.keys(input).length!==2))
    return json({error:"invalid-report"},400);
  const hash=await digest(input.token), day=date(now), db=env.INSTALL_METRICS;
  try{
    let result;
    if(revoke){
      // A short-lived digest-only tombstone prevents a delayed pre-opt-out
      // report from resurrecting a deleted installation. It counts as zero.
      result=await db.prepare(`INSERT INTO install_metrics(token_hash,version,last_seen_day,revoked_day)
        VALUES(?1,NULL,NULL,?2) ON CONFLICT(token_hash) DO UPDATE SET version=NULL,last_seen_day=NULL,revoked_day=?2
        WHERE revoked_day IS NULL`).bind(hash,day).run();
    }else{
      result=await db.prepare(`INSERT INTO install_metrics(token_hash,version,last_seen_day,revoked_day)
        VALUES(?1,?2,?3,NULL) ON CONFLICT(token_hash) DO UPDATE SET version=?2,last_seen_day=?3
        WHERE revoked_day IS NULL AND last_seen_day<?3`).bind(hash,input.version,day).run();
    }
    if(!result?.success)return json({error:"metrics-unavailable"},503);
    return json({ok:true});
  }catch{return json({error:"metrics-unavailable"},503);}
}

// Only reachable via support worker's already verified /admin/ authentication.
// No row IDs, versions by individual, or personal data are returned.
export async function installationSummary(env,now=Date.now()) {
  if (!enabled(env)) return json({error:"metrics-unavailable"},503);
  try{
    const activeCutoff=date(now-29*DAY), retainedCutoff=date(now-89*DAY);
    const row=await env.INSTALL_METRICS.prepare(`SELECT COUNT(*) AS participating,
      COALESCE(SUM(CASE WHEN last_seen_day>=?1 THEN 1 ELSE 0 END),0) AS active30
      FROM install_metrics WHERE revoked_day IS NULL AND last_seen_day>=?2`).bind(activeCutoff,retainedCutoff).first();
    return json({participating:Number(row.participating),active30:Number(row.active30),asOf:date(now)});
  }catch{return json({error:"metrics-unavailable"},503);}
}

// Schedule daily UTC after deployment. Reports inactive for 90 days disappear;
// non-counting deletion tombstones are kept at most 30 days.
export async function expireInstallations(env,now=Date.now()) {
  if(!env.INSTALL_METRICS)return;
  await env.INSTALL_METRICS.prepare(`DELETE FROM install_metrics
    WHERE (revoked_day IS NULL AND last_seen_day<?1) OR (revoked_day IS NOT NULL AND revoked_day<?2)`)
    .bind(date(now-89*DAY),date(now-29*DAY)).run();
}
