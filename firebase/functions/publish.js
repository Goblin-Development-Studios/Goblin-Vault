// Run with a publisher's Application Default Credentials. No publishing endpoint in the app.
import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { hash } from "./community.js";
import { thumbnailFor } from "./thumbnail.js";

const file = process.argv[2];
const { version, title, body, pictures = [] } = JSON.parse(readFileSync(file,"utf8"));
if (!version || !title?.trim() || title.length > 150 || !body?.trim() || body.length > 8000 || pictures.length > 3)
  throw new Error("Supply version, title, body and up to three local pictures");
const images = pictures.map(name => {
  const b = readFileSync(resolve(dirname(file),name));
  if (b.length > 200000 || !(b.toString("hex",0,3) === "ffd8ff" || b.toString("hex",0,8) === "89504e470d0a1a0a"))
    throw new Error("Use JPEG or PNG files of at most 200 KB each");
  return b.toString("base64");
});
const id = hash("release/" + version).slice(0,32);
// Keep a small preview on the inbox document. Originals load only on open.
const thumbnail = images.length ? await thumbnailFor(Buffer.from(images[0],"base64")) : null;
if (process.argv.includes("--publish")) {
  const { initializeApp } = await import("firebase-admin/app");
  const { getFirestore } = await import("firebase-admin/firestore");
  const db = getFirestore(initializeApp());
  const ref = db.doc("gvNews/" + id);
  const batch = db.batch();
  batch.create(ref,{id,kind:"update",category:"updates",title,body,at:Date.now(),pictures:images.length,thumbnail});
  if (images.length) batch.create(ref.collection("content").doc("pictures"),{images});
  await batch.commit();
  console.log("Published",version);
} else console.log("Preview only",version,title,body,images.length,"pictures",thumbnail?.length ?? 0,"thumbnail characters");
