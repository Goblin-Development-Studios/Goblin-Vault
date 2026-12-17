# Moving Goblin Vault to Google Play internal testing

Version 0.9.36 (46) is the first Google Play internal beta. Version 0.9.35 (45) retired the Firebase App Distribution updater. Firebase Authentication, data sync, sharing and push notifications remain in use. Keep the original Android signing key available throughout the transition. Existing Android 9+ testers on 0.9.34 or earlier need the signed 0.9.35 APK before the first Play update. New testers install directly from Play.

The first Play update requires testers to open the internal test link with the invited Google account and choose **Update** in Play. [Play in-app updates](https://developer.android.com/guide/playcore/in-app-updates/test) require Play ownership, matching package and signer, and a higher version code. Verify the installer is Google Play before testing automatic prompts on the next release.

The optional [Firebase project integrations](https://support.google.com/firebase/answer/6392038?hl=en) for App Distribution, Crashlytics and Google Analytics are independent of this update flow. Check the separate [Play Integrity link for Firebase App Check](https://firebase.google.com/docs/app-check/android/play-integrity-provider) before testing sharing.

## Rehearsal

The package is `com.imperium.goblinvault`. Both variants of beta 0.9.32 use version code 42. The beta signing certificate has SHA-256 fingerprint `4E9FD7225DDED04E9AF5FB87C769AE7E853303DBA8B61C2959426DD3868EE981`. A Play prompt cannot change the signing certificate on an installed app.

Use PowerShell 7 with the .NET Android workload, JDK 21 on PATH and JAVA_HOME set. Run these from the repository root. The bundle rehearsal uses the empty Firebase example, tests an upload signature with a disposable key and removes that key and its signed test bundle. Ignore any SDK-generated debug-signed output in bin.

```powershell
dotnet restore "Goblin Vault/Goblin Vault.csproj"
dotnet run --project tests/FinanceChecks/FinanceChecks.csproj -c Debug
./scripts/Build-PlayBundle.ps1
dotnet build "Goblin Vault/Goblin Vault.csproj" -f net10.0-android -c Debug -t:SignAndroidPackage --no-restore -p:FirebaseClientFile=firebase-client.example.json -p:EmbedAssembliesIntoApk=true -p:AndroidPackageFormats=apk -p:IntermediateOutputPath=obj/PlayCheck/net10.0-android/ -p:OutputPath=bin/PlayCheck/net10.0-android/
./scripts/Test-AndroidKeyRotation.ps1
# Optional, with an isolated Android 15 AVD named GvMigration35 already running.
./scripts/Test-AndroidSigningUpgrade.ps1 -Serial emulator-5584
```

The rotation test signs a test copy of the unsigned Debug APK with two disposable keys. It verifies the signer selected at Android API levels 23, 27, 28, 32, 33, 35 and 36. The emulator test uses a separate package and disposable keys. It checks that an unrelated signer fails, then reads the same private preferences and decrypts the same Android Keystore test record after both the transition and the new-key-only update. It does not test a real vault, Google sign-in or Play delivery.

## Before publishing

Confirm the account type with Google Play developer support. [Play Console requirements](https://support.google.com/googleplay/android-developer/answer/10788890?hl=en) require an Organization account for financial products and services. The [financial services policy](https://support.google.com/googleplay/android-developer/answer/9876821?hl=en) includes money management. Goblin Vault tracks spending and holdings, so its classification needs confirmation. If Google requires an Organization account, check [identity and D-U-N-S requirements](https://support.google.com/googleplay/android-developer/answer/13628312?hl=en).

Suggested support question

> I develop Goblin Vault in Switzerland. Users enter their own expenses, scan receipts, plan budgets and track the value of personal investments. They can share a ledger with another user. The app cannot hold or transfer funds, place trades, hold cryptocurrency keys or execute bank payments. Can I use my existing personal developer account for internal testing and eventual publication, or does this app require an Organization account?

Before broader distribution, review the financial features declaration, privacy policy, account deletion, reviewer access and Data safety answers against actual Firebase sync, notification tokens, optional scanner feedback and shared ledgers. Keep test vaults and screenshots free of real financial information.

The [English, German and Italian listing drafts](play-listing.md) include a short description, store text and notes for the first Play beta. Review them against the build that actually ships.

## Play App Signing

On 17 December 2026, [Play App Signing](https://developer.android.com/studio/publish/app-signing) accepted Goblin Vault's app signing key through Google's encrypted PEPK import and registered the separate public upload certificate. Both SHA-256 fingerprints in Play Console matched the table below. The legacy beta key stayed local. Use the existing registration for future builds.

This change only configured signing. It did not publish a build or change any installed APK. Check for older sideloaded installations even if Firebase shows no download for a tester. Follow the transition procedure below for devices with the legacy certificate.

### Existing Windows signing setup

Use PowerShell 7.4 or later. The existing keys are in the owner's private `%LOCALAPPDATA%\GoblinVault-Signing` directory. The private app and upload keys have independent random passwords protected by Windows DPAPI. Do not initialise a second set. Verify the original beta key, both new certificates and the rotation history with the following command.

```powershell
./scripts/Initialize-AndroidSigning.ps1
```

Compare the public SHA-256 fingerprints with these values.

| Certificate | SHA-256 |
| --- | --- |
| App | `BAE086087CE7876E206273407E7478E8FA6026799D1DDA8C3E6B7E5BD93E0FBC` |
| Upload | `45E5F98C7F0CED80F80ACB41D3290269B6F772888199DCC8E9402FECEFDBF065` |

The new app SHA-1 and SHA-256 are registered in Firebase alongside the existing beta fingerprints. Verify the Play signing certificate against the app row before releasing. Keep the raw keystores, passwords, DPAPI files and encrypted PEPK export out of source control. Only Google Play should receive the PEPK export. Use the upload key for the bundle, never the legacy debug key.

Only make additional copies with the owner's approval. `Backup-AndroidSigning.ps1` creates a local recovery set under `%USERPROFILE%\.goblin-vault-recovery` using a separate password protected by `local-backup.dpapi` in the signing directory. Both depend on the original Windows profile. For an offline recovery set, use `-PortableDestination` with a new private folder on an encrypted removable drive and enter a separate strong recovery password locally. Keep the password in a separate secure location. The backup contains three encrypted PKCS#12 files (aliases `androiddebugkey`, `app`, `upload`), public certificates and the signing lineage. The script checks each private key by signing and verifying a random challenge.

### Other installations without existing keys

Only for a fresh, independent setup, run this once outside the checkout, using a different strong password at each keytool prompt. Never generate replacements for keys currently in use.

```powershell
keytool -genkeypair -storetype PKCS12 -keystore goblin-app.p12 -alias app -keyalg RSA -keysize 4096 -validity 12000
keytool -genkeypair -storetype PKCS12 -keystore goblin-upload.p12 -alias upload -keyalg RSA -keysize 3072 -validity 12000
keytool -exportcert -rfc -keystore goblin-upload.p12 -alias upload -file upload-certificate.pem
keytool -list -v -keystore goblin-app.p12 -alias app
keytool -list -v -keystore goblin-upload.p12 -alias upload
```

Register the **app signing** SHA-1 and SHA-256 with the Android Firebase app and relevant OAuth/API restrictions. Retain the existing beta registration during the transition. Review Play Integrity and App Check settings for both distribution channels. Check Google sign-in, trusted devices, sharing, push and encrypted sync with a test account before involving testers.

## Test the transition before distributing it

The archived APK declares the AndroidX signature permission `com.imperium.goblinvault.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION`. Android rejected the upgrade with `INSTALL_FAILED_DUPLICATE_PERMISSION` when the old signer had only installed-data continuity. The transition script checks the declared permission list, derives a temporary signing history with the permission capability enabled and verifies the resulting APK. Apps signed with the old key can qualify for signature permissions on this transition build. Protect that key. Rollback, shared UID and authentication trust stay disabled for the old signer. The original signing history and recovery copies remain unchanged.

1. Use a spare Android 9+ device with the existing APK and a disposable test account. Create known test entries, confirm sync and verify recovery on a second installation. Android backup is disabled in the manifest. Never rely on uninstalling to preserve local data.
2. On an explicitly requested release, use a higher version code for a one-time transition APK. The highest previous pilot is 44. Check for later releases on every channel. Verify the aligned APK's hash, configuration and signing fingerprints. For the Windows setup use `./scripts/Sign-AndroidTransition.ps1 -Release -AlignedApk $apk -InputSHA256 $verifiedHash -AppSigningSHA256 $appFingerprint -PreviousVersionCode $highest`. It applies the [apksigner rotation procedure](https://developer.android.com/tools/apksigner) with installed-data access, disabled rollback and rotation from API 28, then checks the selected signer at seven API levels. Never distribute the original intermediate APK. The script does not publish or install the output.
3. Install the transition APK over the existing beta and verify its current signer, sign-in, encrypted entries and balances. Android 8.1 and earlier still see the old signer. Keep those testers on the existing channel until a separate recovery and reinstall has been proven safe.
4. Upload a **higher** version code to [internal testing](https://support.google.com/googleplay/android-developer/answer/9845334?hl=en). Enrol the test Google account, open Play and install the update. Recheck the vault, then test the update prompt on another higher build. Check this chain on a spare device before inviting the beta group. Do not promise seamless migration based on signature verification alone.
5. After the switch, sign GitHub APKs with the production app key and verify the fingerprint before publishing. Keep version codes monotonic across both channels. Preserve the usual release checks in AGENTS.md. The Play bundle is a separate deliverable.

For an explicitly requested release, run the following from the repository root after setting the three local variables to the upload keystore path and the two public SHA-256 fingerprints. For the Windows setup, point `$uploadKeyPath` to `$env:LOCALAPPDATA\GoblinVault-Signing\goblin-upload.p12`. Only the signing step opens the protected password. Other keystores prompt for the password. Only use the checked AAB in `artifacts/play`. Confirm the app signing fingerprint separately in Play Console.

```powershell
./scripts/Build-PlayBundle.ps1 -Release -UploadKey $uploadKeyPath -UploadSHA256 $uploadFingerprint -AppSigningSHA256 $appFingerprint
```

Play automatic protection requires at least Android 7 (API 24). The script sets that minimum for the Play bundle and checks the generated manifest. The Android project keeps Android 6 (API 23) support for the standalone APK. To build the input for that APK, add `-Standalone` to the command above. Use the resulting `_standalone.aab` only to generate the universal APK, then align and sign the APK with the app signing key. Upload only the regular AAB to Play. Keep the SDK's default per-architecture intermediate directories for release builds so the linkers do not overwrite each other's assemblies.

## Update behaviour and acceptance checks

- Play installations check on launch and every return from the background. The walkthrough highlights the installed version in **Settings → About**. The bell → **Updates** shows release notes. The sideloaded APK opens without update prompts. Confirm that it contains neither the App Distribution SDK nor the package installer permission. Push settings are independent.
- **Routine** releases use Google's flexible flow. Decline it and check that returning from the Play dialog does not immediately reopen it. Switch apps and return to see the offer again. Accept, let the download finish, defer the restart, then reopen Goblin Vault and accept the restart prompt. Confirm the new version and unchanged vault.
- **Urgent** releases use an immediate flow for priority 4 or 5. On cancellation, try again or close the app. Interrupt an install and resume it. If Play cannot offer the update or the device is offline, vault access stays available. The server does not enforce a minimum version.
- [Google Play update priority](https://developer.android.com/guide/playcore/in-app-updates/kotlin-java) defaults to 0. Set `inAppUpdatePriority` with the Developer API at rollout. Check skipped versions and tracks because their priority can affect the result. Test urgency on a separate test app or carefully isolated version sequence. [Internal app sharing](https://developer.android.com/guide/playcore/in-app-updates/test) does not support setting priority.
- Check **up to date**, lost connection, insufficient space, phone backgrounding and restart with an unfinished form. Save changes before restarting. Verify the German, Italian and English prompts and the update walkthrough.
