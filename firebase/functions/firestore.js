import { command } from "./community.js";
import { checkAccess, controlPath, nextUsage } from "./protection.js";

// The HTTPS handler supplies the verified user ID. Each command uses one snapshot.
export async function runCommand(db, access, input) {
  const result = await db.runTransaction(async t => {
    const get = async path => (await t.get(db.doc(path))).data();
    checkAccess(await get(controlPath), access);
    const ref = db.doc("gvUsage/" + access.member);
    const usage = nextUsage((await t.get(ref)).data(), input, access.proof, Date.now());
    const writes = [];
    let value;
    try {
      if (input.op !== "attest") value = await command({
        get,
        approvedPC: access.proof?.device,
        set: (path,data) => writes.push(() => t.set(db.doc(path),data)),
        del: path => writes.push(() => t.delete(db.doc(path))),
        list: async (path,limit) => {
          const q = db.collection(path).orderBy("at","desc");
          return (await t.get(limit ? q.limit(limit) : q)).docs.map(d => d.data());
        }
      }, access.uid, input);
    } catch (error) {
      // Count rejected commands while discarding every pending ledger write.
      if (!["invalid","missing","denied","conflict","limit","locked"].includes(error.code)) throw error;
      t.set(ref, usage);
      return { error };
    }
    // A full refresh also reads membership, messages and their read markers.
    // Charge actual work to the next request, leaving unchanged polls cheap.
    if (input.op === "pull" && !value.unchanged)
      usage.units += Math.ceil((value.rooms.length + value.messages.length) / 5);
    t.set(ref, usage);
    for (const write of writes) write();
    return { value };
  });
  if (result.error) throw result.error;
  return result.value;
}
