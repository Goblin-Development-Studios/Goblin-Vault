package com.imperium.signingtest;

import android.app.Activity;
import android.app.Instrumentation;
import android.content.SharedPreferences;
import android.os.Bundle;
import android.os.Process;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.Base64;
import java.security.KeyStore;
import java.security.SecureRandom;
import java.util.Arrays;
import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

/** Standalone emulator probe. No network, account or production vault. */
public final class StorageProbe extends Instrumentation {
    private static final String ALIAS = "migration-test";
    private static final String STORE = "AndroidKeyStore";
    private String mode;

    @Override public void onCreate(Bundle args) {
        super.onCreate(args);
        mode = args.getString("mode");
        start();
    }

    @Override public void onStart() {
        Bundle result = new Bundle();
        try {
            SharedPreferences prefs = getTargetContext().getSharedPreferences("probe", 0);
            Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
            if ("write".equals(mode)) {
                KeyGenerator generator = KeyGenerator.getInstance("AES", STORE);
                generator.init(new KeyGenParameterSpec.Builder(ALIAS,
                        KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                        .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                        .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build());
                cipher.init(Cipher.ENCRYPT_MODE, generator.generateKey());
                byte[] value = new byte[32];
                new SecureRandom().nextBytes(value);
                if (!prefs.edit().putString("value", encode(value)).putString("iv", encode(cipher.getIV()))
                        .putInt("uid", Process.myUid()).putString("encrypted", encode(cipher.doFinal(value)))
                        .commit()) throw new IllegalStateException("Write failed");
            } else {
                KeyStore keys = KeyStore.getInstance(STORE);
                keys.load(null);
                cipher.init(Cipher.DECRYPT_MODE, (SecretKey) keys.getKey(ALIAS, null),
                        new GCMParameterSpec(128, read(prefs, "iv")));
                if (prefs.getInt("uid", -1) != Process.myUid() ||
                        !Arrays.equals(read(prefs, "value"), cipher.doFinal(read(prefs, "encrypted"))))
                    throw new IllegalStateException("Data or UID changed");
            }
            result.putString("probe", "PASS-" + mode);
            finish(Activity.RESULT_OK, result);
        } catch (Exception error) {
            result.putString("probe", error.toString());
            finish(Activity.RESULT_CANCELED, result);
        }
    }

    private static String encode(byte[] bytes) {
        return Base64.encodeToString(bytes, Base64.NO_WRAP);
    }

    private static byte[] read(SharedPreferences prefs, String name) {
        return Base64.decode(prefs.getString(name, ""), Base64.NO_WRAP);
    }
}
