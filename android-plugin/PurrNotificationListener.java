package org.godotengine.plugin.android.purrkitchen;

import android.service.notification.NotificationListenerService;
import android.service.notification.StatusBarNotification;

/**
 * OPTIONAL: emits "notification_peek" when a notification arrives while a
 * session runs, so the game can exempt it (setting-gated) instead of
 * failing the session for a glance at the shade.
 *
 * Requires the user to grant Notification Access in Android settings —
 * a big permission for a small feature. The game ships with this OFF by
 * default; enable only if you want it:
 *  1. Add to your merged AndroidManifest.xml:
 *       <service android:name=".PurrNotificationListener"
 *                android:label="Purr Kitchen notification peek"
 *                android:permission="android.permission.BIND_NOTIFICATION_LISTENER_SERVICE">
 *           <intent-filter>
 *               <action android:name="android.service.notification.NotificationListenerService"/>
 *           </intent-filter>
 *       </service>
 *  2. Ask the user to enable it in Settings > Notifications > Notification access.
 */
public class PurrNotificationListener extends NotificationListenerService {
    @Override
    public void onNotificationPosted(StatusBarNotification sbn) {
        if (PurrKitchenAndroid.instance != null) {
            PurrKitchenAndroid.instance.emitNotificationPeek();
        }
    }
}
