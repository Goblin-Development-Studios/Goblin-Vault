# Account sharing and notifications

## What users see

Copy a Vault ID in Settings → Account. In Capital, open one account, choose Share account, paste the other person's ID and check it before sending. The recipient opens the bell and accepts or declines. Reading an invitation leaves that choice open. An owner can cancel an invitation or stop sharing. A guest can leave. One guest can be connected to each account at a time.

The shared statement contains the name, ledger currency, starting value and dated, signed account entries. It includes future postings as they enter the owner's synced statement. Both members can add, change or delete any shared row. The owner’s source records and private budgets are independent. For example, editing a shared payment adjusts the balance in Capital and shared account activity while preserving the original private invoice. Replacing a source entry takes precedence over later changes to that entry. Removing the source also removes its replacement. An owner keeps shared edits when access ends. A guest sees the entire balance in Capital for accounts using their display currency. Other currencies appear separately. Sharing never initiates a bank transaction.

The red dot stays visible while any message is unread. Use the filters to view invitations, shared activity or updates. Search checks titles and the full message, including text beyond the two-line preview. Open a row to read it, view pictures or respond. Back returns to the filtered inbox. The checkbox marks the whole inbox as read even when filtered. Push is opt-in per device under Settings → Notifications. The last 100 personal messages, 50 updates and outstanding invitations appear in the inbox. Read status syncs across devices.

## Service and privacy boundaries

The app uses the existing Firebase Auth session and the unlocked vault key. A separate key derived on the device protects the private RSA identity and local cache. A public ID is a 128-bit fingerprint of a public key. The client verifies this fingerprint when inviting. Each invitation generates a fresh AES key wrapped separately for each member. The guest receives no key or statement until acceptance. The server sees membership, device tokens, ciphertext sizes, message categories, timestamps, read status and release announcements. Account names, amounts, shared labels and edits are encrypted on the device. Private receipts, product lines and notes stay out of the shared data.

Shared edits require an online connection. Stale versions are rejected. Access removal blocks subsequent downloads and writes immediately on the service. The guest's cached view is cleared on the next successful membership refresh. A person who already received data may retain copies. Each encrypted statement and edit set is limited to 850,000 characters. A vault reset should be accompanied by removing old shares and device registrations. A reset of private finance files alone does not erase the separate Firestore records.

## Closed beta controls

Only the `community` HTTPS function accepts internet traffic. Its handler verifies Firebase credentials and device approval before granting access. Keep `inboxAlerts` and `updateAlerts` private and deny direct client access to all Firestore documents. Public requests can incur compute costs even while the sharing switch is off.

