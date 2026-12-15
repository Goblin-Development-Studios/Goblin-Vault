// Run from the repository root via Start.ps1. Every invocation owns its
// emulators, two test processes, random account IDs and disposable test folder.
const fs = require("node:fs");
const path = require("node:path");
const net = require("node:net");
const { spawn } = require("node:child_process");
const { randomBytes, randomUUID } = require("node:crypto");
const { createRequire } = require("node:module");
const { setTimeout: sleep } = require("node:timers/promises");
const { once } = require("node:events");
const assert = require("node:assert/strict");
const host = "127.0.0.1", projectId = "demo-goblin-vault";
const dir = process.env.GV_PAIR_RUN;
const check = process.env.GV_PAIR_MODE === "check";
const lib = createRequire(path.resolve("firebase/functions/index.js"));
const { AuthEmulator } = require("../../artifacts/firebase-tools/node_modules/firebase-tools/lib/emulator/auth");
const { getServer } = require("../../firebase/functions/node_modules/@google-cloud/functions-framework/build/src/server");
const { parseOptions } = require("../../firebase/functions/node_modules/@google-cloud/functions-framework/build/src/options");
const file = name => path.join(dir,name);
const marker = name => fs.existsSync(file(name));
const children = new Set();
let auth, server, stopping = false;

function start(program,args,options) {
  const child = spawn(program,args,{stdio:"ignore",shell:false,windowsHide:true,...options});
  children.add(child);
  child.once("exit",()=>children.delete(child));
  child.once("error",fail);
  return child;
}
async function stop(code) {
  if (stopping) return;
  stopping = true;
  for (const child of children) child.kill();
  server?.close();
  if (auth) await auth.stop().catch(()=>{});
  process.exit(code);
}
function fail(e) {
  console.error(e.message);
  fs.writeFileSync(file("failed"),e.message);
  void stop(1);
}
process.once("SIGINT",()=>stop(0));
process.once("SIGTERM",()=>stop(0));

async function freePort() {
  const s = net.createServer().listen(0,host);
  await once(s,"listening");
  const port = s.address().port;
  await new Promise(resolve=>s.close(resolve));
  return port;
}
async function until(test,what) {
  const end = Date.now()+65000;
  while (!await test()) {
    if (Date.now()>end) throw Error("Timeout waiting for "+what);
    for(const name of ["Alice","Bob"]) if(marker(name+".error")) throw Error("See "+name+".error");
    await sleep(200);
  }
}

