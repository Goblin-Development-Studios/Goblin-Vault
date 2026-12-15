import test from "node:test";
import assert from "node:assert/strict";
import { windowsSender } from "./windows.js";

const channel = "https://wns2.example.notify.windows.com/?token=mock";
const message = { id: "6".repeat(32), category: "invites", sender: "private", title: "private", body: "private" };
const secret = { value: () => "fake-secret" };

function mock(responses) {
  let grants = 0;
  const calls = [];
  const send = windowsSender("tenant","client",secret,async (url, options) => {
    assert.equal(options.redirect,"error");
    if (url === "https://login.microsoftonline.com/tenant/oauth2/v2.0/token") {
      assert.equal(options.body.get("scope"),"https://wns.windows.com/.default");
      assert.equal(options.body.get("client_secret"),secret.value());
      return Response.json({ access_token: "grant-" + ++grants, expires_in: 3600 });
    }
    assert.equal(url,channel);
    calls.push(options);
    const [status, result] = responses.shift();
    return new Response(null,{status,headers:result ? {"X-WNS-Status":result} : {}});
  });
  return { send, calls, grants: () => grants };
}

test("Windows sends a generic clickable toast and shares one grant across a batch", async () => {
  const api = mock([[200,"received"],[200,"received"]]);
  assert.deepEqual(await Promise.all([api.send(channel,message),api.send(channel,message)]),["accepted","accepted"]);
  assert.equal(api.grants(),1);
  const { headers, body } = api.calls[0];
  assert.equal(headers["X-WNS-Type"],"wns/toast");
  assert.equal(headers.Authorization,"Bearer grant-1");
  assert.ok(body.includes('launch="inbox=' + message.id + '"'));
  assert.doesNotMatch(body,/private|secret|grant|token/);
});

test("Windows retries unauthorized once, retires stale channels and reports drops", async () => {
  const api = mock([[401],[200,"received"],[404],[410],[200,"dropped"],[200,"channelthrottled"],[401],[401]]);
  assert.equal(await api.send(channel,message),"accepted");
  assert.equal(api.calls[1].headers.Authorization,"Bearer grant-2");
  for (let i=0;i<2;i++) assert.equal(await api.send(channel,message),"expired");
  for (let i=0;i<2;i++) await assert.rejects(api.send(channel,message),/delivery/);
  await assert.rejects(api.send(channel,message),/authentication/);
  assert.equal(api.calls.length,8);
});

test("Windows skips unconfigured projects and rejects unknown targets or malformed messages before OAuth",async () => {
  const off = windowsSender(null,null,null,() => assert.fail());
  assert.equal(await off(channel,message),"disabled");
  const api = mock([]);
  await assert.rejects(api.send("https://example.org/",message),/Invalid/);
  await assert.rejects(api.send(channel,{...message,id:'"'}),/Invalid/);
  await assert.rejects(api.send(channel,{...message,category:"other"}),/Invalid/);
  assert.equal(api.grants(),0);
});
