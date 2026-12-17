package org.godotengine.plugin.android.purrkitchen;

import android.app.Activity;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.os.Build;
import android.telephony.PhoneStateListener;
import android.telephony.TelephonyManager;
import android.view.WindowManager;

import androidx.core.app.NotificationCompat;

import org.godotengine.godot.plugin.UsedByGodot;
import org.godotengine.godot.plugin.SignalInfo;
import org.godotengine.godot.Godot;
import org.godotengine.godot.plugin.GodotPlugin;

import java.util.Arrays;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/**
 * Purr Kitchen Android plugin (Godot 4.x, plugin API v2).
 *
 * Why this exists: Godot's focus notifications cannot reliably tell
 * "power button (screen off)" apart from "home button (left app)".
 * This plugin registers a BroadcastReceiver for ACTION_SCREEN_OFF/ON,
 * a phone-state listener for incoming calls, and provides:
 *   - FLAG_KEEP_SCREEN_ON while cooking
 *   - optional strict mode via startLockTask() screen pinning
 *   - a local "food ready" notification on completion
 *
 * Signals emitted to Godot: screen_off, screen_on, incoming_call,
 * notification_peek (emitted by PurrNotificationListener, see README).
 * Methods callable from C# via Engine singleton "PurrKitchenAndroid"
 * (see src/Platform/PlatformBridge.cs). Unknown/no plugin => the game
 * falls back to Godot focus notifications.
 *
 * INSTALL: copy this file into the Android build template created by
 * Editor > Project > "Install Android Build Template" at:
 *   android/build/src/main/java/org/godotengine/plugin/android/purrkitchen/
 * then enable the preset option "Gradle Build" and export. Full steps
 * in android-plugin/README.md. No extra Gradle dependencies are needed
 * beyond AndroidX Core (already pulled in by the Godot template).
 */
public class PurrKitchenAndroid extends GodotPlugin {

    private static final String CHANNEL_ID = "purr_kitchen_sessions";
    private static final int NOTIFY_ID = 4211;

    private final BroadcastReceiver screenReceiver = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            if (Intent.ACTION_SCREEN_OFF.equals(intent.getAction())) {
                emitSignal("screen_off");
            } else if (Intent.ACTION_SCREEN_ON.equals(intent.getAction())) {
                emitSignal("screen_on");
            }
        }
    };

    private TelephonyManager telephonyManager;
    private PhoneStateListener legacyListener;

    public PurrKitchenAndroid(Godot godot) {
        super(godot);
    }

    @Override
    public String getPluginName() {
        return "PurrKitchenAndroid";
    }

    @Override
    public List<String> getPluginMethods() {
        return Arrays.asList("set_keep_screen_on", "set_lock_task", "notify_session_complete");
    }

    @Override
    public Set<SignalInfo> getPluginSignals() {
        return new HashSet<>(Arrays.asList(
                new SignalInfo("screen_off"),
                new SignalInfo("screen_on"),
                new SignalInfo("incoming_call"),
                new SignalInfo("notification_peek")));
    }

    /** Accessor used by PurrNotificationListener (same package). */
    public static PurrKitchenAndroid instance;

    @Override
    public void onGodotMainLoopStarted() {
        instance = this;
        Activity activity = getActivity();
        if (activity == null) return;

        IntentFilter filter = new IntentFilter();
        filter.addAction(Intent.ACTION_SCREEN_OFF);
        filter.addAction(Intent.ACTION_SCREEN_ON);
        activity.registerReceiver(screenReceiver, filter);

        // Incoming-call detection (call rings -> exempt if the setting is on).
        try {
            telephonyManager = (TelephonyManager) activity.getSystemService(Context.TELEPHONY_SERVICE);
            if (telephonyManager != null) {
                legacyListener = new PhoneStateListener() {
                    @Override
                    public void onCallStateChanged(int state, String phoneNumber) {
                        if (state == TelephonyManager.CALL_STATE_RINGING) emitSignal("incoming_call");
                    }
                };
                telephonyManager.listen(legacyListener, PhoneStateListener.LISTEN_CALL_STATE);
                }
        } catch (Exception ignored) {
            // READ_PHONE_STATE denied etc. — gameplay falls back to focus events.
        }
    }

    @Override
    public void onGodotTerminating() {
        Activity activity = getActivity();
        if (activity == null) return;
        try { activity.unregisterReceiver(screenReceiver); } catch (Exception ignored) { }
        try {
            if (telephonyManager != null && legacyListener != null) {
                telephonyManager.listen(legacyListener, PhoneStateListener.LISTEN_NONE);
            }
        } catch (Exception ignored) { }
    }

    @UsedByGodot
    public void set_keep_screen_on(boolean on) {
        Activity activity = getActivity();
        if (activity == null) return;
        activity.runOnUiThread(() -> {
            if (on) {
                activity.getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
            } else {
                activity.getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
            }
        });
    }

    /**
     * Strict mode. Note: on most devices the user must first enable
     * "Screen pinning" under Settings > Security, otherwise Android
     * silently ignores startLockTask(). The game explains this before
     * enabling the setting. Exit pinning: hold Back + Recents.
     */
    @UsedByGodot
    public void set_lock_task(boolean on) {
        Activity activity = getActivity();
        if (activity == null) return;
        activity.runOnUiThread(() -> {
            try {
                if (on) activity.startLockTask();
                else activity.stopLockTask();
            } catch (Exception ignored) { }
        });
    }

    @UsedByGodot
    public void notify_session_complete(String title, String body) {
        Activity activity = getActivity();
        if (activity == null) return;
        NotificationManager nm = (NotificationManager) activity.getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm == null) return;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            NotificationChannel channel = new NotificationChannel(
                    CHANNEL_ID, "Cooking sessions", NotificationManager.IMPORTANCE_DEFAULT);
            channel.setDescription("Food-ready alerts from Purr Kitchen sessions");
            nm.createNotificationChannel(channel);
        }
        Notification n = new NotificationCompat.Builder(activity, CHANNEL_ID)
                .setSmallIcon(android.R.drawable.ic_dialog_info)
                .setContentTitle(title)
                .setContentText(body)
                .setPriority(NotificationCompat.PRIORITY_DEFAULT)
                .setAutoCancel(true)
                .build();
        try { nm.notify(NOTIFY_ID, n); } catch (SecurityException ignored) {
            // POST_NOTIFICATIONS not granted (Android 13+) — non-fatal by design.
        }
    }

    /** Called by PurrNotificationListener when the shade is pulled down. */
    public void emitNotificationPeek() {
        emitSignal("notification_peek");
    }
}
