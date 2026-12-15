import test from "node:test";
import assert from "node:assert/strict";
import { generateKeyPairSync } from "node:crypto";
import { command, validChannel } from "./community.js";

const keys = ["alice","bob","eve"].map(uid => {
  const rsa = generateKeyPairSync("rsa", {modulusLength:3072});
  return [uid,rsa.publicKey.export({type:"spki",format:"der"}).toString("base64")];
});
const room = "1".repeat(32), box = "ciphertext".repeat(10);
async function vault() {
  const docs = new Map();
  const send = async (uid,op,values = {}) => {
    const pending = [];
    const read = path => {
      assert.equal(pending.length,0,"Firestore needs reads before writes");
      return docs.get(path);
    };
    const response = await command({
      get:read, set:(path,val) => pending.push(() => docs.set(path,val)),
      del:path => pending.push(() => docs.delete(path)),
      list:(prefix,count) => [...docs.keys()].filter(k => k.startsWith(prefix + "/") && !k.slice(prefix.length+1).includes("/"))
        .map(read).sort((a,b) => b.at-a.at).slice(0,count)
    },uid,{op,...values});
    pending.forEach(f => f());
    return response;
  };
  const [a,b,c] = await Promise.all(keys.map(([uid,publicKey]) => send(uid,"identity",{publicKey,secret:box})));
  const invite = {room, to:b.code, base:box, edits:box, ownerKey:"A".repeat(512),guestKey:"B".repeat(512), version:0};
  return {a,b,c,docs,send,invite};
}

test("no access before acceptance, both edit, unrelated users never gain access",async () => {
  const {a,b,send,invite} = await vault();
  assert.equal((await send("alice","identity")).code,a.code);
  await assert.rejects(send("nobody","pull"),{code:"locked"});
  await assert.rejects(send("bob","invite",invite),{code:"invalid"});
  await assert.rejects(send("alice","invite",{...invite,to:"0".repeat(32)}),{code:"missing"});
  assert.equal((await send("alice","lookup",{to:b.code})).publicKey,keys[1][1]);
  await send("alice","invite",invite);
  const pending = await send("bob","pull");
  assert.deepEqual(await send("bob","pull",{stamp:pending.stamp}),{unchanged:true});
  assert.equal(pending.rooms[0].wrapped,null);
  assert.equal(pending.messages[0].category,"invites");
  assert.ok(!JSON.stringify(pending).includes("alice"));
  const answer = {room,invite:pending.messages[0].id,accept:true};
  await assert.rejects(send("bob","fetch",{room,version:1}),{code:"denied"});
  await assert.rejects(send("bob","edit",{room,version:1,box}),{code:"denied"});
  await assert.rejects(send("alice","answer",answer),{code:"denied"});
  await assert.rejects(send("eve","answer",answer),{code:"denied"});
  await send("bob","answer",answer);
  assert.notEqual((await send("bob","pull",{stamp:pending.stamp})).stamp,pending.stamp);
  assert.equal((await send("bob","pull")).rooms[0].wrapped,invite.guestKey);
  await assert.rejects(send("bob","project",{room,version:2,box}),{code:"denied"});
  await send("bob","edit",{room,version:2,box:box+"x"});
  await assert.rejects(send("alice","edit",{room,version:2,box}),{code:"conflict"});
  assert.equal((await send("alice","fetch",{room,version:3})).edits,box+"x");
  await send("alice","edit",{room,version:3,box});
  await assert.rejects(send("eve","fetch",{room,version:4}),{code:"denied"});
  await send("alice","remove",answer);
  assert.equal((await send("bob","pull")).rooms.length,0);
  await assert.rejects(send("bob","fetch",{room,version:5}),{code:"denied"});
  await assert.rejects(send("bob","edit",{room,version:5,box}),{code:"denied"});
  await send("alice","invite",{...invite,version:5});
  await assert.rejects(send("bob","answer",answer),{code:"conflict"});
});

test("declining and cancelling revoke pending access and leave a usable inbox",async () => {
  const {send,invite} = await vault();
  await send("alice","invite",invite);
  const link = (await send("bob","pull")).rooms[0];
  await send("bob","answer",{room,invite:link.invite,accept:false});
  assert.equal((await send("bob","pull")).rooms.length,0);
  assert.equal((await send("alice","pull")).messages[0].kind,"declined");
  await send("alice","invite",{...invite,version:2});
  const again = (await send("alice","pull")).rooms[0];
  await send("alice","remove",{room,invite:again.invite});
  await assert.rejects(send("bob","answer",{room,invite:again.invite,accept:true}),{code:"denied"});
});

test("push categories, per-user read state, image posts and mark all are independent",async () => {
  const {docs,send,invite} = await vault();
  const id="2".repeat(32), installation="3".repeat(32);
  const device={installation,platform:"android",token:"a".repeat(60),categories:["activity","updates"]};
  await send("bob","device",device);
  assert.deepEqual(docs.get("gvDevices/"+installation).categories,device.categories);
  await assert.rejects(send("bob","device",{...device,categories:["all"]}),{code:"invalid"});
  await send("alice","invite",invite);
  docs.set("gvNews/"+id,{id,category:"updates",kind:"update",at:1,pictures:1});
  docs.set("gvNews/"+id+"/content/pictures",{images:["img"]});
  assert.equal((await send("bob","post",{id})).images[0],"img");
  const inbox = async user => (await send(user,"pull")).messages.filter(m => !m.read).map(m => m.id);
  assert.equal((await inbox("bob")).length,2);
  await send("bob","read",{ids:[id]});
  assert.equal((await inbox("bob")).length,1);
  assert.deepEqual(await inbox("alice"),[id]);
  await send("bob","read",{ids:await inbox("bob")});
  assert.deepEqual(await inbox("bob"),[]);
  await send("bob","device",{...device,categories:[]});
  assert.equal(docs.has("gvDevices/"+installation),false);
  await assert.rejects(send("bob","publish",{room}),{code:"denied"});
  assert.equal(validChannel("https://db5.notify.windows.com/w/?token=abc"),true);
  assert.equal(validChannel("https://db5.notify.windows.com.example.com/foo"),false);
});
