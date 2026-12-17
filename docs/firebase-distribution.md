# Private Android testing with Firebase

## Send the standard APK by email

1. In **Firebase → App Distribution → Releases**, select **Goblin Vault Android** (`com.imperium.goblinvault`). Upload the verified, signed APK from an existing release. Keep Debug builds local.
2. For the first test select just your own Google address. Review the release notes and recipients before pressing **Distribute**. This sends an invitation or update email. Once tested, select **Private Beta Testers** (`private-beta-testers`) for approved group releases.
3. Open the email on Android and accept using the invited Google account. If the installed version is already current, testing invitation acceptance and download is sufficient. For an upgrade, use a higher version code and verify the signing certificate against the installed APK. If Android asks to uninstall, stop and check the signing history before touching any vault data.

For self-enrolment, create an [invite link](https://firebase.google.com/docs/app-distribution/create-invite-links) for the group. Firebase requires a domain restriction if the recipient account restriction is on. For a mixed group of personal email addresses, turning off that restriction lets anyone with the unrestricted link enrol. Share it privately and remove it after enrolment. Group members can access releases assigned to the group. Keep individual pilot builds assigned directly to the intended tester.

The [APK workflow](https://firebase.google.com/docs/app-distribution/android/distribute-console?apptype=apk) works independently of Play. For [Play linking](https://support.google.com/firebase/answer/6392038?hl=en), wait for the same package to complete Play review and reach a published track such as Internal testing. A draft is insufficient. Use **Firebase → Project settings → Integrations → Google Play** with a login that has the requisite permissions on both services. Follow the [signing migration plan](google-play.md) before moving existing testers to Play.

## Optional prompts in a private APK

The standard APK supports email distribution without this feature. To pilot [in-app alerts](https://firebase.google.com/docs/app-distribution/set-up-alerts?platform=android), enable the [Firebase App Testers API](https://console.cloud.google.com/apis/library/firebaseapptesters.googleapis.com?project=goblin-vault) for the project. If the Android API key limits allowed APIs, confirm it permits this API. Keep the package and signing certificate restrictions in place.

The `FirebaseBeta=true` Android build uses separate `obj/FB` and `bin/FB` directories. It downloads two SHA-256-pinned Google Maven libraries and includes the Firebase installer permission. The Play build rejects that permission. Keep the private build out of Play and the standard GitHub release assets.

After restoring the project, check packaging locally with sample configuration. The empty Android app ID disables live prompts.

```powershell
dotnet build "Goblin Vault/Goblin Vault.csproj" -c Debug -f net10.0-android --no-restore -t:SignAndroidPackage -p:EmbedAssembliesIntoApk=true -p:FirebaseBeta=true -p:FirebaseClientFile=firebase-client.example.json
./scripts/Test-FirebaseInstaller.ps1 -Apk "Goblin Vault/bin/FB/Debug/net10.0-android/com.imperium.goblinvault-Signed.apk" -Aapt "$env:ANDROID_HOME/build-tools/36.0.0/aapt.exe"
./scripts/Build-PlayBundle.ps1
```

Run the installer check on the actual private APK before distribution as well. Firebase starts separate Android activities after sign-in and after download. Both need an AppCompat theme. If an older build crashes after the progress bar finishes, open the Firebase tester page in the phone browser, download the newer private APK and choose **Update**. Keep the installed app and its local data. If Android asks to uninstall, stop and check the package and signing certificate.

For a live test, use an explicitly requested private APK with the real Android Firebase configuration. Start with one tester and a disposable vault. Install the first compatible build from the invitation. On first launch, Goblin Vault offers tester sign-in. If dismissed, leave the app and reopen it for another sign-in prompt. The walkthrough highlights your version in **Settings → About**. Signing into Firebase App Distribution leaves the vault login unchanged.

After sign-in, Goblin Vault checks on launch and each time you return from the background. Test with a second, higher version code distributed to the same tester.

1. Open the app without visiting Settings. Check that a single popup names the available version and build. Tap **Later**. The bell should show messages and release notes without an installer card.
2. Immediately switch apps and return. Expect the offer again. The version and build in **Settings → About** should still describe the installed APK.
3. Starting from 0.9.34, check that the popup displays the Firebase release notes once. Tap **Update now**. The same window should show progress in MB and a percentage when the file size is known. **Hide progress** dismisses the window while the download continues. Test cancellation in Android and check that the installer does not reopen on its own. Reopen the app and confirm installation. Verify the version and vault entries after restart.
4. Check that opening the current build or opening offline keeps the vault usable without an alert. Open the bell → **Updates** offline. Confirm that the installed and skipped versions have readable notes and marking one read survives an app restart.
