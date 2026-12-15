import { validChannel } from "./community.js";

const labels = new Map([
  ["invites", "Account sharing notification"],
  ["activity", "Shared account activity"],
  ["updates", "New app update"]
]);

// One OAuth request per warm instance even when an announcement fans out.
// Never include a channel URL, credentials or vault content in an error.
export function windowsSender(tenant, client, secret, request = fetch) {
  let token, pending;
  async function authenticate() {
    const response = await request("https://login.microsoftonline.com/" + encodeURIComponent(tenant) + "/oauth2/v2.0/token", {
      method: "POST", redirect: "error", signal: AbortSignal.timeout(10000),
      body: new URLSearchParams({ grant_type: "client_credentials", client_id: client,
        client_secret: secret.value(), scope: "https://wns.windows.com/.default" })
    });
    if (!response.ok) throw new Error("Windows registration");
    const result = await response.json();
    if (!result.access_token || !(result.expires_in > 0)) throw new Error("Windows token");
    token = { value: result.access_token, until: Date.now() + (result.expires_in - 120) * 1000 };
    return token;
  }
  function access() {
    if (token && token.until > Date.now()) return token;
    return pending ??= authenticate().finally(() => { pending = undefined; });
  }
  return async (channel, { id, category }) => {
    if (!tenant || !client || !secret) return "disabled";
    if (!validChannel(channel) || typeof id !== "string" || !/^[a-f0-9]{32}$/.test(id) || !labels.has(category))
      throw new Error("Invalid Windows alert");
    const body = '<toast launch="inbox=' + id + '"><visual><binding template="ToastGeneric"><text>Goblin Vault</text><text>' +
      labels.get(category) + '</text></binding></visual></toast>';
    for (let attempt = 0; attempt < 2; attempt++) {
      const ticket = await access();
      const sent = await request(channel, {
        method: "POST", redirect: "error", signal: AbortSignal.timeout(10000), body,
        headers: { Authorization: "Bearer " + ticket.value, "Content-Type": "text/xml",
          "X-WNS-Type": "wns/toast", "X-WNS-TTL": "3600" }
      });
      if (sent.status === 401) {
        if (token === ticket) token = undefined;
        continue;
      }
      if ([404,410].includes(sent.status)) return "expired";
      const status = sent.headers.get("X-WNS-Status");
      if (!sent.ok || (status && status !== "received")) throw new Error("Windows delivery");
      return "accepted";
    }
    throw new Error("Windows authentication");
  };
}
