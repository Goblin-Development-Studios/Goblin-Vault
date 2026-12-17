<p align="center"><img src="Goblin%20Vault/Resources/Images/goblin_vault_logo.png" alt="The Goblin Vault mascot guarding a vault" width="128"></p>

# Goblin Vault

Goblin Vault is a personal finance app for Android and Windows from **Goblin Development Studios**. It started with a spreadsheet and one everyday question. *After the bills, how much can I spend until payday?*

[Android beta installation](#install-the-android-beta) · [Release notes](https://github.com/Goblin-Development-Studios/Goblin-Vault/releases/tag/v0.9.36)

## A payday-to-payday view

| If you want to… | Open |
| --- | --- |
| See what you can spend | **Home** shows how much remains in your spending period after confirmed income, spending and reserved costs. Choose when your period starts, including the day your salary arrives. |
| Record a shopping trip | **Expenses** lets you scan a receipt or enter it yourself. A single receipt can split groceries, snacks and household items across categories. You can also record a repayment or repeat a purchase on selected days. |
| Put money aside for a bill | **Plans → Bills** lets you choose a reserve account and track each transfer. **Plans → Goals** tracks progress toward a savings goal. |
| See what you own | **Capital** brings together bank balances, broker cash, holdings and physical assets. Tap a chart slice to open it, or refresh market-linked prices from the total. |
| Compare periods | **Analytics → Year** shows income, fixed costs, subscriptions, recurring expenses, everyday spending and what remained at the end of each period. |

On phone and desktop, **Home** shows your remaining spending money. Search transactions in **Activity**, explore spending charts and reports in **Analytics**, and manage bills, subscriptions and savings goals in **Plans**. Open an account under **Capital** to compare its running balance with your statement.

Budgets are optional. Add one to an everyday account when you want a limit for categories such as lunch or groceries. The in-app **Getting started** walkthrough lets you try the controls and skip steps. The interface is available in English, German and Italian.

## Install the Android beta

1. **Already have 0.9.34 or earlier?** Check that your vault is synced and recoverable. On Android 9 or later, install the [0.9.35 transition APK](https://github.com/Goblin-Development-Studios/Goblin-Vault/releases/download/v0.9.35/goblin_vault_0.9.35.apk) over the old beta first. On Android 8.1 or earlier, keep your current app and contact the beta organizer. If Android asks you to uninstall, stop.
2. **Google Play testers** on Android 7 or later should open the internal test link with the invited Google account, join the test and choose **Update** or **Install** in Play. New testers can go straight to this step.
3. For manual updates outside the Play test, use the [standalone 0.9.36 APK](https://github.com/Goblin-Development-Studios/Goblin-Vault/releases/download/v0.9.36/goblin_vault_0.9.36.apk). It supports Android 6 and later. If you already have 0.9.35 and want Play updates, use step 2 instead.

## Receipts and privacy

Review the detected shop, items and total before saving a scan. Personal corrections help the scanner recognize the same wording the next time. Under **Settings → Account → Help improve the scanner**, you can also share counts and votes on common recognition mistakes. Receipt photos, product names, shops and prices stay out of that shared feedback. Your choice is remembered for that account on that device.

Goblin Vault encrypts financial record values on the device before syncing them to Firebase. Field names, record counts and update activity are visible to the service. The app also keeps local working files so you can enter expenses offline.

Account sharing is in a [closed beta](firebase/COMMUNITY.md). When sharing is enabled, approved testers can find their Vault ID under Settings → Account and invite one person from Capital. On Windows, use **Copy PC approval code** there to register the PC with the beta organizer first. The bell collects invitations, shared activity and illustrated app updates. Choose alerts for each category in Settings → Notifications. The standard Windows build shows alerts when the inbox syncs while the app is open or minimized. Messages received while the app is closed are waiting under the bell next time you open it.

## Build from source

Use the .NET 10 SDK and the .NET MAUI workload for your target platform. Configure your Firebase client to sign in from a source build. [Firebase setup](docs/account-setup.md)

```powershell
dotnet build "Goblin Vault/Goblin Vault.csproj" -c Debug -f net10.0-android
dotnet build "Goblin Vault/Goblin Vault.csproj" -c Debug -f net10.0-windows10.0.19041.0
dotnet run --project tests/FinanceChecks/FinanceChecks.csproj
```

For a standalone Android Debug install over USB, keep the generated Android files separate from Visual Studio fast deployment. Mixing the two can leave the APK without its startup or messaging callbacks. Run this from the repository root after restoring dependencies.

```powershell
dotnet build "Goblin Vault/Goblin Vault.csproj" -c Debug -f net10.0-android --no-restore -t:SignAndroidPackage -p:EmbedAssembliesIntoApk=true -p:AndroidPackageFormat=apk -p:IntermediateOutputPath=obj/PhoneCheck/net10.0-android/ -p:OutputPath=bin/PhoneCheck/net10.0-android/
```

## Android updates

Version **0.9.36 (46)** is the first Google Play internal beta. Tap a notification card anywhere to read the full message. Under the bell → **Updates**, tap a version to see its changelog.

After a Play installation, Goblin Vault checks for updates on launch and when you return to the app. See **Settings → About** for your installed version or the bell → **Updates** for release notes. The [Google Play testing guide](docs/google-play.md) covers the signing transition and release checks.

## How it’s made

Goblin Vault is **vibe coded**. Goblin Development Studios builds it with AI coding assistance, then tests changes against everyday budgeting scenarios and feedback from beta testers. If you find a bug, include the app version and the steps that reproduce it. Use made-up amounts or a redacted screenshot when reporting finance or receipt issues. [Report an issue](https://github.com/Goblin-Development-Studios/Goblin-Vault/issues)

[MIT license](LICENSE.txt)
