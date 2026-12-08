# Goblin Vault releases

Keep feature and layout changes together for review. Use Debug builds and tests for routine verification.

Bump the app version and build number or produce a shareable release APK only when the user explicitly asks for a release. A request to review a change or test it on a device is a development task.

For each requested release:

1. Update the version, build number and changelog on `develop`. Test the release and verify the signed APK.
2. Commit the release on `develop` with a message that names the version and summarizes the changes. Push `develop`.
3. Merge `develop` into `master` and push `master`. Use a fast-forward when possible.
4. Tag the released commit on `master` with an annotated `v<version>` tag and push the tag. Publish a GitHub Release with the changelog and the signed APK. Mark beta builds as prereleases.
5. Verify that the remote tag points to the released commit and the downloadable APK matches the verified build.

The signed APK attached to the release is the standard Android package. Publishing to a package registry or distributing a Windows installer is optional and can be decided separately.

# Getting started guide

When a feature or a batch of changes affects what users need to learn, update the in-app Getting started walkthrough alongside the change. Reuse existing steps when they still fit, and check that the prompts, highlighted controls and translations match the current screens.
