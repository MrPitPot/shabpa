import http from "node:http";
import {DatabaseSync} from "node:sqlite";
import {readFileSync} from "node:fs";
import worker from "../worker.js";
const sqlite=new DatabaseSync(":memory:");
sqlite.exec(readFileSync(new URL("../install-metrics-schema.sql",import.meta.url),"utf8"));
const db={prepare(sql){return{bind(...args){const stmt=sqlite.prepare(sql);const params=Object.fromEntries(args.map((v,i)=>[String(i+1),v]));return{async run(){const r=stmt.run(params);return{success:true,meta:{changes:r.changes}}},async first(){return stmt.get(params)}}}}}};
const env={INSTALL_METRICS:db,INSTALL_METRICS_ENABLED:"1",ADMIN_KEY:"synthetic-owner-test-key"};
const server=http.createServer(async(req,res)=>{
 try {
 const chunks=[];for await(const c of req)chunks.push(c);
 const body=chunks.length?Buffer.concat(chunks):undefined;
 const request=new Request("http://127.0.0.1"+req.url,{method:req.method,headers:req.headers,body});
 const response=await worker.fetch(request,env);
 res.writeHead(response.status,Object.fromEntries(response.headers));
 res.end(Buffer.from(await response.arrayBuffer()));
 }catch{res.writeHead(500);res.end();}
});
server.listen(0,"127.0.0.1",()=>console.log(server.address().port));
