import { initializeApp } from "firebase-admin/app";
import { getAuth } from "firebase-admin/auth";
import { getFirestore } from "firebase-admin/firestore";
import { getMessaging } from "firebase-admin/messaging";
import { getAppCheck } from "firebase-admin/app-check";
import { onRequest } from "firebase-functions/v2/https";
import { onDocumentCreated } from "firebase-functions/v2/firestore";
import { defineSecret } from "firebase-functions/params";
import { windowsSender } from "./windows.js";
import { runCommand } from "./firestore.js";
import { authorize, betaConfig, burstGuard, canDeliver, controlPath } from "./protection.js";

const region = "europe-west1";
const project = process.env.GCLOUD_PROJECT || process.env.GOOGLE_CLOUD_PROJECT || "demo-goblin-vault";
const serviceAccount = name => `${name}@${project}.iam.gserviceaccount.com`;
initializeApp({projectId:project,serviceAccountId:serviceAccount("gv-appcheck")});
const db = getFirestore();
const beta = betaConfig();
const acceptBurst = burstGuard();
// Only ask Secret Manager for Windows credentials on deployments that use WNS.
const wnsSecret = process.env.WNS_TENANT_ID && process.env.WNS_CLIENT_ID
  ? defineSecret("WNS_CLIENT_SECRET") : null;

export const community = onRequest({
  // Native clients present Firebase credentials to authorize() below.
  // Only this HTTPS handler accepts internet traffic. Eventarc stays private.
  region, maxInstances: 2, serviceAccount: serviceAccount("gv-sharing"), invoker: "public"
}, async (req,res) => {
  res.set("Cache-Control","no-store");
  if (!acceptBurst(Date.now())) return res.set("Retry-After","60").status(429).json({code:"rate"});
  if (req.method !== "POST" || !req.is("application/json") || !req.body?.op || req.rawBody.length > 2000000)
    return res.sendStatus(400);
  try {
    const user = await authorize(req, beta, token => getAuth().verifyIdToken(token,true),
      token => getAppCheck().verifyToken(token));
    const value = await runCommand(db, user, req.body);
    if (req.body.op === "attest") {
      const attestation = await getAppCheck().createToken(beta.desktop, {ttlMillis:1800000});
      return res.json({ token: attestation.token });
    }
    return res.json(value);
  } catch (error) {
    const code = error.code;
    const status = new Map([["invalid",400],["missing",404],["denied",403],["conflict",409],["limit",429],["locked",403],
      ["unauthenticated",401],["appCheck",403],["unregistered",403],["beta",403],["replay",403],["paused",503],["rate",429]]).get(code);
    if (status === 429 || status === 503) res.set("Retry-After","60");
    return res.status(status ?? 500).json({ code: status ? code : "failed" });
  }
});

const windows = windowsSender(process.env.WNS_TENANT_ID, process.env.WNS_CLIENT_ID, wnsSecret);
async function deliver(doc,m,control) {
  const device = doc.data();
  if (!canDeliver(control,beta,device,m.category)) return;
  // Push contains no account, sender, amount, article text or decryption material.
  try {
    const status = device.platform === "windows" ? await windows(device.token,m)
      : await getMessaging().send({ token: device.token, data: { id:m.id, category:m.category },
          android: { priority:"high", ttl:3600000 } });
    if (status === "expired") await doc.ref.delete({lastUpdateTime:doc.updateTime});
  } catch (e) {
    if (e.code === "messaging/registration-token-not-registered")
      await doc.ref.delete({lastUpdateTime:doc.updateTime}).catch(() => {});
    else console.warn("Device alert could not be delivered",device.platform);
  }
}
async function broadcast(event) {
  const control = (await db.doc(controlPath).get()).data();
  if (control?.enabled !== true || !beta.members.size) return;
  const m = event.data.data();
  let query = db.collection("gvDevices");
  if (event.params.user) query = query.where("user","==",event.params.user);
  else query = query.where("categories","array-contains","updates");
  let batch = [];
  for await (const doc of query.stream()) {
    batch.push(deliver(doc,m,control));
    if (batch.length === 25) { await Promise.all(batch); batch = []; }
  }
  await Promise.all(batch);
}
const trigger = document => onDocumentCreated({
  document, region, maxInstances: 2, serviceAccount: serviceAccount("gv-alerts"),
  secrets: wnsSecret ? [wnsSecret] : [], timeoutSeconds: 300
}, broadcast);
export const inboxAlerts = trigger("gvIds/{user}/messages/{message}");
export const updateAlerts = trigger("gvNews/{message}");