async function main() {
  const fsPort = await freePort();
  const authPort = await freePort();
  Object.assign(process.env,{
    GCLOUD_PROJECT:projectId, GOOGLE_CLOUD_PROJECT:projectId,
    FIREBASE_CONFIG:JSON.stringify({projectId}),
    FIREBASE_AUTH_EMULATOR_HOST:host+":"+authPort,
    FIRESTORE_EMULATOR_HOST:host+":"+fsPort,
    GV_DESKTOP_APP_ID:"desktop-test", GV_ANDROID_APP_ID:"android-test"
  });
  delete process.env.GOOGLE_APPLICATION_CREDENTIALS;
  const firestore = start(process.env.GV_PAIR_JAVA,["-jar",process.env.GV_PAIR_JAR,
    "--host",host,"--port",String(fsPort),"--project_id",projectId,
    "--rules","firebase/community.firestore.rules","--single_project_mode","true"]);
  await until(async()=>{
    if (firestore.exitCode!==null) throw Error("Firestore emulator stopped");
    try { return (await fetch("http://"+host+":"+fsPort+"/")).ok; } catch { return false; }
  },"local Firestore");
  auth = new AuthEmulator({projectId,host,port:authPort});
  await auth.start();
  const { initializeApp } = lib("firebase-admin/app");
  const { getAuth } = lib("firebase-admin/auth");
  const { getFirestore } = lib("firebase-admin/firestore");
  const { getAppCheck } = lib("firebase-admin/app-check");
  const { hash } = await import("../../firebase/functions/community.js");
  const local = initializeApp({projectId},"test-pair");
  const users = [];
  for(const name of ["Alice","Bob"]) {
    const email = name.toLowerCase()+"@example.invalid", password = randomUUID();
    const {uid} = await getAuth(local).createUser({email,password,emailVerified:true});
    const r = await fetch("http://"+host+":"+authPort+"/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=local-test",{
      method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify({email,password,returnSecureToken:true})
    });
    assert.equal(r.status,200);
    const {idToken} = await r.json();
    assert(idToken);
    users.push({name,uid,idToken});
  }
  process.env.GV_BETA_UID_HASHES = [...users.map(u=>hash(u.uid)),...Array.from({length:5},()=>hash(randomUUID()))].join(",");
  const { community } = await import("../../firebase/functions/index.js");

  // Firebase has no local App Check token issuer. Substitute just that service
  // in this process. The handler still checks the actual signed desktop proof.
  const issued = new Map();
  getAppCheck().createToken = async (appId,{ttlMillis})=>{
    assert.equal(appId,"desktop-test");
    const token = randomBytes(32).toString("hex");
    issued.set(token,Date.now()+ttlMillis);
    return {token};
  };
  getAppCheck().verifyToken = async token=>{
    assert(issued.get(token)>Date.now());
    return {appId:"desktop-test"};
  };
  server = getServer(community,parseOptions());
  await new Promise(resolve=>server.listen(0,host,resolve));
  const apps = users.map(({name,uid,idToken})=>start(process.env.GV_PAIR_EXE,[],{
    windowsHide:check,cwd:path.dirname(process.env.GV_PAIR_EXE),
    env:{...process.env,GV_PAIR_USER:name,GV_PAIR_UID:uid,GV_PAIR_TOKEN:idToken,GV_PAIR_PORT:String(server.address().port)}
  }));
  fs.writeFileSync(file("processes.json"),JSON.stringify(apps.map(a=>a.pid)));
  const both = key=>users.every(u=>marker(u.name+"."+key));
  await until(()=>both("pc"),"two local device signatures");
  const windows = users.map(u=>fs.readFileSync(file(u.name+".pc"),"utf8"));
  assert(windows.every(h=>/^[a-f0-9]{64}$/.test(h)) && windows[0]!==windows[1]);
  // The demo inbox has a picture announcement alongside the real test invitation.
  const { thumbnailFor } = await import("../../firebase/functions/thumbnail.js");
  const picture = await lib("sharp")("Goblin Vault/Resources/Images/goblin_vault_logo.png")
    .resize(360,360).flatten({background:"#183A2E"}).jpeg().toBuffer();
  const post = getFirestore(local).doc("gvNews/"+hash("desktop-example").slice(0,32));
  await post.set({id:post.id,kind:"update",category:"updates",at:Date.now()-3600000,
    title:"Meet your shared account",body:"Try managing a household account together.\n\nAccept the invitation, add an entry, then check the other window to see the balance change.",
    pictures:1,thumbnail:await thumbnailFor(picture)});
  await post.collection("content").doc("pictures").set({images:[picture.toString("base64")]});
  await getFirestore(local).doc("gvControl/sharing").set({enabled:true,blocked:[],windows});
  fs.writeFileSync(file("approved"),"ok");
  await until(()=>both(check ? "passed" : "ready"),"two desktop sessions");
  const ids = users.map(u=>fs.readFileSync(file(u.name+".id"),"utf8"));
  assert(ids[0]!==ids[1]);
  if (check) {
    const desktop = process.env.GV_PAIR_DESKTOP_ALERT === "1";
    if (desktop) assert(marker("Bob.desktop-alert"),"Desktop notification check did not run");
    fs.writeFileSync(file("passed"),"PASS inbox, decline, accept, offline recovery, CHF 930, concurrent edits, retry, delete and revoke across two Windows processes" +
      (desktop ? "\nPASS Windows notification, click routing, privacy, no replay and muted invitation" : ""));
  } else {
    fs.writeFileSync(file("ready"),"Two local test windows are ready");
    while(apps.some(app=>app.exitCode===null && !app.signalCode)) await sleep(1000);
  }
  await stop(0);
}
main().catch(fail);
