import test from "node:test";
import assert from "node:assert/strict";
import { generateKeyPairSync, randomUUID } from "node:crypto";
import { initializeApp, deleteApp } from "firebase-admin/app";
import { getFirestore } from "firebase-admin/firestore";
import { runCommand } from "./firestore.js";
import { hash } from "./community.js";
import { controlPath } from "./protection.js";

const host = process.env.FIRESTORE_EMULATOR_HOST;
const projectId = "demo-goblin-vault";

test("Firestore enforces invite, concurrent edits and revocation on the shared ledger",
  { skip: !host && "Requires the local Firestore emulator" }, async t => {
    assert.match(host, /^(127\.0\.0\.1|localhost):\d+$/);
    const app = initializeApp({ projectId }, randomUUID());
    const db = getFirestore(app);
    t.after(() => deleteApp(app));
    const user = () => {
      const uid = randomUUID();
      return (op, fields = {}) => runCommand(db, { uid, member:hash(uid) }, { op, ...fields });
    };
    const owner = user(), guest = user(), other = user();
    const control = db.doc(controlPath);
    await assert.rejects(owner("identity"),{code:"paused"});
    await control.set({enabled:true});
    const box = "synthetic encrypted payload";
    const register = send => send("identity", {
      publicKey: generateKeyPairSync("rsa", { modulusLength: 3072 })
        .publicKey.export({ type: "spki", format: "der" }).toString("base64"),
      secret: box
    });
    const [, recipient] = await Promise.all([owner, guest, other].map(register));
    const room = randomUUID().replaceAll("-", "");
    await owner("invite", { room, to: recipient.code, base: box, edits: box,
      ownerKey: "A".repeat(512), guestKey: "B".repeat(512) });
    await control.update({enabled:false});
    await assert.rejects(guest("pull"),{code:"paused"});
    await assert.rejects(owner("edit",{room,version:1,box}),{code:"paused"});
    await control.update({enabled:true});
    const pending = await guest("pull");
    assert.equal(pending.rooms[0].wrapped, null);
    assert.equal(pending.messages[0].kind, "invited");
    await assert.rejects(guest("fetch", { room, version: 1 }), { code: "denied" });
    const invite = pending.messages[0].id;
    await guest("answer", { room, invite, accept: true });
    await guest("read", { ids: [invite] });
    const accepted = await guest("pull", { stamp: pending.stamp });
    assert.equal(accepted.messages[0].read, true);
    assert.deepEqual(await guest("pull", { stamp: accepted.stamp }), { unchanged: true });
    await assert.rejects(other("fetch", { room, version: 2 }), { code: "denied" });
    const results = await Promise.allSettled([owner, guest].map((send, i) =>
      send("edit", { room, version: 2, box: box + i })));
    assert.equal(results.filter(r => r.status === "fulfilled").length, 1);
    assert.equal(results.find(r => r.status === "rejected").reason.code, "conflict");
    assert.equal((await guest("fetch", { room, version: 3 })).edits,
      box + results.findIndex(r => r.status === "fulfilled"));
    await owner("remove", { room, invite });
    await assert.rejects(guest("fetch", { room, version: 4 }), { code: "denied" });
    assert.equal((await guest("pull")).rooms.length, 0);
    const url = `http://${host}/v1/projects/${projectId}/databases/(default)/documents/gvRooms/${room}`;
    assert.equal((await fetch(url)).status, 403);
    const uid = randomUUID(), who = { uid, member:hash(uid) };
    const usage = db.doc("gvUsage/"+who.member);
    const now = Date.now();
    await usage.set({day:Math.floor(now/86400000),units:1799});
    const last = await Promise.allSettled([1,2].map(() => runCommand(db,who,{op:"identity"})));
    assert.equal(last.filter(r=>r.status==="fulfilled").length,1);
    assert.equal(last.find(r=>r.status==="rejected").reason.code,"rate");
    await control.update({blocked:[who.member]});
    await assert.rejects(runCommand(db,who,{op:"identity"}), {code:"beta"});

    const pc = randomUUID(), member = hash(pc), device = hash("test key");
    const proof = {device,nonce:randomUUID(),time:Date.now()};
    const installation = randomUUID().replaceAll("-","");
    const input = {op:"device",installation,platform:"windows",categories:["activity"],
      token:"https://db5.notify.windows.com/w/?token=abc", approval:hash("spoofed")};
    await register((op,fields)=>runCommand(db,{uid:pc,member},{op,...fields}));
    await control.update({windows:[device]});
    await runCommand(db,{uid:pc,member,proof},input);
    assert.equal((await db.doc("gvDevices/"+installation).get()).data().approval,device);
    await assert.rejects(runCommand(db,{uid:pc,member,proof},input),{code:"replay"});
    await control.update({windows:[]});
    await assert.rejects(runCommand(db,{uid:pc,member,proof},input),{code:"unregistered"});
  });
