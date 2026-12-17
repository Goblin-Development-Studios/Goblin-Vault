import test from "node:test";
import assert from "node:assert/strict";
import { generateKeyPairSync, randomUUID, sign } from "node:crypto";
import { hash } from "./community.js";
import { authorize, betaConfig, checkAccess, canDeliver, nextUsage, burstGuard } from "./protection.js";

const now = Date.now();
const env = {
  GV_BETA_UID_HASHES: Array.from({length:7},(_,i) => hash("user"+i)).join(","),
  GV_ANDROID_APP_ID:"android", GV_DESKTOP_APP_ID:"desktop"
};
const config = betaConfig(env);
const user = async uid => ({uid, email_verified:true});
const app = async appId => ({appId});
function request(op="identity", uid="user1", token="android", fields={}) {
  const body = { op, ...fields };
  const headers = {Authorization:uid && "Bearer "+uid, "X-Firebase-AppCheck":token};
  return {body,headers,get:k=>headers[k],rawBody:Buffer.from(JSON.stringify(body))};
}
const auth = req => authorize(req,config,user,app,now);

test("sharing and push accept up to 30 explicitly approved testers",async () => {
  const roster = n => Array.from({length:n},(_,i) => hash("user"+i)).join(",");
  for (const n of [1,7,8,29,30]) {
    const beta = betaConfig({...env,GV_BETA_UID_HASHES:roster(n)});
    assert.equal(beta.members.size,n);
    const approved = "user"+(n-1);
    const next = "user"+n;
    const device = uid => ({member:hash(uid),platform:"android",categories:["updates"]});
    const member = await authorize(request("pull",approved),beta,user,app,now);
    assert.equal(member.member,hash(approved));
    assert.ok(canDeliver({enabled:true},beta,device(approved),"updates"));
    assert.ok(!canDeliver({enabled:true},beta,device(next),"updates"));
    await assert.rejects(authorize(request("pull",next),beta,user,app,now),{code:"beta"});
  }
  for (const ids of [roster(31),roster(7)+","+hash("user1"),roster(7)+",",roster(7)+",bad"]) {
    const beta = betaConfig({...env,GV_BETA_UID_HASHES:ids});
    assert.equal(beta.members.size,0);
    await assert.rejects(authorize(request(),beta,user,app,now),{code:"paused"});
    assert.ok(!canDeliver({enabled:true},beta,{member:hash("user1"),platform:"android",categories:["updates"]},"updates"));
  }
});

test("allowlist fails closed and sign-in alone never grants access",async () => {
  for (const ids of ["", "x", Array(7).fill(hash("user1")).join(",")])
    assert.equal(betaConfig({...env,GV_BETA_UID_HASHES:ids}).members.size,0);
  await assert.rejects(auth(request("identity","")), {code:"unauthenticated"});
  await assert.rejects(auth(request("identity","unknown")), {code:"beta"});
  await assert.rejects(authorize(request(),config,async()=>({uid:"user1",email_verified:false}),app,now),{code:"beta"});
  await assert.rejects(authorize(request(),config,user,async()=>{throw Error("invalid")},now),{code:"appCheck"});
  for (const token of ["", "wrong-app", "desktop"])
    await assert.rejects(auth(request("pull","user1",token)), {code:"appCheck"});
  await assert.rejects(auth(request("device","user1","android",{platform:"windows"})),{code:"invalid"});
  const access=await auth(request());
  assert.equal(access.member,hash("user1"));
  for (const policy of [undefined,{}, {enabled:false},{enabled:"true"}])
    assert.throws(()=>checkAccess(policy,access),{code:"paused"});
  assert.throws(()=>checkAccess({enabled:true,blocked:[access.member]},access),{code:"beta"});
  checkAccess({enabled:true},access);
});

test("PC approval binds user, key and request, including token issuance",async () => {
  const keys = generateKeyPairSync("ec",{namedCurve:"prime256v1"});
  const key = keys.publicKey.export({format:"der",type:"spki"}).toString("base64");
  const device = hash("user1\n"+key);
  for(const op of ["attest","pull"]) {
    const req=request(op,"user1",op==="attest"?"":"desktop");
    const nonce=randomUUID().replaceAll("-","");
    const data=Buffer.from(["gv1","user1",now,nonce,hash(req.rawBody)].join("\n"));
    const signature=sign("sha256",data,{key:keys.privateKey,dsaEncoding:"ieee-p1363"});
    req.headers["X-GV-Proof"]=[key,now,nonce,signature.toString("base64")].join(".");
    const access=await auth(req);
    assert.throws(()=>checkAccess({enabled:true},access),{code:"unregistered"});
    assert.throws(()=>checkAccess({enabled:true,windows:device},access),{code:"unregistered"});
    checkAccess({enabled:true,windows:[device]},access);
    const usage=nextUsage(null,req.body,access.proof,now);
    assert.throws(()=>nextUsage(usage,req.body,access.proof,now+1),{code:"replay"});
    await assert.rejects(authorize(req,config,user,app,now+91000),{code:"appCheck"});
    req.headers.Authorization="Bearer user2";
    await assert.rejects(auth(req),{code:"appCheck"});
    req.headers.Authorization="Bearer user1";
    req.rawBody=Buffer.from("changed");
    await assert.rejects(auth(req),{code:"appCheck"});
  }
});

test("alerts respect the switch, frozen roster, category and PC revocation",()=>{
  const member=hash("user1"), approval=hash("pc");
  const policy={enabled:true,windows:[approval],blocked:[]};
  const pc={platform:"windows",categories:["updates"],member,approval};
  assert.ok(canDeliver(policy,config,pc,"updates"));
  assert.ok(!canDeliver(policy,config,pc,"activity"));
  assert.ok(!canDeliver(policy,config,{...pc,member:hash("future user")},"updates"));
  for(const change of [{enabled:false},{windows:[]},{windows:approval},{blocked:[member]},{blocked:null}])
    assert.ok(!canDeliver({...policy,...change},config,pc,"updates"));
  const phone={platform:"android",categories:["invites"],member};
  assert.ok(canDeliver({enabled:true},config,phone,"invites"));
  assert.ok(!canDeliver({enabled:true,blocked:[member]},config,phone,"invites"));
});

test("burst and weighted account quotas roll over independently",()=>{
  const allowed=burstGuard();
  for(let i=0;i<360;i++) assert.equal(allowed(0),true);
  assert.equal(allowed(0),false);
  assert.equal(allowed(60000),true);
  let usage=null;
  for(let i=0;i<50;i++) usage=nextUsage(usage,{op:"pull"},null,0);
  assert.throws(()=>nextUsage(usage,{op:"lookup"},null,0),{code:"rate"});
  usage=nextUsage(usage,{op:"read",ids:Array(200)},null,60000);
  assert.equal(usage.calls,1);
  assert.equal(usage.units,250);
  assert.throws(()=>nextUsage({...usage,units:1790},{op:"invite"},null,60000),{code:"rate"});
  assert.equal(nextUsage(usage,{op:"pull"},null,86400000).units,1);
});
