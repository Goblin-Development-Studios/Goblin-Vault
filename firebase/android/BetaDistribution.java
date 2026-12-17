package com.imperium.goblinvault.beta;

import android.os.Bundle;
import android.os.ResultReceiver;
import com.google.android.gms.tasks.Task;
import com.google.firebase.appdistribution.AppDistributionRelease;
import com.google.firebase.appdistribution.FirebaseAppDistribution;
import com.google.firebase.appdistribution.FirebaseAppDistributionException;

/** Keep the .NET binding limited to the tester operations used by the private APK. */
public final class BetaDistribution {
    private BetaDistribution() {}

    public static boolean isSignedIn() {
        return FirebaseAppDistribution.getInstance().isTesterSignedIn();
    }

    public static void signOut() {
        FirebaseAppDistribution.getInstance().signOutTester();
    }

    private static String status(Task<?> task) {
        if (task.isSuccessful()) return "OK";
        Exception error = task.getException();
        if (error instanceof FirebaseAppDistributionException) {
            return ((FirebaseAppDistributionException) error).getErrorCode().name();
        }
        return "UNKNOWN";
    }

    public static Task<String> signIn() {
        return FirebaseAppDistribution.getInstance().signInTester().continueWith(BetaDistribution::status);
    }

    public static Task<String> check(long installedBuild) {
        return FirebaseAppDistribution.getInstance().checkForNewRelease().continueWith(task -> {
            if (!task.isSuccessful()) return status(task);
            AppDistributionRelease release = task.getResult();
            if (release == null || release.getVersionCode() <= installedBuild) return "UPDATE_NOT_AVAILABLE";
            String notes = release.getReleaseNotes();
            return "AVAILABLE:" + release.getDisplayVersion() + " (" + release.getVersionCode() + ")"
                    + (notes == null ? "" : "\n" + notes);
        });
    }

    public static Task<String> install(ResultReceiver receiver) {
        // Firebase installs the release cached by checkForNewRelease.
        return FirebaseAppDistribution.getInstance().updateApp().addOnProgressListener(progress -> {
            Bundle data = new Bundle();
            data.putLong("downloaded", progress.getApkBytesDownloaded());
            data.putLong("total", progress.getApkFileTotalBytes());
            data.putString("status", progress.getUpdateStatus().name());
            receiver.send(0, data);
        }).continueWith(BetaDistribution::status);
    }
}
