package com.imperium.goblinvault.beta;

import com.google.android.gms.tasks.Task;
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

    public static Task<String> check() {
        return FirebaseAppDistribution.getInstance().updateIfNewReleaseAvailable()
            .continueWith(task -> {
                if (task.isSuccessful()) return "OK";
                Exception error = task.getException();
                if (error instanceof FirebaseAppDistributionException) {
                    return ((FirebaseAppDistributionException) error).getErrorCode().name();
                }
                return "UNKNOWN";
            });
    }
}