- Keep `firebase/functions/.env.<project-id>` local and out of Git. Set `GV_BETA_UID_HASHES` to 1–30 distinct comma-separated lowercase SHA-256 digests of approved users’ UTF-8 Firebase UIDs. Empty, malformed, duplicate or oversized lists pause sharing and push delivery. An App Distribution invitation grants access to builds only. Add each approved tester explicitly and deploy all three community functions together. Never rebuild the roster automatically on deployment or signup. Set `GV_ANDROID_APP_ID` and `GV_DESKTOP_APP_ID` to the project's registered Android and web app IDs respectively. The desktop client uses a custom provider.
- In Firestore, `gvControl/sharing` starts with Boolean `enabled` set to false, plus empty arrays `blocked` and `windows`. To pause new sharing operations and push dispatches, set `enabled` to false. A missing control document also pauses access. Already delivered data, in-flight operations and offline copies can remain. Private vault sync runs independently. To suspend a member, add their UID digest to `blocked`. The client drops guest statements after a confirmed denial, preserving the owner's shared edits.
- For Android, follow [Firebase's Play Integrity steps](https://firebase.google.com/docs/app-check/android/play-integrity-provider). Check the Play Console project link, the package and SHA-256 fingerprint of the actual APK signer. For sideloaded builds allow unrecognized versions and unlicensed installs and require device integrity. This verifies the device with weaker app provenance than a Play-recognized build. Review the signer and policies before Play distribution. Never ship an App Check debug token.
- For Windows, verify the tester independently, then have them use Settings → Account → Copy PC approval code. Add the 64-character lowercase code to `windows`. Each approval binds one user to a local signing key. Remove the code to revoke that PC. Requests need a fresh signed proof, including when obtaining a 30-minute App Check token. The approval code differs from the Vault ID used for invitations.
- Verify the project-specific App Check token, a verified and non-revoked Firebase session and beta membership for each request. Only PC token issuance starts with a signed proof in place of the token. The server checks the switch, membership suspension, PC approval, replay protection and quota in the same transaction as shared data.
- The handler accepts up to 360 attempts per warm instance per minute. Each approved user has 50 calls per minute and 1,800 weighted units per UTC day across instances. Inbox reads, registration, large refreshes and edits cost extra. Invitation lookup and creation also share a limit of 40 per hour. These limits reduce load. Requests can still cost money before the checks finish.
- In Goblin Vault the monthly Google Cloud spend caps are CHF 5 for Cloud Run and CHF 5 for Cloud Run functions. The CHF 5 project alert is separate. [Google uses gross estimates](https://docs.cloud.google.com/billing/docs/how-to/budgets-spend-caps) before credits and can pause the affected service. Charges can arrive late. Firestore, builds, storage and other services remain outside these caps.

## Follow-up before wider rollout

- [ ] Measure requests, document reads and bytes transferred for an idle session and for a single edit on a large test account. Use synthetic data and record counts only.
- [x] Private sync starts at 45 seconds, then backs off to 90 and 120 seconds on unchanged checks. A local save resets the delay. Community checks run on the next eligible sync after two minutes with links or five minutes without links. The owner can publish a changed statement sooner.
- [x] After a shared edit, reuse the local statement only when the server confirms the same membership and exact next version. The desktop pair test checks the fetch count, reconnection, conflicting edits and revoked access.
- [ ] Reduce large transfers. Unchanged polls already skip statement downloads, but a single version change can fetch the entire encrypted statement and edit set. Evaluate encrypted per-entry updates with a full refresh for initial sync or recovery. Test concurrent edits and offline catch-up.

## Provisioning

1. Use the same Firebase project as Authentication. Enable Cloud Functions, Cloud Messaging and a Firestore Native mode default database. Set the region in `functions/index.js` to match your Firestore deployment. For a new dedicated Firestore database start with [these rules](community.firestore.rules). For an existing database review all allow rules. No direct client access may match `gvControl`, `gvUsage`, `gvUsers`, `gvIds`, `gvRooms`, `gvDevices`, `gvNews` or any nested paths. An overlapping wildcard allow overrides a deny. The existing Realtime Database rules are independent.
2. Install Node 22 and use `pnpm install --frozen-lockfile` in `firebase/functions`. Run `node --test` there. To include the concurrent edit and revocation test, run a local Firestore emulator for `demo-goblin-vault` with the production rules above and set `FIRESTORE_EMULATOR_HOST` to its loopback host and port. The test skips when the emulator is absent. Set budgets and monitor invocation and Firestore usage.
3. Provision three keyless service accounts. Give `gv-sharing` the permissions `firebaseauth.users.get`, `datastore.databases.get` and `datastore.entities.{get,list,create,update,delete}`. Enable IAM Service Account Credentials and Firebase App Check. Give `gv-sharing` only `iam.serviceAccounts.signBlob` on the dedicated `gv-appcheck` signer, which needs no project roles. Give `gv-alerts` the permissions `datastore.entities.{get,list,delete}` and `cloudmessaging.messages.create`, plus the Eventarc Event Receiver role. The notification handler uses delete access for expired registrations. Each function scales down to zero and has a maximum of two instances configured.
4. From the repository root, deploy the community codebase with `firebase deploy --only functions:community --project <project-id>`. For an HTTPS-only update use `--only functions:community:community`. Check that only `community` grants Cloud Run Invoker to `allUsers` and only `gv-alerts` can invoke the two Firestore triggers. A POST with `{"op":"identity"}` and no Firebase bearer token should return HTTP 401 with JSON code `unauthenticated`. A bearer header without App Check should return HTTP 403 with code `appCheck`. Before enabling a new beta, verify both responses, the frozen roster, the app IDs and the Firestore deny rule. Set `gvControl/sharing.enabled` to true to allow approved devices to connect. To close the HTTPS endpoint itself, restore `invoker: "private"` in `functions/index.js`, deploy that function and verify its IAM policy.
5. In each local Firebase client config add `communityUrl` with the deployed HTTPS URL. Use [firebase-client.example.json](../Goblin%20Vault/firebase-client.example.json) for the field names. Android also needs `androidAppId`, `messagingSenderId` and the corresponding Android client key in `messagingApiKey` from the registered [Firebase Android app](https://firebase.google.com/docs/cloud-messaging/android/get-started). Preserve the REST sign-in key. Use the project owning the configured default Realtime Database. Rebuild the app. Keep administrator credentials and the WNS secret out of client files and source control.
6. Test two distinct test users and one unrelated user. Verify the pending invite cannot fetch data, both members can edit, stale writes fail, cancelling and revoking block access, and the unrelated user sees no statement. Check each push category independently on each target device, including foreground, background and sign-out. Verify the red dot and read state after re-opening the app. Confirm notifications contain no financial details.

## Try sharing on one Windows PC

From the repository root run `./tests/SharingDesktop/Start.ps1` in PowerShell. This builds a separate Windows Debug executable, starts local Firebase Auth and Firestore emulators, and opens Alice and Bob side by side. Use `-NoBuild` to reopen a fresh pair from the last test build. Close both windows to stop the emulators. Test files and logs stay in the ignored `artifacts/desktop-pair-*` folders. Sessions use short-lived emulator credentials. Restart the pair for fresh credentials.

1. In Bob’s inbox, open **Account invitation**, choose **Accept**, then **Open shared account**.
2. Add CHF 50 of groceries from Alice’s window and CHF 20 of utilities from Bob’s. Both windows should show CHF 930 of the original CHF 1,000 after a few seconds. Edit or delete the other person’s entry.
3. Stop sharing in Alice's window. The shared account should disappear from Bob's Capital page. His CHF 200 personal account stays private.

The automated check also declines the first invitation, accepts the second and simulates a lost connection. It verifies that an offline save fails visibly and that reconnecting retrieves the other person's changes. Both windows then submit an edit against the same version. Exactly one save must report a conflict. The test retries it after refreshing and checks that both entries survive.

For an automated two-process check use `./tests/SharingDesktop/Start.ps1 -Check`. The test uses the Windows client, signed requests, encrypted statement code and Functions handler. It simulates App Check issuance and verification locally. It exercises the in-app inbox without sending push messages. Personal sync, live beta enrollment and production device attestation are outside this test.

The launcher uses the Windows MAUI workload, Android OpenJDK 21, a downloaded Firestore emulator in `~/.cache/firebase/emulators`, the project's Functions dependencies and Firebase CLI installed under `artifacts/firebase-tools`. It binds to loopback and uses a new demo database each run.

## Windows notifications

The standard unpackaged Windows build works with the existing inbox sync. Leave `windowsPushObjectId` empty. An approved PC shows native notifications when new unread messages arrive during a running session, including while minimized. Allow a few minutes for the next sync. Starting the app or enabling a category skips the backlog. When several messages arrive together only one banner appears. The others go to Notification Center. Alerts contain a category and an opaque message ID. Opening one still requires the corresponding unlocked vault. This mode adds no polling timer, cloud service or push registration.

Run `./tests/SharingDesktop/Start.ps1 -Check -DesktopAlert` to exercise the local delivery path. The isolated Bob client needs Windows notifications enabled. The check posts a silent invitation to Notification Center, reads back the payload, removes it and replays the launch argument. It checks the message and read state, privacy, repeat sync and a second invitation after muting. This uses the local emulators. Run the Functions tests for simulated WNS responses.

### Optional remote delivery

For delivery while the app is closed, follow the [Windows App SDK push guide](https://learn.microsoft.com/en-us/windows/apps/develop/notifications/push-notifications/push-quickstart). Keep local delivery selected until the server and Windows identity are ready.

1. Register a multitenant application in the project's Microsoft Entra directory. Use its Directory (tenant) ID for `WNS_TENANT_ID` and its Application (client) ID for `WNS_CLIENT_ID`. In **Managed application in local directory**, find the enterprise application's service principal Object ID. The app registration overview also shows a different Object ID that cannot request a channel.
2. For background delivery, use a Windows package identity. The manifest already declares the toast click activator. Add the separate Windows App SDK push COM activator with the Entra client ID and the package executable as described in the guide. Request Microsoft's mapping of the package family name to the Entra application and wait for confirmation.
3. Set both IDs in the project-specific Functions environment. Put the client secret in Firebase Secret Manager as `WNS_CLIENT_SECRET`. Grant the notification runtime account access to that secret only. Redeploy `inboxAlerts` and `updateAlerts`. The functions bind the secret only when both IDs are configured.
4. Set `windowsPushObjectId` to the service principal Object ID in the local client config and rebuild. Never put the secret in the app. On an isolated approved PC, verify channel registration and click routing while open, minimized and closed. Check the inbox separately. WNS acceptance alone does not prove display.

## Announcements

Goblin Vault includes the last 50 dated releases from `CHANGELOG.md` starting with 0.9.29. Keep the version, edition and English date in the existing heading format and write each change as a single bullet. The app shows these notes in **Settings → About** and the notification feed even when offline. The first visit marks older history as read. Reading a bundled note only updates local preferences for that account.

Use the exact release version without a leading `v` when publishing an illustrated post. Its ID lets the inbox replace the matching bundled note with the published message and its cloud read status. Bundled notes do not send push alerts.

Use an authorized publisher with Google Application Default Credentials scoped to the intended project. Keep draft files outside the deployed functions directory. The JSON file takes a unique version, title, plain-text body and zero to three PNG or JPEG paths relative to the file. Each picture can be up to 200,000 bytes.

```json
{
  "version": "example-preview",
  "title": "Shared accounts",
  "body": "Open Capital to invite someone to an account.",
  "pictures": ["inbox.png", "sharing.jpg"]
}
```

Install development dependencies with `pnpm install --frozen-lockfile` in `firebase/functions`. Preview from the repository root with `node firebase/functions/publish.js path/to/post.json`. The publisher uses Sharp locally to make a small JPEG thumbnail of the first picture (up to 4 KiB before base64 encoding). Put the important part near the centre. Older updates and text-only posts work without a thumbnail. The full pictures load only when the reader opens the message.

Adding `--publish` creates the announcement and images atomically and triggers alerts for eligible devices subscribed to updates. A repeated version fails instead of sending twice. Posts remain in the inbox for approved users even if delivery was paused at publication. Use sample data in screenshots.
