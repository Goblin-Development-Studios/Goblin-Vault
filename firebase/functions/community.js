import { createHash, createPublicKey, randomUUID } from "node:crypto";

export const hash = value => createHash("sha256").update(value).digest("hex");
const id = value => typeof value === "string" && /^[a-f0-9]{32}$/.test(value);
const box = value => typeof value === "string" && value.length > 16 && value.length <= 850000;
const wrap = value => typeof value === "string" && /^[A-Za-z0-9+/]{512}$/.test(value);
function requireThat(ok, code = "invalid") {
  if (!ok) throw Object.assign(new Error(code), { code });
}
export function validChannel(value) {
  try {
    const u = new URL(value);
    return u.protocol === "https:" && u.hostname.endsWith(".notify.windows.com") &&
      !u.username && !u.password && !u.port && !u.hash;
  } catch { return false; }
}

// All operations run in one Firestore transaction. Only the verified bearer token
// supplies uid. Never return a Firebase uid, a device token or another user's key box.
export async function command(tx, uid, input, now = Date.now()) {
  const me = "gvUsers/" + hash(uid);
  const identity = await tx.get(me);
  const op = input.op;
  if (op === "identity") {
    if (identity || !input.publicKey) return identity ?? {};
    requireThat(box(input.secret) && input.secret.length < 12000 && typeof input.publicKey === "string" && input.publicKey.length < 1024);
    const bytes = Buffer.from(input.publicKey, "base64");
    let key;
    try { key = createPublicKey({ key: bytes, type: "spki", format: "der" }); }
    catch { requireThat(false); }
    requireThat(key.asymmetricKeyType === "rsa" && key.asymmetricKeyDetails.modulusLength === 3072 &&
      key.export({ type: "spki", format: "der" }).equals(bytes));
    const code = hash(bytes).slice(0,32);
    requireThat(!await tx.get("gvIds/" + code), "conflict");
    const account = { code, secret: input.secret };
    tx.set(me, account);
    tx.set("gvIds/" + code, { publicKey: input.publicKey });
    return account;
  }
  requireThat(identity, "locked");
  const self = identity.code;
  const root = "gvIds/" + self;
  // Cheap change tokens let an idle client skip re-reading a whole inbox and
  // every read marker. Change metadata in the same transaction as the records.
  function touch(user) {
    tx.set("gvIds/" + user + "/state/current",{ version:randomUUID() });
  }
  let countInvite;
  if (op === "lookup" || op === "invite") {
    requireThat(id(input.to) && self !== input.to);
    const quota = root + "/limits/invites";
    const previous = await tx.get(quota);
    const count = previous?.start > now - 3600000 ? previous.count : 0;
    requireThat(count < 40, "limit");
    const target = await tx.get("gvIds/" + input.to);
    countInvite = () => tx.set(quota, { start: count ? previous.start : now, count: count + 1 });
    if (op === "lookup") {
      countInvite();
      return { publicKey: target?.publicKey ?? "" };
    }
    requireThat(target, "missing");
  }
  if (op === "read") {
    requireThat(Array.isArray(input.ids) && input.ids.length <= 200 && input.ids.every(id));
    for (const key of new Set(input.ids)) tx.set(root + "/reads/" + key, { at: now });
    touch(self);
    return {};
  }
  if (op === "device") {
    const { platform, token, categories, installation } = input;
    requireThat(id(installation) && ["android","windows"].includes(platform) &&
      Array.isArray(categories) && categories.length <= 3 && categories.every(c => ["invites","activity","updates"].includes(c)));
    const path = "gvDevices/" + installation;
    if (!categories.length) {
      if ((await tx.get(path))?.user === self) tx.del(path);
      return {};
    }
    requireThat(typeof token === "string" && token.length >= 24 && token.length <= 4096 &&
      (platform === "android" ? /^[A-Za-z0-9:_-]+$/.test(token) : validChannel(token)));
    const approval = platform === "windows" ? tx.approvedPC : null;
    requireThat(platform !== "windows" || !!approval);
    tx.set(path, { user: self, member: hash(uid), platform, token, categories, approval, at: now });
    return {};
  }
  if (op === "post") {
    requireThat(id(input.id));
    return (await tx.get("gvNews/" + input.id + "/content/pictures")) ?? { images: [] };
  }
  if (op === "pull") {
    const state = (await tx.get(root + "/state/current"))?.version ?? "0";
    const latest = (await tx.list("gvNews",1))[0]?.id ?? "0";
    const stamp = state + "/" + latest;
    if (input.stamp === stamp) return { unchanged:true };
    const messages = [...await tx.list(root + "/messages",100), ...await tx.list("gvNews",50)];
    const links = await tx.list(root + "/links");
    const rooms = [];
    for (const link of links) {
      const r = await tx.get("gvRooms/" + link.id);
      if (!r || (r.owner !== self && r.guest !== self)) continue;
      const owner = r.owner === self;
      if (!owner && !r.accepted && !messages.some(m => m.id === r.invite)) {
        const pending = await tx.get(root + "/messages/" + r.invite);
        if (pending) messages.push(pending);
      }
      rooms.push({ id: link.id, owner, other: owner ? r.guest : r.owner, accepted: r.accepted, invite: r.invite,
        version: r.version, wrapped: owner ? r.ownerKey : r.accepted ? r.guestKey : null });
    }
    const reads = await Promise.all(messages.map(m => tx.get(root + "/reads/" + m.id)));
    return { stamp, rooms, messages: messages.map((m,i) => ({ ...m, read: !!reads[i] })) };
  }
  const room = input.room;
  requireThat(id(room));
  const path = "gvRooms/" + room;
  const current = await tx.get(path);
  const link = user => "gvIds/" + user + "/links/" + room;
  function notify(user, kind, message = randomUUID().replaceAll("-","")) {
    touch(user);
    const category = kind === "changed" ? "activity" : "invites";
    tx.set("gvIds/" + user + "/messages/" + message, { id: message, kind, category, room, sender: self, at: now });
  }
  if (op === "invite") {
    requireThat(!current || (current.owner === self && !current.guest && current.version === input.version), "conflict");
    requireThat(wrap(input.ownerKey) && wrap(input.guestKey) && box(input.base) && box(input.edits));
    const invite = randomUUID().replaceAll("-","");
    countInvite();
    touch(self);
    tx.set(path, { owner: self, guest: input.to, accepted: false, invite, version: (current?.version ?? 0) + 1,
      ownerKey: input.ownerKey, guestKey: input.guestKey });
    tx.set(path + "/data/base", { box: input.base });
    tx.set(path + "/data/edits", { box: input.edits });
    tx.set(link(self), { id: room, at: now });
    tx.set(link(input.to), { id: room, at: now });
    notify(input.to, "invited", invite);
    return {};
  }
  requireThat(current && (current.owner === self || current.guest === self), "denied");
  const owner = current.owner === self;
  if (op === "answer" || op === "remove") {
    requireThat(current.guest && current.invite === input.invite, "conflict");
    const accept = op === "answer" && input.accept === true;
    if (op === "answer") requireThat(!owner && !current.accepted && typeof input.accept === "boolean", "denied");
    else requireThat(owner || current.accepted, "denied");
    if (!accept) tx.del(link(current.guest));
    touch(self);
    tx.set(path, { ...current, version: current.version + 1, accepted: accept,
      guest: accept ? self : null, guestKey: accept ? current.guestKey : null, invite: accept ? current.invite : null });
    notify(owner ? current.guest : current.owner, accept ? "accepted" : op === "answer" ? "declined" : "removed");
    return {};
  }
  requireThat(owner || current.accepted, "denied");
  requireThat(current.version === input.version, "conflict");
  if (op === "fetch") return { base: (await tx.get(path + "/data/base")).box, edits: (await tx.get(path + "/data/edits")).box };
  requireThat(op === "edit" || (op === "project" && owner), "denied");
  requireThat(box(input.box));
  touch(self);
  tx.set(path + "/data/" + (op === "edit" ? "edits" : "base"), { box: input.box });
  tx.set(path, { ...current, version: current.version + 1 });
  if (current.accepted) notify(owner ? current.guest : current.owner, "changed");
  return {};
}
