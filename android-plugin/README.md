# Purr Kitchen Android plugin

Godot alone cannot distinguish the **power button (screen off — must never
fail a session)** from **Home (left the app_side — starts the grace timer)**.
This small Kotlin-free Java plugin does it properly, plus keep-screen-on,
optional screen pinning (`startLockTask`), and a "food ready" notification.

The game already works without it (falls back to Godot focus notifications,
where screen-off may count as leaving). Install the plugin for exact behavior.

## Install (5 minutes, once)

1. In Godot: **Project → Install Android Build Template…** (creates `android/`).
2. Copy `PurrKitchenAndroid.java` to
   `android/build/src/main/java/org/godotengine/plugin/android/purrkitchen/`
3. In the Android export preset, enable **Gradle Build → Use Gradle Build**
   (already set in this repo's `export_presets.cfg`).
4. Add permissions if your template asks: the plugin needs no extra
   permissions for screen on/off. `POST_NOTIFICATIONS` is requested by
   Android 13+ at notification time and failures are non-fatal.
   `READ_PHONE_STATE` enables the incoming-call exemption (optional;
   denied = calls simply aren't exempted).
5. Export again. At runtime the game detects the
   `Engine` singleton `PurrKitchenAndroid` and subscribes to its
   `screen_off` / `screen_on` / `incoming_call` signals.

## Optional: notification-shade exemption

See `PurrNotificationListener.java` — requires the user to grant
Notification Access. Off by default; only enable if you want that exemption.

## Strict mode (screen pinning) caveats

`activity.startLockTask()` only pins if the user has enabled
**Settings → Security → Screen pinning** on most devices. The in-game
toggle explains this and how to exit (hold Back + Recents together).
Never enable strict mode by default.
