import { createPublicKey, verify } from "node:crypto";
import { hash } from "./community.js";

export const controlPath = "gvControl/sharing";
const operations = new Set(["identity", "lookup", "invite", "read", "device", "post",
  "pull", "answer", "remove", "fetch", "edit", "project", "attest"]);
const digest = /^[a-f0-9]{64}$/;
const maxBetaMembers = 30;
const fail = code => { throw Object.assign(new Error(code), { code }); };

export function betaConfig(env = process.env) {
  const ids = (env.GV_BETA_UID_HASHES || "").split(",");
  const members = new Set(ids);
  // Never truncate a bad roster or turn a signup into automatic approval.
  if (ids.length > maxBetaMembers || members.size !== ids.length || !ids.every(id => digest.test(id)))
    members.clear();
  return { members, android: env.GV_ANDROID_APP_ID, desktop: env.GV_DESKTOP_APP_ID };
}

// Bound work even before Firebase verification. This is local to a warm instance.
export function burstGuard() {
  let minute = -1, attempts = 0;
  return now => {
    const bucket = Math.floor(now / 60000);
    if (minute !== bucket) { attempts = 0; minute = bucket; }
    return ++attempts <= 360;
  };
}

// A Windows approval binds the Firebase user and a local non-exportable P-256 key.
// A fresh signature covers the actual request body, including the bootstrap request.
export function desktopProof(header, uid, raw, now) {
  try {
    if (!header || header.length > 320) return null;
    const [key, time, nonce, signature, ...rest] = header.split(".");
    if (rest.length || !/^\d{13}$/.test(time) || Math.abs(Number(time) - now) > 90000 ||
        !/^[a-f0-9]{32}$/.test(nonce) || !/^[A-Za-z0-9+/]{122}==$/.test(key) ||
        !/^[A-Za-z0-9+/]{86}==$/.test(signature)) return null;
    const publicKey = createPublicKey({ key: Buffer.from(key,"base64"), format:"der", type:"spki" });
    if (publicKey.asymmetricKeyDetails?.namedCurve !== "prime256v1" ||
        publicKey.export({format:"der",type:"spki"}).toString("base64") !== key) return null;
    const data = Buffer.from(["gv1", uid, time, nonce, hash(raw)].join("\n"));
    if (!verify("sha256", data, { key: publicKey, dsaEncoding: "ieee-p1363" }, Buffer.from(signature,"base64"))) return null;
    return { device: hash(uid + "\n" + key), nonce, time: Number(time) };
  } catch { return null; }
}

export async function authorize(req, config, verifyUser, verifyApp, now = Date.now()) {
  const { op } = req.body;
  if (!operations.has(op)) fail("invalid");
  if (op === "read" && (!Array.isArray(req.body.ids) || req.body.ids.length > 200)) fail("invalid");
  if (!config.members.size) fail("paused");
  const bearer = /^Bearer (\S{1,8192})$/.exec(req.get("Authorization") || "");
  if (!bearer) fail("unauthenticated");
  const token = req.get("X-Firebase-AppCheck");
  const bootstrap = op === "attest";
  let desktop = bootstrap;
  if (!bootstrap) {
    if (!token || token.length > 8192) fail("appCheck");
    const app = await verifyApp(token).catch(() => null);
    if (!app?.appId || (app.appId !== config.android && app.appId !== config.desktop)) fail("appCheck");
    desktop = app.appId === config.desktop;
    if (op === "device" && req.body.platform !== (desktop ? "windows" : "android")) fail("invalid");
  }
  const user = await verifyUser(bearer[1]).catch(() => null);
  if (!user?.uid) fail("unauthenticated");
  const member = hash(user.uid);
  if (!user.email_verified || !config.members.has(member)) fail("beta");
  const proof = desktop && desktopProof(req.get("X-GV-Proof"), user.uid, req.rawBody, now);
  if (desktop && (!proof || !config.desktop)) fail("appCheck");
  return { member, uid: user.uid, proof };
}

export function checkAccess(control, access) {
  if (control?.enabled !== true) fail("paused");
  if (control.blocked !== undefined && !Array.isArray(control.blocked)) fail("paused");
  if (control.blocked?.includes(access.member)) fail("beta");
  if (access.proof && (!Array.isArray(control.windows) || !control.windows.includes(access.proof.device))) fail("unregistered");
}

export function canDeliver(control, config, device, category) {
  if (!config.members.has(device.member) || !Array.isArray(device.categories) ||
      !device.categories.includes(category) || !["android","windows"].includes(device.platform)) return false;
  const pc = device.platform === "windows";
  if (pc && !digest.test(device.approval)) return false;
  try {
    checkAccess(control, {member:device.member, proof:pc && {device:device.approval}});
    return true;
  } catch { return false; }
}

// Persist quotas across instances and cold starts. Expensive operations cost more.
export function nextUsage(previous, input, proof, now) {
  const minute = Math.floor(now / 60000), day = Math.floor(now / 86400000);
  const weight = input.op === "read" ? Math.min(200, input.ids?.length || 1) :
    ({ invite: 12, edit: 6, project: 6, fetch: 5, post: 5, attest: 10, device: 5 })[input.op] || 1;
  const calls = (previous?.minute === minute ? previous.calls : 0) + 1;
  const units = (previous?.day === day ? previous.units : 0) + weight;
  if (calls > 50 || units > 1800) fail("rate");
  const seen = (previous?.seen || []).filter(item => item.time >= now - 90000);
  if (proof) {
    if (seen.some(item => item.nonce === proof.nonce)) fail("replay");
    seen.push({ nonce: proof.nonce, time: proof.time });
  }
  return { minute, calls, day, units, seen };
}
