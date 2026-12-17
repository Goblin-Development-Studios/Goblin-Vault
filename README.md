<p align="center"><img src="Goblin%20Vault/Resources/Images/goblin_vault_logo.png" alt="The Goblin Vault mascot guarding a vault" width="128"></p>

# Goblin Vault

Goblin Vault is a personal finance app for Android and Windows from **Goblin Development Studios**. It started with a spreadsheet and one everyday question. *After the bills, how much can I spend until payday?*

[Download the Android beta](https://github.com/Goblin-Development-Studios/Goblin-Vault/releases/download/v0.9.32/goblin_vault_0.9.32.apk) · [Release notes](https://github.com/Goblin-Development-Studios/Goblin-Vault/releases/tag/v0.9.32)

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

1. On your phone, download the APK from the release link above.
2. Open it. If Goblin Vault is already installed, choose **Update** to retain your local app data. Android may ask you to allow installation from the app you opened the APK with.
3. Sign in. If you have not set up your main account yet, confirm its statement balance and date. The **Getting started** walkthrough guides you through your first expense and account balance. You can reopen it from Settings.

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

Use the APK above for manual updates. If you’re testing [Firebase update prompts](docs/firebase-distribution.md), install the private build once from your invitation and sign in with your Google tester account. Goblin Vault checks for updates when you open the app or return from the background. When a new build is available, tap **Update now** and confirm in Android. If you choose **Later**, the offer returns next time you open the app. **Settings → About** shows the installed version and build. Read release notes there or under the bell → **Updates**, including versions you skipped. Keep your existing installation when updating. The [Google Play testing guide](docs/google-play.md) covers the planned move to Play, local checks and signing keys.

## How it’s made

Goblin Vault is **vibe coded**. Goblin Development Studios builds it with AI coding assistance, then tests changes against everyday budgeting scenarios and feedback from beta testers. If you find a bug, include the app version and the steps that reproduce it. Use made-up amounts or a redacted screenshot when reporting finance or receipt issues. [Report an issue](https://github.com/Goblin-Development-Studios/Goblin-Vault/issues)

[MIT license](LICENSE.txt)
