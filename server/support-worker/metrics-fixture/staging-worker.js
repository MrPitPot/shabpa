// Dedicated staging only: never bind live KV, accounts, or real users.
import { installationReport, installationSummary, expireInstallations } from "../install-metrics.js";
const noStore=(status)=>new Response(null,{status,headers:{"cache-control":"no-store"}});
function owner(request,env) {
 const a=request.headers.get("x-admin-key")||"", b=env.ADMIN_KEY||"";
 if(b.length<24||a.length!==b.length)return false;
 let diff=0;for(let i=0;i<b.length;i++)diff|=a.charCodeAt(i)^b.charCodeAt(i);return diff===0;
}
export default {
  async fetch(request,env) {
    const path=new URL(request.url).pathname;
    if(path==="/install-metrics/v1/report"||path==="/install-metrics/v1/revoke")
      return installationReport(request,env,path.endsWith("/revoke"));
    if(path==="/admin/install-metrics"&&request.method==="GET"){
      if(!owner(request,env))return noStore(403);
      return installationSummary(env);
    }
    return noStore(404);
  },
  scheduled(event,env,ctx){ctx.waitUntil(expireInstallations(env,event.scheduledTime));}
};
