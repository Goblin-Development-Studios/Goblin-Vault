# Firebase setup for source builds

The Android release already includes its sign-in configuration. For development, register your own client applications and use a test Firebase project.

1. In your Firebase project, configure Realtime Database and Firebase Authentication. The app uses email/password, email-link sign-in and TOTP through Firebase Authentication with Identity Platform. For Google sign-in, configure the appropriate Google OAuth clients.
2. Copy `Goblin Vault/firebase-client.example.json` to `Goblin Vault/firebase-android.local.json` for Android or `Goblin Vault/firebase-client.json` for Windows. Both local files are ignored by Git. Builds without a local file use an empty template.
3. Fill in `apiKey` and `databaseUrl`. For Android Google sign-in, also set `googleWebClientId` to the Web client ID used as the token audience and register your Android package name and signing certificate with Google. On Windows, set `googleDesktopClientId` and the corresponding installed-app client value for the loopback OAuth flow.
4. Review the database rules before deploying them to your own project. Use the Firebase emulator for isolated sync and rules testing.

Only installed-app client configuration belongs in these files. Keep service-account keys, administrative tokens, Web OAuth client secrets and signing keys outside the app and repository.

The app provides authenticator enrollment, trusted-device approval and encrypted vault recovery. A signed-in device encrypts financial values locally before syncing. The database rules and bundled scanner model are in the [firebase directory](../firebase/).
